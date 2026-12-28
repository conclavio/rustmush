//! **Station & Ship Walk Controller and Ratatui Port Services Drawers**
//! (Track 4 Phase 4B: SSH Kitty Graphics & ANSI TUI parity with Unity & Web 3D).
//!
//! Owns the per-connection spatial avatar state (`x_m`, `y_m`, `floor`,
//! `heading_mdeg`), canonical station & multi-deck ship interior layouts
//! (loaded dynamically from `tacsim.content` neighborhood, unit, and market
//! packs with canonical built-in fallbacks), doorway wall-collision +
//! hysteresis + shortest-path BFS exit command dispatch, `[E]` interactable
//! focus & Bridge Helm flight handoff, `port.trade` decoding + 1-click
//! Quote-to-Accept buy state machine, and the interactive Ratatui Port Drawers
//! (`Exchange`, `Jobs`, `Works`, `Sailing`, `Co-op`, `Simulator`, `Talk`).

use std::borrow::Cow;
use std::collections::{HashMap, HashSet, VecDeque};
use std::ops::Range;
use std::time::{Duration, Instant};

use mush_pixel::station_walk::WalkCamera;
use mush_proto::{NarrativeKind, ObjRef, RoomView};
use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Clear, Paragraph};
use serde_json::{Value, json};

mod coop;
mod departure;
mod feeds;
mod goods_meta;
mod matches;
mod plan;
mod purchase;
mod shops;
mod spending;
mod voyage;

pub use self::feeds::TRADE_SECTIONS;
use self::feeds::{HAULAGE, JOB_ROWS, RowDoes, SURVEYS, WORKS_ROWS, is_market_room};
use super::backend::sanitize_control_sequences as sanitize;
use super::desk::{DeskTab, HeldKey, word};
use super::exchange_desk::{ExchangeTab, JobsTab};
use super::fit::{cut as truncate_str, cut_line, window_width};
use super::full_hold::{amount, sells_here};
use super::keys::{Arrow, Key};
use super::pad::{PAD_LOCK_REASON, PadStep, sealed_lock};
use super::passage::{Destination, Passages, departure_style};
use super::port_feeds::PortSections;
use super::quests::{
    GUIDED_TOUR_KEYS, LICENSE_COMMAND, QuestDestinationHint, QuestMarker, QuestSuggestedAction,
    QuestSurfaceMiningStatus, QuestTradeNeed, WORKS_COMMAND, infer_station_port_from_room_entry,
    port_label, recover_rig_command, tour_step,
};
use super::render::wrap_spans;
use super::second_press::SecondPress;
use purchase::supply_of;

/// Panel/query name for port trade & stowage telemetry.
pub const PORT_TRADE_FEED: &str = "port.trade";
/// Panel/query name for projected tacsim content packs.
pub const TACSIM_CONTENT_FEED: &str = "tacsim.content";

/// Sends the first rig down the ramp.
const LAUNCH: &str = "+tv/1 launch go";

const WALK_SPEED_MPS: f64 = 5.4;
const TURN_MDEG_PER_S: i64 = 135_000;
const HYSTERESIS_M: f64 = 0.85;
const STAIR_TRIGGER_RADIUS_M: f64 = 1.65;
const STAIR_LANDING_CLEARANCE_M: f64 = 2.2;
const MOVE_STEP_COOLDOWN: Duration = Duration::from_millis(220);
const PENDING_MOVE_TIMEOUT: Duration = Duration::from_millis(2400);
const SPEECH_TTL: Duration = Duration::from_millis(8500);
const MAX_SPEECH_BUBBLES: usize = 64;
const MAX_SPEECH_CHARS: usize = 64;
const DRAWER_LOG_CAP: usize = 64;
const HOLOTANK_PULSE_INTERVAL: Duration = Duration::from_millis(500); // ~2 Hz (`SSH-H-01`)
const MAX_PACK_REQUESTS_PER_SESSION: usize = 64;

const QTY_PRESETS: [i64; 5] = [1, 5, 10, 25, 0]; // 0 = MAX FIT

/// Which interactive Port Drawer tab is open.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum PortDrawerKind {
    Trade,
    Jobs,
    Industry,
    Sailing,
    Coop,
    Sim,
    Npc,
}

impl PortDrawerKind {
    #[must_use]
    pub fn next(self) -> PortDrawerKind {
        match self {
            PortDrawerKind::Trade => PortDrawerKind::Jobs,
            PortDrawerKind::Jobs => PortDrawerKind::Industry,
            PortDrawerKind::Industry => PortDrawerKind::Sailing,
            PortDrawerKind::Sailing => PortDrawerKind::Coop,
            PortDrawerKind::Coop => PortDrawerKind::Sim,
            PortDrawerKind::Sim => PortDrawerKind::Npc,
            PortDrawerKind::Npc => PortDrawerKind::Trade,
        }
    }

    #[must_use]
    pub fn prev(self) -> PortDrawerKind {
        match self {
            PortDrawerKind::Trade => PortDrawerKind::Npc,
            PortDrawerKind::Jobs => PortDrawerKind::Trade,
            PortDrawerKind::Industry => PortDrawerKind::Jobs,
            PortDrawerKind::Sailing => PortDrawerKind::Industry,
            PortDrawerKind::Coop => PortDrawerKind::Sailing,
            PortDrawerKind::Sim => PortDrawerKind::Coop,
            PortDrawerKind::Npc => PortDrawerKind::Sim,
        }
    }

    #[must_use]
    pub fn label(self) -> &'static str {
        match self {
            PortDrawerKind::Trade => "Trade",
            PortDrawerKind::Jobs => "Jobs",
            PortDrawerKind::Industry => "Works",
            PortDrawerKind::Sailing => "Sail",
            PortDrawerKind::Coop => "Coop",
            PortDrawerKind::Sim => "Sim",
            PortDrawerKind::Npc => "Talk",
        }
    }
}

/// Outcome of handling an input key in [`PortWalkState`].
#[derive(Debug, Default)]
pub struct WalkKeyOutcome {
    pub consumed: bool,
    pub redraw: bool,
    pub commands: Vec<String>,
    pub queries: Vec<(String, Value)>,
    /// Ask for what the drawer shows again: the player pressed `r`, or has done something.
    pub refresh_trade: bool,
    /// Ask again whether the ship can leave.
    pub ask_passages: bool,
    /// A list of the Exchange desk to open, on this good.
    pub open_list: Option<(ExchangeTab, Option<String>)>,
    /// Open the Treasury desk.
    pub open_treasury: bool,
    /// Sections of a feed beside `port.trade` to ask for again.
    pub refresh: Vec<PortSections>,
    /// A tab of the Jobs desk to open, the board with the jobs of one kind.
    pub open_jobs: Option<(JobsTab, Option<String>)>,
    pub enter_helm_cockpit: bool,
    pub close_pixel_view: bool,
    /// When `[E]` targets an NPC with an `available` or `turn_in` quest marker,
    /// hands off directly to the TUI Quest Dialog (`(npc_id, npc_name)`).
    pub open_quest_for_npc: Option<(String, String)>,
    /// Wave 212: Optional D-I-18 prefill line to place into the TUI composer without auto-sending
    /// (e.g., `say [SIM] ...` when sharing a verified simulator run receipt).
    pub prefill_input: Option<String>,
}

/// Active quest stowage/hold readiness computed against live ship tanks, stores, or cargo lots.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestStowageReadiness {
    pub commodity_slug: String,
    pub label: String,
    pub current_qty: i64,
    pub target_qty: i64,
    pub unit: &'static str,
    pub ready: bool,
    pub gauge_kind: &'static str, // "propellant" | "provisions" | "cargo"
}

/// Live Step 2 Dray-P refit empty-hold readiness (cargo must be empty; propellant tank and crew stores may remain).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestRefitHoldReadiness {
    pub cargo_empty: bool,
    pub provisions_empty: bool,
    pub cargo_kg: i64,
    pub provisions_days: i64,
    pub propellant_tonnes: i64,
    pub ready: bool,
}

/// Compact per-NPC quest status brief and 1-key quick action for the Talk drawer (`PortDrawerKind::Npc`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct NpcQuestBrief {
    pub npc_name: String,
    pub status_line: String,
    pub ready: bool,
    pub quick_action_key: Option<char>,
    pub quick_action_label: String,
    pub quick_action_cmd: String,
}

/// Immediate next-hop station exit breadcrumb toward the tracked quest's objective room.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestExitBreadcrumb {
    pub next_room_entry: String,
    pub next_room_name: String,
    pub next_exit_command: String,
    pub target_room_name: String,
    pub hops: usize,
}

impl QuestExitBreadcrumb {
    /// How far the goal is, in words: "1 room" or "3 rooms".
    pub fn rooms_away(&self) -> String {
        match self.hops {
            1 => "1 room".to_string(),
            hops => format!("{hops} rooms"),
        }
    }

    /// True when a `RoomView` exit (by name or alias) matches the first hop of this route.
    #[must_use]
    pub fn matches_exit(&self, exit_name: &str, aliases: &[String]) -> bool {
        let want_cmd = self.next_exit_command.trim().to_ascii_lowercase();
        let want_word = want_cmd.strip_prefix("goto ").unwrap_or(&want_cmd).trim();
        let want_room = self.next_room_name.trim().to_ascii_lowercase();
        let name_norm = exit_name.trim().to_ascii_lowercase();
        if name_norm.is_empty() {
            return false;
        }
        if name_norm == want_word
            || name_norm == want_room
            || format!("goto {name_norm}") == want_cmd
        {
            return true;
        }
        aliases.iter().any(|raw| {
            let a = raw.trim().to_ascii_lowercase();
            !a.is_empty() && (a == want_word || a == want_room || format!("goto {a}") == want_cmd)
        })
    }
}

#[derive(Clone, Debug)]
struct RoomGeom {
    entry_id: String,
    name: String,
    floor: i64,
    min_x: f64,
    min_y: f64,
    max_x: f64,
    max_y: f64,
    kind: &'static str,
}

impl RoomGeom {
    fn center(&self) -> (f64, f64) {
        (
            (self.min_x + self.max_x) * 0.5,
            (self.min_y + self.max_y) * 0.5,
        )
    }

    fn contains(&self, x: f64, y: f64, margin: f64) -> bool {
        let half_w = (self.max_x - self.min_x) * 0.5;
        let half_h = (self.max_y - self.min_y) * 0.5;
        let mx = margin.min((half_w - 0.1).max(0.0));
        let my = margin.min((half_h - 0.1).max(0.0));
        x >= self.min_x + mx && x <= self.max_x - mx && y >= self.min_y + my && y <= self.max_y - my
    }
}

#[derive(Clone, Debug)]
struct PortalGeom {
    from_room: String,
    to_room: String,
    command: String,
    x_m: f64,
    y_m: f64,
    floor: i64,
    width_m: f64,
    stairs_to: Option<i64>,
    /// True when the portal connects two non-adjacent rooms (e.g. OOC `welcome_hall -> simulator_lobby`),
    /// so walking onto the doorway transitions directly to the target room's landing point.
    teleport: bool,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum WalkEmoteKind {
    Wave,
    Talk,
    Interact,
    Salute,
}

impl WalkEmoteKind {
    #[must_use]
    pub const fn badge(self) -> &'static str {
        match self {
            Self::Wave => "[WAVE]",
            Self::Talk => "[TALK]",
            Self::Interact => "[CONSOLE]",
            Self::Salute => "[SALUTE]",
        }
    }
}

/// Wave 198: Infers an expressive avatar emote badge from a player chat/pose/terminal command.
#[must_use]
pub fn infer_emote_from_command(cmd: &str) -> Option<WalkEmoteKind> {
    let t = cmd.trim();
    if t.is_empty() {
        return None;
    }
    let lower = t.to_ascii_lowercase();
    if lower.starts_with("say ") || t.starts_with('"') {
        if lower.contains("hello")
            || lower.contains(" hi")
            || lower.contains("\"hi")
            || lower.contains("hey")
            || lower.contains("wave")
            || lower.contains("o7")
        {
            return Some(WalkEmoteKind::Wave);
        }
        return Some(WalkEmoteKind::Talk);
    }
    if lower.starts_with("pose ") || t.starts_with(':') || t.starts_with(';') {
        if lower.contains("salut") || lower.contains("o7") {
            return Some(WalkEmoteKind::Salute);
        }
        if lower.contains("wav") || lower.contains("greets") || lower.contains("beckon") {
            return Some(WalkEmoteKind::Wave);
        }
        if lower.contains("nod")
            || lower.contains("talk")
            || lower.contains("speak")
            || lower.contains("point")
        {
            return Some(WalkEmoteKind::Talk);
        }
        return Some(WalkEmoteKind::Interact);
    }
    if lower.starts_with("+market/")
        || lower.starts_with("+coop/")
        || lower.starts_with("+ship/")
        || lower.starts_with("sim ")
    {
        return Some(WalkEmoteKind::Interact);
    }
    None
}

#[derive(Clone, Debug)]
struct InteractableTarget {
    label: String,
    x_m: f64,
    y_m: f64,
    floor: i64,
    action: InteractAction,
}

#[derive(Clone, Debug, PartialEq, Eq)]
enum InteractAction {
    OpenDrawer(PortDrawerKind),
    /// The Trade tab on this shop of the port.
    OpenShop(String),
    OpenNpc {
        id: String,
        name: String,
    },
    Command(&'static str),
    /// The first step of the way to another compartment of the ship.
    GoTo(&'static str),
    /// The plan of the way to the landing site of the mining quest.
    PlanSite,
    /// The next act of the mining quest on a pad.
    PadStep,
    TakeBridgeHelm,
}

#[derive(Clone, Debug)]
struct ActorEntry {
    id: String,
    name: String,
    npc: bool,
    x_m: f64,
    y_m: f64,
    floor: i64,
}

#[derive(Clone, Debug)]
struct DockedHullInfo {
    id: String,
    name: String,
    unit: String,
}

#[derive(Clone, Debug, Default)]
struct SimulatorSlotInfo {
    team: String,
    index: u64,
    pilot_name: String,
    unit: String,
    seated: bool,
}

#[derive(Clone, Debug, Default)]
struct SimulatorTournamentRowInfo {
    rank: u64,
    pilot_name: String,
    hull_name: String,
    score: u64,
    medal: Option<String>,
    elapsed_ms: i64,
    digest: String,
    relay_delay_s: u64,
}

#[derive(Clone, Debug, Default)]
struct SimulatorTournamentDrillInfo {
    id: String,
    title: String,
    target_s: u64,
    my_best_score: Option<u64>,
    my_best_rank: Option<u64>,
    my_best_medal: Option<String>,
    leaderboard: Vec<SimulatorTournamentRowInfo>,
}

/// Wave 216: Onboard simulator tournament leaderboard scope filter (`ALL HULLS` / `THIS HULL` / `MY BEST`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum SimTournamentScope {
    #[default]
    All,
    ThisHull,
    MyBest,
}

impl SimTournamentScope {
    #[must_use]
    pub const fn cycle(self) -> Self {
        match self {
            Self::All => Self::ThisHull,
            Self::ThisHull => Self::MyBest,
            Self::MyBest => Self::All,
        }
    }

    #[must_use]
    pub const fn label(self) -> &'static str {
        match self {
            Self::All => "All Hulls",
            Self::ThisHull => "This Hull",
            Self::MyBest => "My Best",
        }
    }
}

/// Wave 216: Formats a run's elapsed time against drill PAR target (`-X.Xs vs PAR`,
/// `+X.Xs vs PAR`, or `ON PAR`), matching Unity & Web.
#[must_use]
pub fn format_sim_split_pace_delta(elapsed_ms: i64, target_s: u64) -> String {
    if elapsed_ms <= 0 || target_s == 0 {
        return String::new();
    }
    let target_ms = i64::try_from(target_s)
        .unwrap_or(i64::MAX)
        .saturating_mul(1_000);
    let delta_ms = elapsed_ms.saturating_sub(target_ms);
    if delta_ms.abs() < 50 {
        return "ON PAR".to_string();
    }
    let sign = if delta_ms < 0 { "-" } else { "+" };
    let abs_tenths = (delta_ms.unsigned_abs() + 50) / 100;
    format!("{sign}{}.{}s vs PAR", abs_tenths / 10, abs_tenths % 10)
}

/// Wave 216: Formats a pilot's score delta against the current drill #1 leader.
#[must_use]
pub fn format_sim_leader_gap(my_score: Option<u64>, leader_score: Option<u64>) -> String {
    let (Some(me), Some(lead)) = (my_score, leader_score) else {
        return String::new();
    };
    if me == 0 || lead == 0 {
        return String::new();
    }
    if me > lead {
        "Leads #1".to_string()
    } else if me == lead {
        "Tied #1".to_string()
    } else {
        format!("-{} to #1", lead - me)
    }
}

fn filter_tournament_rows<'a>(
    rows: &'a [SimulatorTournamentRowInfo],
    scope: SimTournamentScope,
    active_hull: &str,
    my_best_rank: Option<u64>,
    my_best_score: Option<u64>,
) -> Vec<&'a SimulatorTournamentRowInfo> {
    if scope == SimTournamentScope::All {
        return rows.iter().collect();
    }
    let hull_needle = active_hull.trim().to_ascii_lowercase();
    rows.iter()
        .filter(|row| match scope {
            SimTournamentScope::All => true,
            SimTournamentScope::ThisHull => {
                if hull_needle.is_empty() {
                    return false;
                }
                let h = row.hull_name.trim().to_ascii_lowercase();
                h == hull_needle || h.contains(&hull_needle)
            }
            SimTournamentScope::MyBest => {
                let rank_match = my_best_rank.is_some_and(|r| r > 0 && row.rank == r);
                let score_match = my_best_score.is_some_and(|s| s > 0 && row.score == s);
                rank_match || score_match
            }
        })
        .collect()
}

/// Wave 205: Cross-client onboard simulator career medal cabinet & next recommended drill.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ShipSimCareerSummary {
    pub total_drills: usize,
    pub cleared_drills: usize,
    pub ace_count: usize,
    pub gold_count: usize,
    pub silver_count: usize,
    pub bronze_count: usize,
    pub career_score: u64,
    pub all_ace: bool,
    pub recommended_drill_id: String,
    pub recommended_drill_title: String,
    pub recommended_action_label: String,
    pub medal_tally_text: String,
    pub plain_summary_text: String,
}

fn classify_ship_sim_medal(score: u64, explicit_medal: Option<&str>) -> &'static str {
    if let Some(raw) = explicit_medal {
        let t = raw.trim();
        if t.eq_ignore_ascii_case("ace") {
            return "Ace";
        }
        if t.eq_ignore_ascii_case("gold") {
            return "Gold";
        }
        if t.eq_ignore_ascii_case("silver") {
            return "Silver";
        }
        if t.eq_ignore_ascii_case("bronze") {
            return "Bronze";
        }
    }
    if score >= 10_500 {
        "Ace"
    } else if score >= 9_000 {
        "Gold"
    } else if score >= 7_500 {
        "Silver"
    } else if score > 0 {
        "Bronze"
    } else {
        "None"
    }
}

fn sim_medal_rank(medal: &str) -> u8 {
    match medal {
        "Ace" => 4,
        "Gold" => 3,
        "Silver" => 2,
        "Bronze" => 1,
        _ => 0,
    }
}

fn next_sim_medal(medal: &str) -> &'static str {
    match medal {
        "Bronze" => "Silver",
        "Silver" => "Gold",
        _ => "Ace",
    }
}

fn summarize_ship_sim_career(
    drills: &[SimulatorTournamentDrillInfo],
) -> Option<ShipSimCareerSummary> {
    if drills.is_empty() {
        return None;
    }

    let mut cleared_drills = 0usize;
    let mut ace_count = 0usize;
    let mut gold_count = 0usize;
    let mut silver_count = 0usize;
    let mut bronze_count = 0usize;
    let mut career_score = 0u64;

    let mut first_uncleared: Option<&SimulatorTournamentDrillInfo> = None;
    let mut upgrade_target: Option<(&SimulatorTournamentDrillInfo, u8, u64, &'static str)> = None;
    let mut defend_target: Option<(&SimulatorTournamentDrillInfo, u64)> = None;

    for d in drills {
        if d.id.is_empty() {
            continue;
        }
        let score = d.my_best_score.unwrap_or(0);
        let medal = classify_ship_sim_medal(score, d.my_best_medal.as_deref());
        let rank = sim_medal_rank(medal);
        if score > 0 || rank > 0 {
            cleared_drills += 1;
            career_score = career_score.saturating_add(score);
            match rank {
                4 => ace_count += 1,
                3 => gold_count += 1,
                2 => silver_count += 1,
                1 => bronze_count += 1,
                _ => {}
            }
            if rank < 4 {
                let replace = match upgrade_target {
                    None => true,
                    Some((_, best_rank, best_score, _)) => {
                        rank < best_rank || (rank == best_rank && score < best_score)
                    }
                };
                if replace {
                    upgrade_target = Some((d, rank, score, medal));
                }
            } else {
                let replace = match defend_target {
                    None => true,
                    Some((_, best_score)) => score < best_score,
                };
                if replace {
                    defend_target = Some((d, score));
                }
            }
        } else if first_uncleared.is_none() {
            first_uncleared = Some(d);
        }
    }

    let total_drills = drills.len();
    let all_ace = total_drills > 0 && ace_count == total_drills;
    let mut tally = Vec::with_capacity(4);
    if ace_count > 0 {
        tally.push(format!("{ace_count} Ace"));
    }
    if gold_count > 0 {
        tally.push(format!("{gold_count} Gold"));
    }
    if silver_count > 0 {
        tally.push(format!("{silver_count} Silver"));
    }
    if bronze_count > 0 {
        tally.push(format!("{bronze_count} Bronze"));
    }
    let medal_tally_text = if tally.is_empty() {
        "No medals yet".to_string()
    } else {
        tally.join(" · ")
    };

    let (recommended_drill_id, recommended_drill_title, recommended_action_label) =
        if let Some(d) = first_uncleared {
            let title = if d.title.is_empty() {
                d.id.clone()
            } else {
                d.title.clone()
            };
            let label = format!("Launch Next: {title}");
            (d.id.clone(), title, label)
        } else if let Some((d, _, _, medal)) = upgrade_target {
            let title = if d.title.is_empty() {
                d.id.clone()
            } else {
                d.title.clone()
            };
            let next = next_sim_medal(medal);
            let label = format!("Chase {next}: {title}");
            (d.id.clone(), title, label)
        } else if let Some((d, _)) = defend_target {
            let title = if d.title.is_empty() {
                d.id.clone()
            } else {
                d.title.clone()
            };
            let label = format!("Defend Ace: {title}");
            (d.id.clone(), title, label)
        } else {
            (String::new(), String::new(), String::new())
        };

    let plain_summary_text = if cleared_drills > 0 {
        format!("{cleared_drills}/{total_drills} Cleared · {medal_tally_text} · {career_score} pts")
    } else {
        format!("0/{total_drills} Cleared · Run your first transit drill")
    };

    Some(ShipSimCareerSummary {
        total_drills,
        cleared_drills,
        ace_count,
        gold_count,
        silver_count,
        bronze_count,
        career_score,
        all_ace,
        recommended_drill_id,
        recommended_drill_title,
        recommended_action_label,
        medal_tally_text,
        plain_summary_text,
    })
}

#[derive(Clone, Debug, Default)]
struct SimulatorDebriefInfo {
    drill_id: String,
    drill_title: String,
    outcome: String,
    score: u64,
    medal: Option<String>,
    next_medal: Option<String>,
    next_medal_score: Option<u64>,
    elapsed_ms: u64,
    kills: u64,
    hits: u64,
    shots: u64,
    integrity_pct: u64,
    rank: Option<u64>,
    is_new_pb: bool,
    previous_best_score: Option<u64>,
    digest: String,
    relay_delay_s: u64,
    next_drill_id: String,
}

#[derive(Clone, Debug, Default)]
struct SimulatorState {
    is_ship_sim: bool,
    rig_name: Option<String>,
    hull_name: Option<String>,
    max_pods: u64,
    max_ai_per_side: u64,
    relay_delay_s: u64,
    relay_summary: Option<String>,
    arena: String,
    match_state: String,
    my_team: Option<String>,
    my_unit: Option<String>,
    slots: Vec<SimulatorSlotInfo>,
    tournaments: Vec<SimulatorTournamentDrillInfo>,
    last_debrief: Option<SimulatorDebriefInfo>,
}

#[derive(Clone, Debug, Default)]
pub struct StowageState {
    pub cargo_kg: i64,
    pub max_cargo_kg: i64,
    pub cargo_m3: f64,
    pub max_cargo_m3: f64,
    pub reaction_kg: i64,
    pub max_reaction_kg: i64,
    /// Crew-days of provisions aboard (`stores_days`).
    pub stores_days: i64,
    /// The provisions compartment's limit in crew-days (`stores_limit_days`).
    pub max_stores_days: i64,
    /// Whether the last answer left out the mass, the volume, the tank or the stores.
    unknown: [bool; 4],
}

#[derive(Clone, Debug)]
pub struct AskRow {
    pub listing_id: i64,
    pub good_id: String,
    pub good_name: String,
    pub vendor_name: String,
    /// The shop that deals in the good, by its id. `None` when no shop does, or the server says no shops.
    pub shop: Option<String>,
    /// `None` when the server did not say, and so for the price.
    pub quantity: Option<i64>,
    /// The server sells this lot only whole (`is_exact_lot`).
    pub sold_whole: bool,
    pub unit_price_minor: Option<i64>,
    pub unit_mass_kg: i64,
    pub unit_vol_dm3: i64,
}

#[derive(Clone, Debug)]
pub struct BidRow {
    pub listing_id: i64,
    pub good_id: String,
    pub good_name: String,
    pub vendor_name: String,
    pub shop: Option<String>,
    pub quantity_wanted: Option<i64>,
    pub unit_price_minor: Option<i64>,
    pub funded: Option<bool>,
}

#[derive(Clone, Debug)]
pub struct CargoLotRow {
    pub good_id: String,
    pub good_name: String,
    pub quantity: i64,
}

#[derive(Clone, Debug)]
struct PendingQuote {
    listing_id: i64,
    quantity: i64,
    max_unit_price_minor: i64,
    authorized_total_minor: i64,
    prior_quote_ids: HashSet<String>,
    created_at: Instant,
}

#[derive(Clone, Debug)]
struct OwnQuoteRow {
    quote_id: String,
    listing_id: i64,
    quantity: i64,
    unit_price_minor: i64,
    total_minor: Option<i64>,
    expired: bool,
}

#[derive(Clone, Debug)]
struct PendingInteraction {
    action: InteractAction,
    target_room: String,
    manifest_panels: Vec<String>,
    created_at: Instant,
}

const HULL_SUGGESTIONS: [&str; 6] = [
    "Salt Moth",
    "Copperfinch",
    "Steady Ledger",
    "Quiet Margin",
    "Iron Turnip",
    "Ninth Meridian",
];

const NPC_TOPICS: [(&str, &str); 5] = [
    ("Greeting & Role", "What do you handle at this desk?"),
    (
        "Co-op Charter Terms",
        "Can you walk me through the First Captains' Lay charter?",
    ),
    (
        "Market & Spreads",
        "What goods are moving with healthy margins right now?",
    ),
    (
        "Corridors & Fuel",
        "How much reaction mass and stores should I carry outbound?",
    ),
    (
        "Berth & Clearance",
        "How do I clear the cradle and take the bridge helm?",
    ),
];

const SIM_LOADOUTS: [(&str, &str); 9] = [
    ("Drill: Gunnery (1v3)", "SIM DRILL gunnery"),
    ("Drill: Gauntlet (1v2)", "SIM DRILL gauntlet"),
    ("Drill: Hold Ford (2v2)", "SIM DRILL ford_hold"),
    ("Drill: Biped Duel (1v1)", "SIM DRILL biped_duel"),
    ("Async Tournament Board", "SIM TOURNAMENT"),
    ("Join Red Team", "SIM TEAM red"),
    ("Join Blue Team", "SIM TEAM blue"),
    ("Target Range (3 Targets)", "SIM RANGE 3"),
    ("Jack In & Start Match", "SIM START"),
];

/// The first rows of [`SIM_LOADOUTS`]: the drills.
const SIM_DRILL_ROWS: usize = 4;

/// What the simulator center says of a drill. The server flies one only in a ship's own bay.
const SIM_DRILLS_ELSEWHERE: &str = "Drills launch from your ship's Engineering bay.";

/// Per-connection spatial walk + port services state.
const NPC_ADDRESS_STOPWORDS: &[&str] = &[
    "the", "a", "an", "of", "and", "dr", "mr", "ms", "mrs", "miss", "sir", "lady", "lord", "capt",
    "captain", "chief", "officer", "clerk", "steward", "pilot", "doctor", "master", "old", "young",
    "other",
];

fn primary_actor_name(raw: &str) -> String {
    raw.split(';').next().unwrap_or(raw).trim().to_string()
}

fn extract_quoted_nickname(primary: &str) -> Option<String> {
    let mut chars = primary.char_indices().peekable();
    while let Some((idx, ch)) = chars.next() {
        if ch == '"' || ch == '\'' {
            let start = idx + ch.len_utf8();
            for (end_idx, end_ch) in chars.by_ref() {
                if end_ch == ch {
                    let nick = primary[start..end_idx].trim();
                    if nick.chars().count() >= 2
                        && !nick.contains(char::is_whitespace)
                        && !NPC_ADDRESS_STOPWORDS.contains(&nick.to_lowercase().as_str())
                    {
                        return Some(nick.to_string());
                    }
                    break;
                }
            }
        }
    }
    None
}

fn distinctive_actor_tokens(primary: &str) -> Vec<String> {
    let mut out = Vec::new();
    if let Some(nick) = extract_quoted_nickname(primary) {
        out.push(nick.to_lowercase());
    }
    for part in primary.split_whitespace() {
        let clean = part.trim_matches(|c: char| !c.is_alphanumeric() && c != '-');
        let low = clean.to_lowercase();
        if clean.chars().count() >= 2 && !NPC_ADDRESS_STOPWORDS.contains(&low.as_str()) {
            out.push(low.clone());
            if clean.contains('-') {
                for seg in clean.split('-') {
                    let seg_low = seg.to_lowercase();
                    if seg.chars().count() >= 3
                        && !NPC_ADDRESS_STOPWORDS.contains(&seg_low.as_str())
                    {
                        out.push(seg_low);
                    }
                }
            }
        }
    }
    out
}

/// Wave 213: Resolves the shortest unambiguous address token for a room NPC
/// (quoted nickname > unique first name > full primary name), mirroring server direct-address rules.
#[must_use]
pub fn resolve_unambiguous_npc_address_name(target: &str, room_actor_names: &[String]) -> String {
    let primary = primary_actor_name(target);
    if primary.is_empty() {
        return String::new();
    }
    let primary_low = primary.to_lowercase();
    let mut other_tokens: HashSet<String> = HashSet::new();
    for other in room_actor_names {
        let other_primary = primary_actor_name(other);
        let other_low = other_primary.to_lowercase();
        if other_primary.is_empty() || other_low == primary_low {
            continue;
        }
        other_tokens.insert(other_low);
        for tok in distinctive_actor_tokens(&other_primary) {
            other_tokens.insert(tok);
        }
    }
    if let Some(nick) = extract_quoted_nickname(&primary)
        && !other_tokens.contains(&nick.to_lowercase())
    {
        return nick;
    }
    let words: Vec<&str> = primary.split_whitespace().collect();
    if words.len() >= 2 {
        let first = words[0].trim_matches(|c: char| !c.is_alphanumeric() && c != '-');
        let first_low = first.to_lowercase();
        if first.chars().count() >= 2
            && !NPC_ADDRESS_STOPWORDS.contains(&first_low.as_str())
            && !other_tokens.contains(&first_low)
        {
            return first.to_string();
        }
    }
    primary
}

/// Wave 213: Builds or cleanly swaps a `say <Npc>, ...` composer prefill without dropping typed speech.
/// It has the full name: only by that does the server tell that the person left while the player typed.
#[must_use]
pub fn apply_npc_address_prefill(current_input: &str, target: &str) -> String {
    let addr = primary_actor_name(target);
    if addr.is_empty() {
        return "say ".to_string();
    }
    let prefix = format!("say {addr}, ");
    let trimmed = current_input.trim_start();
    if trimmed.is_empty() {
        return prefix;
    }
    let opens = |word: &str| {
        trimmed
            .get(..word.len())
            .is_some_and(|start| start.eq_ignore_ascii_case(word))
    };
    if opens("say ") {
        let after_say = trimmed[4..].trim_start();
        if after_say.is_empty() {
            return prefix;
        }
        // A name can have a nickname in quotes; a separator inside quoted speech ends no name.
        if let Some(sep) = after_say.find([',', ':'])
            && sep > 0
            && sep <= 64
            && !after_say.starts_with('"')
            && after_say[..sep].matches('"').count().is_multiple_of(2)
        {
            let remainder = after_say[sep + 1..].trim_start();
            return if remainder.is_empty() {
                prefix
            } else {
                format!("{prefix}{remainder}")
            };
        }
        return format!("{prefix}{after_say}");
    }
    if trimmed.starts_with(['+', '@', '/', ':']) || opens("page ") {
        return prefix;
    }
    format!("{prefix}{trimmed}")
}

/// Ready-to-turn-in quest handoff shown in the Trade drawer once Step 5/6/7/8 trade objectives complete.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestReadyTurnIn {
    pub quest_title: String,
    pub turn_in_name: String,
    pub next_room_name: String,
    pub can_finish_now: bool,
    pub finish_cmd: String,
}

pub struct PortWalkState {
    camera: WalkCamera,
    pack_id: String,
    ship_unit_id: String,
    rooms: Vec<RoomGeom>,
    portals: Vec<PortalGeom>,
    ship_rooms: Vec<RoomGeom>,
    ship_portals: Vec<PortalGeom>,
    neighborhood_cache: HashMap<String, (Vec<RoomGeom>, Vec<PortalGeom>)>,
    unit_cache: HashMap<String, (Vec<RoomGeom>, Vec<PortalGeom>)>,
    manifest_packs: HashMap<String, String>,
    manifest_gen: u64,
    in_flight_packs: HashSet<String>,
    loaded_packs: HashMap<String, String>,
    missing_packs: HashMap<String, u64>,
    total_pack_requests: usize,
    pending_pack_requests: Vec<String>,
    pending_followup_queries: Vec<(String, Value)>,

    aboard_ship: bool,
    seated_at_helm: bool,
    hull_name: String,
    own_hull_id: Option<String>,
    own_hull_name: String,
    own_hull_docked_here: bool,
    berth_docked_hulls: Vec<DockedHullInfo>,
    simulator: Option<SimulatorState>,
    docked: bool,
    settled_pad: bool,
    docked_port: Option<String>,
    server_location_key: String,
    active_location_key: String,
    room_title: String,

    you_x: f64,
    you_y: f64,
    you_floor: i64,
    you_heading_mdeg: i64,
    you_stride: i64,
    pulse_phase: i64,
    last_pulse_at: Option<Instant>,
    scene_gen: u64,

    held_fwd: i8,
    held_strafe: i8,
    held_turn: i8,
    last_tick: Option<Instant>,
    last_step_at: Option<Instant>,
    pending_move_target: Option<(String, Instant)>,
    next_move_allowed_at: Option<Instant>,
    pending_interaction: Option<PendingInteraction>,
    /// Prevents instant floor-0 <-> floor-1 ping-pong right after traversing a stair/warp portal.
    portal_rearm: Option<(f64, f64, i64)>,
    pending_orders: Vec<String>,
    last_room_view: Option<RoomView>,
    last_self_name: Option<String>,

    actors: Vec<ActorEntry>,
    quest_markers: Vec<QuestMarker>,
    quest_trade_need: Option<QuestTradeNeed>,
    quest_trade_needs: Vec<QuestTradeNeed>,
    quest_dest_port: Option<QuestDestinationHint>,
    quest_room_entry: Option<String>,
    quest_room_turn_in: bool,
    quest_ship_target: Option<String>,
    quest_coop_action: Option<QuestSuggestedAction>,
    /// The license or the lease that the tracked quest asks for next.
    quest_fit_out: Option<QuestSuggestedAction>,
    quest_mining_status: Option<QuestSurfaceMiningStatus>,
    /// The rig that is out, which the recover command names.
    rig_out: Option<u8>,
    /// The bay is known to hold no rig.
    no_rig: bool,
    quest_step_badge: String,
    quest_ready_turn_in: Option<QuestReadyTurnIn>,
    secondary_quest_ready_turn_in: Option<QuestReadyTurnIn>,
    quest_tour_mastered: bool,
    npc_quest_briefs: Vec<NpcQuestBrief>,
    speech_bubbles: HashMap<String, (String, Instant)>,
    active_emote: Option<(WalkEmoteKind, Instant)>,
    deck_transition_cue: Option<(&'static str, Instant)>,
    interactables: Vec<InteractableTarget>,
    focus_idx: usize,

    // Trade & Goods
    /// The Trade tab has opened before its board: see [`Self::show_quest_bid`].
    quest_bid_due: bool,
    /// The Trade tab has opened before the board has said which shop to show: see [`Self::show_first_shop`].
    shop_due: bool,
    shops: Vec<shops::Shop>,
    /// The shop that the board shows, by its id. `None` is the whole port.
    shop: Option<String>,
    goods_meta: HashMap<String, (String, i64, i64)>, // id -> (label, mass_kg, vol_l)
    /// What the goods are counted in, by their id, once the table of the server has come.
    goods_units: HashMap<String, String>,
    /// What the player can spend, `None` before the first answer.
    credits_minor: Option<i64>,
    balance_text: String,
    current_venue: Option<String>,
    port_name: String,
    stowage: StowageState,
    stowage_loaded: bool,
    hold_vault_id: Option<u64>,
    hold_charter_locked: bool,
    /// Why the cargo cannot go into a locker, in the server's words.
    hold_stays_aboard: Option<String>,
    stowage_details: Vec<super::trade_desk::StowageItemDetail>,
    supply_details: Vec<super::trade_desk::StowageItemDetail>,
    locker: Option<super::trade_desk::LockerState>,
    bulletins: Option<super::trade_desk::MarketBulletinState>,
    /// Where the ship is that the player is aboard, or ashore the one that they command.
    place: super::voyage_strip::ShipPlace,
    /// The ship that the player is aboard, as her room names her.
    aboard_hull_id: Option<String>,
    last_trade_snapshot: Option<super::trade_desk::TradeDeltaSnapshot>,
    trade_delta_toasts: Vec<String>,
    asks: Vec<AskRow>,
    bids: Vec<BidRow>,
    trade_next_after: Option<u64>,
    /// The further page of the board that is asked for, by the listing id it goes on after.
    trade_page: Option<u64>,
    /// Why the Trade tab has nothing new to show.
    trade_note: Option<Line<'static>>,
    cargo_lots: Vec<CargoLotRow>,
    own_quotes: Vec<OwnQuoteRow>,
    pending_quote: Option<PendingQuote>,
    spending: spending::Spending,
    coop: coop::CoopTab,
    content_asked: bool,

    // Wave N Avatar Sprite Tints
    self_avatar_tint: Option<(String, String)>,
    room_avatar_tints: HashMap<String, (String, String)>,

    // Interactive Ratatui Drawer
    drawer: Option<PortDrawerKind>,
    /// The act of the drawer that waits for its second press (B-64, B-85).
    armed_drawer_action: SecondPress<String, Instant>,
    /// The key of the Sailing tab that asked for a second press last.
    asks_key: HeldKey,
    /// The player has pressed twice for what the last key sends.
    asked: bool,
    trade_subtab: usize, // 0 = Buy Asks, 1 = Sell Bids, 2 = Hold/Locker, 3 = Arbitrage
    trade_filter: super::trade_desk::TradeFilterKind,
    inv_category: super::trade_desk::InventoryCategoryFilter,
    locker_pane_right: bool,
    sim_tour_filter: usize, // 0 = ALL leaders, 1..=N = specific drill index
    sim_tour_scope: SimTournamentScope,
    sim_chassis_idx: usize,
    sim_mode_hold: bool,
    sim_ai_count: u64,
    sim_ai_class_idx: usize,
    sim_doctrine_idx: usize,
    /// The last matches of the simulator, in place of the Sim tab's rows while the list is open.
    matches: matches::MatchList,
    filed: plan::FiledPlan,
    cursor_row: usize,
    qty_preset_idx: usize,
    custom_trade_qty: Option<i64>,
    /// The port that the player picked on the Sailing tab, by its venue word.
    picked_port: Option<String>,
    passages: Passages,
    /// Whether a test answers for the server.
    #[cfg(test)]
    pub hops: bool,
    queue_depart: bool,
    hull_suggestion_idx: usize,
    custom_hull_input: String,
    editing_hull_name: bool,
    selected_npc_name: String,
    thinking_npcs: HashSet<String>,
    pub(super) drawer_log: VecDeque<String>,
    drawer_log_scroll: usize,
}

impl Default for PortWalkState {
    fn default() -> Self {
        Self::new()
    }
}

impl PortWalkState {
    #[must_use]
    pub fn new() -> PortWalkState {
        let (rooms, portals) = builtin_ceres_layout();
        let (ship_rooms, ship_portals) = builtin_dray_layout();
        let mut st = PortWalkState {
            camera: WalkCamera::Cutaway25D,
            pack_id: "neighborhood.ceres_freeport".to_string(),
            ship_unit_id: "dray".to_string(),
            rooms,
            portals,
            ship_rooms,
            ship_portals,
            neighborhood_cache: HashMap::new(),
            unit_cache: HashMap::new(),
            manifest_packs: HashMap::new(),
            manifest_gen: 0,
            in_flight_packs: HashSet::new(),
            loaded_packs: HashMap::new(),
            missing_packs: HashMap::new(),
            total_pack_requests: 0,
            pending_pack_requests: Vec::new(),
            pending_followup_queries: Vec::new(),
            aboard_ship: false,
            seated_at_helm: false,
            hull_name: String::new(),
            own_hull_id: None,
            own_hull_name: String::new(),
            own_hull_docked_here: false,
            berth_docked_hulls: Vec::new(),
            simulator: None,
            docked: true,
            settled_pad: false,
            docked_port: None,
            server_location_key: "room.c03_arrivals".to_string(),
            active_location_key: "room.c03_arrivals".to_string(),
            room_title: "Port Watch Arrivals".to_string(),
            you_x: 125.0,
            you_y: 152.5,
            you_floor: 1,
            you_heading_mdeg: 0,
            you_stride: 0,
            pulse_phase: 0,
            last_pulse_at: None,
            scene_gen: 1,
            held_fwd: 0,
            held_strafe: 0,
            held_turn: 0,
            last_tick: None,
            last_step_at: None,
            pending_move_target: None,
            next_move_allowed_at: None,
            pending_interaction: None,
            portal_rearm: None,
            pending_orders: Vec::new(),
            last_room_view: None,
            last_self_name: None,
            actors: Vec::new(),
            quest_markers: Vec::new(),
            quest_trade_need: None,
            quest_trade_needs: Vec::new(),
            quest_dest_port: None,
            quest_room_entry: None,
            quest_room_turn_in: false,
            quest_ship_target: None,
            quest_coop_action: None,
            quest_fit_out: None,
            quest_mining_status: None,
            rig_out: None,
            no_rig: false,
            quest_step_badge: String::new(),
            quest_ready_turn_in: None,
            secondary_quest_ready_turn_in: None,
            quest_tour_mastered: false,
            npc_quest_briefs: Vec::new(),
            speech_bubbles: HashMap::new(),
            active_emote: None,
            deck_transition_cue: None,
            interactables: Vec::new(),
            focus_idx: 0,
            quest_bid_due: false,
            shop_due: false,
            shops: Vec::new(),
            shop: None,
            goods_meta: default_goods_meta(),
            goods_units: HashMap::new(),
            credits_minor: None,
            balance_text: String::new(),
            current_venue: None,
            port_name: String::new(),
            stowage: StowageState::default(),
            stowage_loaded: false,
            hold_vault_id: None,
            hold_charter_locked: false,
            hold_stays_aboard: None,
            stowage_details: Vec::new(),
            supply_details: Vec::new(),
            locker: None,
            bulletins: None,
            place: super::voyage_strip::ShipPlace::default(),
            aboard_hull_id: None,
            last_trade_snapshot: None,
            trade_delta_toasts: Vec::new(),
            asks: Vec::new(),
            bids: Vec::new(),
            trade_next_after: None,
            trade_page: None,
            trade_note: None,
            cargo_lots: Vec::new(),
            own_quotes: Vec::new(),
            pending_quote: None,
            spending: spending::Spending::default(),
            coop: coop::CoopTab::default(),
            content_asked: false,
            self_avatar_tint: None,
            room_avatar_tints: HashMap::new(),
            drawer: None,
            armed_drawer_action: SecondPress::default(),
            asks_key: HeldKey::default(),
            asked: false,
            trade_subtab: 0,
            trade_filter: super::trade_desk::TradeFilterKind::All,
            inv_category: super::trade_desk::InventoryCategoryFilter::All,
            locker_pane_right: false,
            sim_tour_filter: 0,
            sim_tour_scope: SimTournamentScope::All,
            sim_chassis_idx: 0,
            sim_mode_hold: false,
            sim_ai_count: 1,
            sim_ai_class_idx: 1,
            sim_doctrine_idx: 0,
            matches: matches::MatchList::default(),
            filed: plan::FiledPlan::default(),
            cursor_row: 0,
            qty_preset_idx: 1, // default 5 units
            custom_trade_qty: None,
            picked_port: None,
            passages: Passages::default(),
            #[cfg(test)]
            hops: true,
            queue_depart: true,
            hull_suggestion_idx: 0,
            custom_hull_input: HULL_SUGGESTIONS
                .first()
                .copied()
                .unwrap_or("Salt Moth")
                .to_string(),
            editing_hull_name: false,
            selected_npc_name: String::new(),
            thinking_npcs: HashSet::new(),
            drawer_log: VecDeque::new(),
            drawer_log_scroll: 0,
        };
        st.snap_to_room("room.c03_arrivals");
        st
    }

    fn bump_scene(&mut self) {
        self.scene_gen = self.scene_gen.wrapping_add(1);
    }

    /// Monotonic generation counter incremented only when the rendered walk scene changes (`SSH-H-01`).
    #[must_use]
    pub fn scene_generation(&self) -> u64 {
        self.scene_gen
    }

    #[must_use]
    pub fn camera(&self) -> WalkCamera {
        self.camera
    }

    /// Wave 213: Record live `npc.thinking` state for room NPC quick-address badges.
    pub fn set_npc_thinking(&mut self, npc_name: &str, active: bool) {
        let clean = primary_actor_name(npc_name);
        if clean.is_empty() {
            return;
        }
        let key = clean.to_lowercase();
        let changed = if active {
            self.thinking_npcs.insert(key)
        } else {
            self.thinking_npcs.remove(&key)
        };
        if changed {
            self.bump_scene();
        }
    }

    #[must_use]
    pub fn is_npc_thinking(&self, npc_name: &str) -> bool {
        let clean = primary_actor_name(npc_name).to_lowercase();
        if clean.is_empty() {
            return false;
        }
        if self.thinking_npcs.contains(&clean) {
            return true;
        }
        let room_names: Vec<String> = self.actors.iter().map(|a| a.name.clone()).collect();
        let short = resolve_unambiguous_npc_address_name(npc_name, &room_names).to_lowercase();
        !short.is_empty() && self.thinking_npcs.contains(&short)
    }

    #[must_use]
    pub fn room_npc_address_chips(&self) -> Vec<(String, String, bool)> {
        let all_names: Vec<String> = self.actors.iter().map(|a| a.name.clone()).collect();
        let mut out = Vec::new();
        for actor in &self.actors {
            if !actor.npc {
                continue;
            }
            let full = primary_actor_name(&actor.name);
            if full.is_empty() {
                continue;
            }
            let short = resolve_unambiguous_npc_address_name(&full, &all_names);
            let thinking = self.is_npc_thinking(&full);
            out.push((full, short, thinking));
            if out.len() >= 4 {
                break;
            }
        }
        out
    }

    #[must_use]
    pub fn drawer_open(&self) -> bool {
        self.drawer.is_some()
    }

    #[must_use]
    pub fn seated_at_helm(&self) -> bool {
        self.seated_at_helm
    }

    pub fn set_seated_at_helm(&mut self, seated: bool) {
        self.seated_at_helm = seated;
    }

    /// Cancel active free-text hull-name editing (e.g. when `Ctrl+G` toggles pixel view, `SSH-M-06`).
    pub fn cancel_hull_edit(&mut self) {
        self.editing_hull_name = false;
    }

    #[must_use]
    pub fn stowage(&self) -> &StowageState {
        &self.stowage
    }

    #[must_use]
    pub fn is_aboard_ship(&self) -> bool {
        self.aboard_ship
    }

    #[must_use]
    pub fn active_location_key(&self) -> &str {
        &self.active_location_key
    }

    pub fn has_stowage_loaded(&self) -> bool {
        self.stowage_loaded
    }

    #[must_use]
    pub fn credits_minor(&self) -> Option<i64> {
        self.credits_minor
    }

    #[must_use]
    pub fn focused_label(&self) -> Option<&str> {
        self.interactables
            .get(self.focus_idx)
            .map(|i| i.label.as_str())
    }

    pub fn stop_motion(&mut self) {
        self.held_fwd = 0;
        self.held_strafe = 0;
        self.held_turn = 0;
    }

    /// Whether the player has pressed twice for what the last key sends.
    pub(super) fn take_asked(&mut self) -> bool {
        std::mem::take(&mut self.asked)
    }

    /// Drain queued commands emitted by 20 Hz continuous walking or 1-click Quote verification.
    pub fn take_orders(&mut self) -> Vec<String> {
        std::mem::take(&mut self.pending_orders)
    }

    /// Drain any pending on-demand `tacsim.content` pack requests queued when switching neighborhoods/hulls,
    /// plus any follow-up queries scheduled when a queued interaction resumes after room acknowledgement.
    pub fn drain_pack_queries(&mut self, manifest_panels: &[String]) -> Vec<(String, Value)> {
        let mut out = Vec::new();
        for (feed, args) in std::mem::take(&mut self.pending_followup_queries) {
            if manifest_panels.is_empty() || manifest_panels.iter().any(|p| p == &feed) {
                out.push((feed, args));
            }
        }
        if !manifest_panels.iter().any(|p| p == TACSIM_CONTENT_FEED) {
            self.pending_pack_requests.clear();
            return out;
        }
        for pack_id in std::mem::take(&mut self.pending_pack_requests) {
            if self.try_enqueue_pack(&pack_id) {
                out.push((
                    TACSIM_CONTENT_FEED.to_string(),
                    json!({ "op": "pack", "id": pack_id }),
                ));
            }
        }
        out
    }

    fn is_pack_loaded_current(&self, id: &str) -> bool {
        let Some(loaded_sha) = self.loaded_packs.get(id) else {
            return false;
        };
        if let Some(manifest_sha) = self.manifest_packs.get(id)
            && !manifest_sha.is_empty()
            && !loaded_sha.is_empty()
        {
            return loaded_sha == manifest_sha;
        }
        true
    }

    fn try_enqueue_pack(&mut self, id: &str) -> bool {
        if id.is_empty()
            || self.is_pack_loaded_current(id)
            || self.in_flight_packs.contains(id)
            || self.missing_packs.get(id) == Some(&self.manifest_gen)
            || self.total_pack_requests >= MAX_PACK_REQUESTS_PER_SESSION
        {
            return false;
        }
        self.in_flight_packs.insert(id.to_string());
        self.total_pack_requests = self.total_pack_requests.saturating_add(1);
        true
    }

    fn reset_stowage(&mut self) {
        self.stowage = StowageState::default();
        self.stowage_loaded = false;
        self.hold_vault_id = None;
        self.hold_charter_locked = false;
        self.hold_stays_aboard = None;
        self.stowage_details.clear();
        self.supply_details.clear();
        self.cargo_lots.clear();
        // B-145: switching or unassigning ships must not diff the new hull against the old hull.
        self.last_trade_snapshot = None;
    }

    /// Update Wave N custom avatar sprite hex tints for the local player and room occupants.
    pub fn observe_avatar_tints(
        &mut self,
        self_tint: Option<(&str, &str)>,
        room_tints: HashMap<String, (String, String)>,
    ) {
        let next_self = self_tint.map(|(p, a)| (p.to_string(), a.to_string()));
        if self.self_avatar_tint != next_self || self.room_avatar_tints != room_tints {
            self.self_avatar_tint = next_self;
            self.room_avatar_tints = room_tints;
            self.bump_scene();
        }
    }

    /// Open the Exchange drawer directly on Hold/Locker (`subtab = 2`) or Arbitrage (`subtab = 3`).
    pub fn open_trade_subtab(
        &mut self,
        subtab: usize,
        manifest_panels: &[String],
        queries: &mut Vec<(String, Value)>,
    ) {
        self.open_drawer(PortDrawerKind::Trade, manifest_panels, queries);
        self.show_whole_board();
        self.trade_subtab = subtab.min(3);
        self.cursor_row = 0;
    }

    /// Drain any pending `port.trade` credit/cargo/fuel/stores/arrival delta toasts (Wave D).
    pub fn drain_trade_deltas(&mut self) -> Vec<String> {
        std::mem::take(&mut self.trade_delta_toasts)
    }

    /// Multi-port ore payout alert for the Quarry screen from daily market bulletins (Wave LV).
    #[must_use]
    pub fn best_ore_payout_hint(&self) -> Option<String> {
        let bulletins = self.bulletins.as_ref()?;
        let (_port_id, port_name, best_minor, delta_minor) =
            super::trade_desk::best_ore_payout_port(&self.stowage_details, bulletins)?;
        let best_txt = super::trade_desk::format_minor_credits(best_minor);
        if delta_minor > 0 {
            let delta_txt = super::trade_desk::format_minor_credits(delta_minor);
            Some(format!(
                "Best Ore Port: {port_name} ~{best_txt} (+{delta_txt} vs next)"
            ))
        } else {
            Some(format!("Best Ore Port: {port_name} ~{best_txt}"))
        }
    }

    /// Tick using internal `last_tick` timestamp and queue any emitted movement commands.
    /// Returns `true` ONLY when the visual scene actually changed (`SSH-H-01`).
    pub fn tick_at(&mut self, now: Instant) -> bool {
        let dt = self.last_tick.map_or(Duration::from_millis(50), |t| {
            now.saturating_duration_since(t)
        });
        self.last_tick = Some(now);
        let before = self.scene_gen;
        let cmds = self.tick(dt, now);
        self.pending_orders.extend(cmds);
        self.scene_gen != before
    }

    /// Lazily enqueue `tacsim.content` queries only when the server advertises
    /// it and the player engages the walk view or drawer.
    pub fn ensure_queries(&mut self, manifest_panels: &[String], out: &mut Vec<(String, Value)>) {
        let has_content = manifest_panels.iter().any(|p| p == TACSIM_CONTENT_FEED);
        if has_content && !self.content_asked {
            self.content_asked = true;
            out.push((TACSIM_CONTENT_FEED.to_string(), json!({ "op": "manifest" })));
        }
        out.extend(self.drain_pack_queries(manifest_panels));
    }

    /// Toggle or open the contextual Port Services Drawer (`Ctrl+T` or `[E]`).
    pub fn toggle_contextual_drawer(
        &mut self,
        manifest_panels: &[String],
        queries: &mut Vec<(String, Value)>,
    ) {
        if self.drawer.is_some() {
            self.close_drawer();
            return;
        }
        let key = self.active_location_key.as_str();
        let default_kind = if self.pack_id.contains("ooc")
            || key.contains("simulator")
            || key.contains("sim_red")
            || key.contains("sim_blue")
        {
            PortDrawerKind::Sim
        } else if key.contains("coop") || key.contains("registry") {
            PortDrawerKind::Coop
        } else if key.contains("dockmaster")
            || key.contains("harbourmaster")
            || key.contains("berth")
            || key == "bridge"
        {
            PortDrawerKind::Sailing
        } else if key.contains("works")
            || key.contains("yard")
            || key.contains("service")
            || key.contains("clearing")
            || key.contains("tycho")
            || key.contains("receiving")
            || key.contains("maintenance")
        {
            PortDrawerKind::Industry
        } else if key.contains("slack")
            || key.contains("shift_board")
            || key.contains("arrivals")
            || key.contains("customs")
        {
            PortDrawerKind::Jobs
        } else if is_market_room(key) {
            PortDrawerKind::Trade
        } else if !self.actors.is_empty() && self.current_venue.is_none() {
            if let Some(first_npc) = self
                .actors
                .iter()
                .find(|a| a.npc)
                .or_else(|| self.actors.first())
            {
                self.selected_npc_name.clone_from(&first_npc.name);
            }
            PortDrawerKind::Npc
        } else {
            PortDrawerKind::Trade
        };
        self.open_drawer(default_kind, manifest_panels, queries);
    }

    pub fn open_drawer(
        &mut self,
        kind: PortDrawerKind,
        manifest_panels: &[String],
        queries: &mut Vec<(String, Value)>,
    ) {
        self.stop_motion();
        self.drawer = Some(kind);
        self.armed_drawer_action.disarm();
        self.cursor_row = 0;
        self.drawer_log_scroll = 0;
        self.editing_hull_name = false;
        self.quest_bid_due = false;
        self.shop_due = false;
        if kind == PortDrawerKind::Sailing {
            self.apply_quest_destination_jump();
        } else if kind == PortDrawerKind::Trade {
            self.show_board();
        }
        self.ensure_queries(manifest_panels, queries);
    }

    pub fn close_drawer(&mut self) {
        self.drawer = None;
        self.armed_drawer_action.disarm();
        self.editing_hull_name = false;
        self.matches.open = false;
        self.drawer_log_scroll = 0;
    }

    /// Sync the marks of `"tacsim.marks"` onto 2.5D NPC actors & `[E]` focus labels.
    pub fn observe_quest_markers(&mut self, markers: &[QuestMarker]) {
        if self.quest_markers == markers {
            return;
        }
        self.quest_markers = markers.to_vec();
        self.refresh_npc_quest_labels();
        self.bump_scene();
    }

    /// Sync active quest trade & corridor destination hints for the Port Trade and Sailing drawers.
    pub fn observe_quest_guidance(
        &mut self,
        trade_need: Option<QuestTradeNeed>,
        dest_port: Option<QuestDestinationHint>,
    ) {
        self.quest_trade_need = trade_need.clone();
        self.quest_trade_needs = trade_need.into_iter().collect();
        self.quest_dest_port = dest_port;
        self.sort_trade_listings(self.picked_listing());
    }

    /// Sync all pending trade needs on the tracked quest (e.g. Step 6 provisions + propellant).
    pub fn observe_quest_trade_needs(&mut self, needs: Vec<QuestTradeNeed>) {
        self.quest_trade_need = needs.first().cloned();
        self.quest_trade_needs = needs;
        self.sort_trade_listings(self.picked_listing());
    }

    /// Sync the tracked active quest's next station room target onto the 2.5D station cutaway feed.
    pub fn observe_quest_objective_room(&mut self, objective: Option<(String, bool)>) {
        let (entry, turn_in) = match objective {
            Some((room_entry, is_turn_in)) => (Some(room_entry), is_turn_in),
            None => (None, false),
        };
        if self.quest_room_entry == entry && self.quest_room_turn_in == turn_in {
            return;
        }
        self.quest_room_entry = entry;
        self.quest_room_turn_in = turn_in;
        self.bump_scene();
    }

    /// Sync active Co-op enrollment / Dray-P refit quest action for the Co-op & Works drawers.
    pub fn observe_quest_coop_action(&mut self, action: Option<QuestSuggestedAction>) {
        self.quest_coop_action = action;
    }

    /// Which rig is out. Call it before [`Self::observe_quest_mining_status`], which draws the bay anew.
    pub fn observe_rig_out(&mut self, rig_out: Option<u8>, none_aboard: bool) {
        self.rig_out = rig_out;
        self.no_rig = none_aboard;
    }

    /// Sync the license or the lease that the tracked quest asks for next.
    pub fn observe_quest_fit_out(&mut self, act: Option<QuestSuggestedAction>) {
        self.quest_fit_out = act;
    }

    /// Sync active surface prospecting quest status for Vehicle Bay HUD guidance.
    pub fn observe_quest_mining_status(&mut self, status: Option<QuestSurfaceMiningStatus>) {
        self.quest_mining_status = status;
        self.refresh_npc_quest_labels();
    }

    /// Sync active tracked guided quest step badge (e.g., `" [Step 7/8]"`).
    pub fn observe_quest_step_badge(&mut self, badge: String) {
        self.quest_step_badge = badge;
    }

    /// Sync ready-to-turn-in quest handoff for post-trade Exchange guidance (Steps 5, 6, 7, 8).
    pub fn observe_quest_ready_turn_in(&mut self, ready: Option<QuestReadyTurnIn>) {
        self.quest_ready_turn_in = ready;
    }

    /// Sync a non-tracked active quest that can be turned in right here in the current room.
    pub fn observe_secondary_quest_ready_turn_in(&mut self, ready: Option<QuestReadyTurnIn>) {
        self.secondary_quest_ready_turn_in = ready;
    }

    fn effective_ready_turn_in(&self) -> Option<(&QuestReadyTurnIn, bool)> {
        if let Some(ref primary) = self.quest_ready_turn_in {
            Some((primary, false))
        } else if let Some(ref sec) = self.secondary_quest_ready_turn_in {
            Some((sec, true))
        } else {
            None
        }
    }

    /// Sync Guided Captain's Tour completion mastery state for post-graduation Jobs Board greeting.
    pub fn observe_quest_tour_mastered(&mut self, mastered: bool) {
        self.quest_tour_mastered = mastered;
    }

    /// Sync per-NPC live quest status briefs & 1-key quick actions for the Talk drawer.
    pub fn observe_npc_quest_briefs(&mut self, briefs: Vec<NpcQuestBrief>) {
        self.npc_quest_briefs = briefs;
    }

    /// Resolve the live quest brief matching the currently selected NPC in the Talk drawer.
    #[must_use]
    pub fn selected_npc_quest_brief(&self) -> Option<&NpcQuestBrief> {
        let fallback_marker_name = if self.selected_npc_name.trim().is_empty() {
            self.selected_npc_quest_marker()
                .map(|m| m.npc_name.trim())
                .unwrap_or("")
        } else {
            ""
        };
        let sel = if !self.selected_npc_name.trim().is_empty() {
            self.selected_npc_name.trim()
        } else {
            fallback_marker_name
        };
        if !sel.is_empty() {
            if let Some(b) = self
                .npc_quest_briefs
                .iter()
                .find(|b| b.npc_name.trim().eq_ignore_ascii_case(sel))
            {
                return Some(b);
            }
            let sel_low = sel.to_ascii_lowercase();
            return self.npc_quest_briefs.iter().find(|b| {
                let n = b.npc_name.trim().to_ascii_lowercase();
                !n.is_empty() && (n.contains(&sel_low) || sel_low.contains(&n))
            });
        }
        if self.npc_quest_briefs.len() == 1 {
            return self.npc_quest_briefs.first();
        }
        None
    }

    /// Resolve a concise live quest subtitle `(text, color)` for the currently focused
    /// `[E]` interactable NPC in the Nearby Interactables pane.
    #[must_use]
    pub fn focused_interactable_quest_subtitle(&self) -> Option<(String, Color)> {
        let it = self.interactables.get(self.focus_idx)?;
        let InteractAction::OpenNpc { id, name } = &it.action else {
            return None;
        };
        let name_trim = name.trim();
        if !name_trim.is_empty() {
            let name_low = name_trim.to_ascii_lowercase();
            let brief = self
                .npc_quest_briefs
                .iter()
                .find(|b| b.npc_name.trim().eq_ignore_ascii_case(name_trim))
                .or_else(|| {
                    self.npc_quest_briefs.iter().find(|b| {
                        let n = b.npc_name.trim().to_ascii_lowercase();
                        !n.is_empty() && (n.contains(&name_low) || name_low.contains(&n))
                    })
                });
            if let Some(b) = brief
                && !b.status_line.is_empty()
            {
                let col = if b.status_line.contains("[RECOVER RIG FIRST]") {
                    Color::LightRed
                } else if b.ready {
                    Color::Green
                } else {
                    Color::LightYellow
                };
                return Some((b.status_line.clone(), col));
            }
        }
        if let Some(m) = self.find_quest_marker(id, name)
            && !m.quest_title.is_empty()
        {
            return match m.marker.as_str() {
                "turn_in" if self.is_step6_turn_in_blocked(m, name) => Some((
                    format!(
                        "[RECOVER RIG FIRST] Stow mined ore before turn-in: {}",
                        m.quest_title
                    ),
                    Color::LightRed,
                )),
                "turn_in" => Some((format!("Complete: {}", m.quest_title), Color::Green)),
                "available" => Some((format!("Offer: {}", m.quest_title), Color::Yellow)),
                "passenger" => Some((format!("{} ({})", m.quest_title, m.command), Color::Green)),
                "crew_hire" => Some((format!("{} ({})", m.quest_title, m.command), Color::Cyan)),
                _ => Some((format!("Active: {}", m.quest_title), Color::Cyan)),
            };
        }
        None
    }

    fn format_quest_ready_banner(&self, step_suffix: &str) -> Option<(String, Color)> {
        if self.quest_mining_ore_stowed() == Some(false)
            && let Some(ref qm) = self.quest_mining_status
        {
            let ore = qm.target_ore_slug.replace('_', " ");
            return Some((
                format!(
                    "[RECOVER RIG FIRST] Stow mined {ore} before turn-in! (f:{}){step_suffix}",
                    recover_rig_command(self.rig_out)
                ),
                Color::LightRed,
            ));
        }
        let (ready, is_secondary) = self.effective_ready_turn_in()?;
        let badge = if is_secondary { "" } else { step_suffix };
        if ready.can_finish_now && !ready.finish_cmd.is_empty() {
            Some((
                format!(
                    "[QUEST READY] {} -> f:Turn In to {} (+quest/finish){badge}",
                    ready.quest_title, ready.turn_in_name
                ),
                Color::Green,
            ))
        } else {
            let room_part = if ready.next_room_name.is_empty() {
                String::new()
            } else {
                format!(" ({})", ready.next_room_name)
            };
            Some((
                format!(
                    "[QUEST READY] {} -> Return to {}{room_part} (Esc:walk){badge}",
                    ready.quest_title, ready.turn_in_name
                ),
                Color::Yellow,
            ))
        }
    }

    fn try_trigger_quest_ready_turn_in(&mut self, out: &mut WalkKeyOutcome) -> bool {
        if self.quest_mining_ore_stowed() == Some(false) {
            out.commands
                .push(recover_rig_command(self.rig_out).to_string());
            self.push_drawer_log(format!("> {}", recover_rig_command(self.rig_out)));
            self.drawer = None;
            return true;
        }
        if let Some((ready, _)) = self.effective_ready_turn_in()
            && ready.can_finish_now
            && !ready.finish_cmd.is_empty()
        {
            let cmd = ready.finish_cmd.clone();
            out.commands.push(cmd.clone());
            self.push_drawer_log(format!("> {cmd}"));
            self.drawer = None;
            return true;
        }
        false
    }

    /// Active quest corridor destination hint (e.g., Stickney Yards), if any.
    #[must_use]
    pub fn quest_dest_hint(&self) -> Option<&QuestDestinationHint> {
        self.quest_dest_port.as_ref()
    }

    fn quest_marker_priority(m: &QuestMarker) -> u8 {
        match m.marker.as_str() {
            "turn_in" => 0,
            "available" => 1,
            _ => 2,
        }
    }

    /// Resolve the highest-priority room quest marker (`turn_in` -> `available` -> `in_progress`,
    /// guided tour preferred at equal urgency) matching the currently selected NPC in the Talk drawer.
    #[must_use]
    pub fn selected_npc_quest_marker(&self) -> Option<&QuestMarker> {
        let is_quest =
            |m: &&QuestMarker| matches!(m.marker.as_str(), "turn_in" | "available" | "in_progress");
        let sel = self.selected_npc_name.trim();
        if !sel.is_empty() {
            if let Some(m) = self
                .quest_markers
                .iter()
                .filter(is_quest)
                .filter(|m| m.npc_name.trim().eq_ignore_ascii_case(sel))
                .min_by_key(|m| super::quests::marker_sort_key(m))
            {
                return Some(m);
            }
            let sel_low = sel.to_ascii_lowercase();
            return self
                .quest_markers
                .iter()
                .filter(is_quest)
                .filter(|m| {
                    let n = m.npc_name.trim().to_ascii_lowercase();
                    !n.is_empty() && (n.contains(&sel_low) || sel_low.contains(&n))
                })
                .min_by_key(|m| super::quests::marker_sort_key(m));
        }
        let mut quest_only = self.quest_markers.iter().filter(is_quest);
        let first = quest_only.next();
        if quest_only.next().is_none() {
            return first;
        }
        None
    }

    /// The mark of the person selected in the Talk drawer, when they want passage or are for hire.
    fn selected_npc_service_mark(&self) -> Option<&QuestMarker> {
        let selected = self.selected_npc_name.trim();
        self.quest_markers.iter().find(|m| {
            matches!(m.marker.as_str(), "passenger" | "crew_hire")
                && m.npc_name.trim().eq_ignore_ascii_case(selected)
        })
    }

    /// Count distinct quests on the currently selected NPC in the Talk drawer.
    #[must_use]
    pub fn selected_npc_quest_count(&self) -> usize {
        let sel = self.selected_npc_name.trim();
        let mut keys: Vec<String> = Vec::new();
        let push_unique = |keys: &mut Vec<String>, m: &QuestMarker| {
            let k = if m.quest_key.is_empty() {
                format!("{}:{}", m.marker, m.quest_title)
            } else {
                m.quest_key.clone()
            };
            if !keys.contains(&k) {
                keys.push(k);
            }
        };
        if !sel.is_empty() {
            let mut exact_hit = false;
            for m in &self.quest_markers {
                if m.npc_name.trim().eq_ignore_ascii_case(sel) {
                    exact_hit = true;
                    push_unique(&mut keys, m);
                }
            }
            if exact_hit {
                return keys.len();
            }
            let sel_low = sel.to_ascii_lowercase();
            for m in &self.quest_markers {
                let n = m.npc_name.trim().to_ascii_lowercase();
                if !n.is_empty() && (n.contains(&sel_low) || sel_low.contains(&n)) {
                    push_unique(&mut keys, m);
                }
            }
            return keys.len();
        }
        usize::from(self.quest_markers.len() == 1)
    }

    fn stowage_readiness_for(&self, need: &QuestTradeNeed) -> Option<QuestStowageReadiness> {
        if !self.stowage_loaded {
            return None;
        }
        let target_qty = need.target_quantity.max(1);
        let label = need.commodity_slug.replace('_', " ").to_ascii_uppercase();
        if need.commodity_slug == "propellant" {
            let current_qty = self.stowage.reaction_kg.max(0) / 1000;
            return Some(QuestStowageReadiness {
                commodity_slug: need.commodity_slug.clone(),
                label,
                current_qty,
                target_qty,
                unit: "t",
                ready: current_qty >= target_qty,
                gauge_kind: "propellant",
            });
        }
        if need.commodity_slug == "provisions" {
            let current_qty = self.stowage.stores_days.max(0);
            return Some(QuestStowageReadiness {
                commodity_slug: need.commodity_slug.clone(),
                label,
                current_qty,
                target_qty,
                unit: "d",
                ready: current_qty >= target_qty,
                gauge_kind: "provisions",
            });
        }
        let current_qty = self.hold_commodity_quantity(&need.commodity_slug);
        Some(QuestStowageReadiness {
            commodity_slug: need.commodity_slug.clone(),
            label,
            current_qty,
            target_qty,
            unit: "u",
            ready: current_qty >= target_qty,
            gauge_kind: "cargo",
        })
    }

    /// Total live quantity of a normalized commodity slug currently stowed in ship cargo lots.
    #[must_use]
    pub fn hold_commodity_quantity(&self, commodity_slug: &str) -> i64 {
        let norm = |raw: &str| -> String {
            let trimmed = raw.trim().to_ascii_lowercase();
            let tail = trimmed
                .rsplit_once(':')
                .map_or(trimmed.as_str(), |(_, r)| r);
            tail.replace(['-', ' '], "_")
        };
        let want = norm(commodity_slug);
        if want.is_empty() {
            return 0;
        }
        let mut total = 0i64;
        for lot in &self.cargo_lots {
            if norm(&lot.good_id) == want || norm(&lot.good_name) == want {
                total += lot.quantity.max(0);
            }
        }
        total
    }

    /// Resolve the most relevant active quest trade need for the pilot's live stowage & venue book:
    /// - Advances Step 6 past buy-only items already satisfied in live stowage and prefers an
    ///   unsatisfied item present on the current venue's book.
    /// - Narrows dual buy+sell delivery quests (Steps 7 & 8) to SELL-only once the required cargo
    ///   is loaded in the ship's hold.
    #[must_use]
    pub fn effective_quest_trade_need(&self) -> Option<QuestTradeNeed> {
        let needs: &[QuestTradeNeed] = if !self.quest_trade_needs.is_empty() {
            &self.quest_trade_needs
        } else {
            std::slice::from_ref(self.quest_trade_need.as_ref()?)
        };

        let is_buy_satisfied = |n: &QuestTradeNeed| -> bool {
            n.wants_buy && !n.wants_sell && self.stowage_readiness_for(n).is_some_and(|r| r.ready)
        };
        let unsatisfied: Vec<&QuestTradeNeed> =
            needs.iter().filter(|n| !is_buy_satisfied(n)).collect();
        let pool: Vec<&QuestTradeNeed> = if !unsatisfied.is_empty() {
            unsatisfied
        } else {
            needs.iter().collect()
        };

        let matches_book = |n: &QuestTradeNeed| -> bool {
            self.asks
                .iter()
                .any(|a| n.matches_listing(&a.good_id, &a.good_name, false))
                || self
                    .bids
                    .iter()
                    .any(|b| n.matches_listing(&b.good_id, &b.good_name, true))
        };

        let mut picked = if !self.asks.is_empty() || !self.bids.is_empty() {
            pool.iter()
                .copied()
                .find(|n| matches_book(n))
                .unwrap_or(pool[0])
                .clone()
        } else {
            pool[0].clone()
        };

        if picked.wants_buy
            && picked.wants_sell
            && self.stowage_readiness_for(&picked).is_some_and(|r| r.ready)
        {
            picked.wants_buy = false;
            picked.wants_sell = true;
        }
        Some(picked)
    }

    /// Evaluate active quest commodity readiness against live ship tanks, crew stores, or hold cargo lots.
    #[must_use]
    pub fn quest_stowage_readiness(&self) -> Option<QuestStowageReadiness> {
        let need = self.effective_quest_trade_need()?;
        self.stowage_readiness_for(&need)
    }

    /// Returns the quest destination port when the active trade need is SELL-only, already stowed
    /// in the ship's hold, and the pilot is currently at a different port (cross-port haul guard).
    #[must_use]
    fn missing_listing_desk_hint<'a>(&self, need: &'a QuestTradeNeed) -> Option<&'a str> {
        if (self.asks.is_empty() && self.bids.is_empty())
            || self.quest_trade_ready_to_sail_dest().is_some()
        {
            return None;
        }
        let has_ask = self
            .asks
            .iter()
            .any(|a| need.matches_listing(&a.good_id, &a.good_name, false));
        let has_bid = self
            .bids
            .iter()
            .any(|b| need.matches_listing(&b.good_id, &b.good_name, true));
        if has_ask || has_bid {
            return None;
        }
        need.venue_hint_label()
    }

    /// [`QuestSurfaceMiningStatus::ore_stowed`] for the hold, `None` while stowage is not loaded.
    #[must_use]
    pub fn quest_mining_ore_stowed(&self) -> Option<bool> {
        if !self.stowage_loaded {
            return None;
        }
        let qm = self.quest_mining_status.as_ref()?;
        let telemetry = self.quest_stowage_telemetry()?;
        qm.ore_stowed(telemetry.commodity_qty(&qm.target_ore_slug))
    }

    /// Returns true when the pilot is already docked or ashore at the active quest's corridor
    /// destination port (excluding Step 4 pre-mine or unrecovered post-mine ore).
    #[must_use]
    pub fn quest_arrived_at_destination(&self) -> bool {
        let Some(ref dest) = self.quest_dest_port else {
            return false;
        };
        if self
            .quest_mining_status
            .as_ref()
            .is_some_and(|m| !m.mine_done)
        {
            return false;
        }
        if self.quest_mining_ore_stowed() == Some(false) {
            return false;
        }
        if self.aboard_ship && (!self.docked || self.settled_pad) {
            return false;
        }
        self.current_port_slug()
            .is_some_and(|cur| cur.eq_ignore_ascii_case(&dest.port_id))
    }

    pub fn quest_trade_ready_to_sail_dest(&self) -> Option<&QuestDestinationHint> {
        let need = self.effective_quest_trade_need()?;
        if need.wants_buy || !need.wants_sell {
            return None;
        }
        if !self.stowage_readiness_for(&need).is_some_and(|r| r.ready) {
            return None;
        }
        let dest = self.quest_dest_port.as_ref()?;
        let cur = self.current_port_slug()?;
        if cur.eq_ignore_ascii_case(&dest.port_id) {
            return None;
        }
        Some(dest)
    }

    /// Live stowage telemetry for F11 Quest Overlay trade & Step 2 refit readiness lines.
    #[must_use]
    pub fn quest_stowage_telemetry(&self) -> Option<super::quests::QuestStowageTelemetry> {
        if !self.stowage_loaded {
            return None;
        }
        Some(super::quests::QuestStowageTelemetry {
            cargo_kg: self.stowage.cargo_kg.max(0),
            propellant_kg: self.stowage.reaction_kg.max(0),
            provisions_days: self.stowage.stores_days.max(0),
            cargo_lots: self
                .cargo_lots
                .iter()
                .map(|l| (l.good_id.clone(), l.good_name.clone(), l.quantity))
                .collect(),
            passages: self.passages().into_owned(),
        })
    }

    /// Evaluate Step 2 Dray-P refit empty-hold readiness (cargo must be empty; propellant tank and crew stores stay OK).
    #[must_use]
    pub fn quest_refit_hold_readiness(&self) -> Option<QuestRefitHoldReadiness> {
        if !self.stowage_loaded {
            return None;
        }
        let act = self.quest_coop_action.as_ref()?;
        if !act.command.starts_with("+coop/refit") {
            return None;
        }
        let cargo_kg = self.stowage.cargo_kg.max(0);
        let has_cargo_lots = self.cargo_lots.iter().any(|l| l.quantity > 0);
        let cargo_empty = cargo_kg == 0 && !has_cargo_lots;
        let provisions_days = self.stowage.stores_days.max(0);
        let provisions_empty = provisions_days == 0;
        let propellant_tonnes = self.stowage.reaction_kg.max(0) / 1000;
        Some(QuestRefitHoldReadiness {
            cargo_empty,
            provisions_empty,
            cargo_kg,
            provisions_days,
            propellant_tonnes,
            ready: cargo_empty,
        })
    }

    /// True when Step 2 Dray-P refit requires clearing cargo and `bid` buys a stowed cargo
    /// commodity that must be unloaded before `+coop/refit prospector`.
    #[must_use]
    pub fn is_refit_clear_bid(&self, bid: &BidRow) -> bool {
        let Some(refit) = self.quest_refit_hold_readiness() else {
            return false;
        };
        if refit.ready {
            return false;
        }
        let gid = super::quests::normalize_good_slug(&bid.good_id);
        let gname = super::quests::normalize_good_slug(&bid.good_name);
        if !refit.cargo_empty {
            return self.cargo_lots.iter().any(|l| {
                if l.quantity <= 0 {
                    return false;
                }
                let lg = super::quests::normalize_good_slug(&l.good_id);
                let ln = super::quests::normalize_good_slug(&l.good_name);
                (!gid.is_empty() && (lg == gid || ln == gid))
                    || (!gname.is_empty() && (lg == gname || ln == gname))
            });
        }
        false
    }

    /// The next act of the mining quest on the pad where the ship stands.
    fn pad_step(&self) -> Option<&PadStep> {
        self.quest_mining_status.as_ref()?.pad.as_ref()
    }

    /// The plan of the way to the landing site of the mining quest.
    fn plan_site_command(&self) -> Option<String> {
        let mining = self.quest_mining_status.as_ref()?;
        Some(format!("+ship/plan {}", mining.site))
    }

    fn plan_site_label(&self) -> String {
        let site = self.quest_mining_status.as_ref().map_or("", |it| it.site);
        let name = port_label(site).unwrap_or(site);
        format!("Plan {name} (+ship/plan {site})")
    }

    fn pad_step_label(&self) -> String {
        // Until the rooms and the quest have said enough for the rule, a rig can go down the ramp.
        let words = self.pad_step().map(PadStep::words);
        format!(
            "[Q] {}",
            words.unwrap_or_else(|| format!("Launch Surface Rig ({LAUNCH})"))
        )
    }

    /// The name of the landing site where the ship stands.
    fn pad_name(&self) -> String {
        let port = self.place.port_name.clone().unwrap_or_default();
        if port.is_empty() {
            "the site".to_owned()
        } else {
            port
        }
    }

    fn has_bay(&self) -> bool {
        // The plan of the ship comes a moment after the player.
        self.ship_unit_id.ends_with("dray_p")
            || self.ship_rooms.iter().any(|room| room.entry_id == "bay")
    }

    fn is_pre_mine_surface_expedition(&self) -> bool {
        !self.quest_room_turn_in
            && self
                .quest_mining_status
                .as_ref()
                .is_some_and(|m| !m.mine_done)
    }

    fn is_docked_at_station_port(&self) -> bool {
        self.aboard_ship
            && self.docked
            && !self.settled_pad
            && self.current_port_slug().is_some_and(|p| {
                p.eq_ignore_ascii_case("ceres") || p.eq_ignore_ascii_case("stickney")
            })
    }

    /// True when the tracked cross-port quest is ready to sail from the origin port (cargo stowed),
    /// or a Step 4 surface expedition is docked at a station before launch, fuel/stores telemetry
    /// is populated, and either provisions or propellant is still empty.
    /// Returns `(commodity_slug, canonical_room_entry, canonical_room_name)`.
    #[must_use]
    pub fn origin_port_restock_desk(&self) -> Option<(&'static str, &'static str, &'static str)> {
        if !self.stowage_loaded || self.quest_room_turn_in || self.needs_origin_port_procurement() {
            return None;
        }
        // Guard unhydrated test fixtures that only set cargo lots and leave all tank/store fields 0.
        if self.stowage.reaction_kg <= 0
            && self.stowage.max_reaction_kg <= 0
            && self.stowage.stores_days <= 0
            && self.stowage.max_stores_days <= 0
        {
            return None;
        }
        let cur = self.current_port_slug()?;
        let is_stickney = cur.eq_ignore_ascii_case("stickney");
        let is_ceres = cur.eq_ignore_ascii_case("ceres");
        if !is_ceres && !is_stickney {
            return None;
        }
        if self.is_pre_mine_surface_expedition() {
            if self.aboard_ship && self.settled_pad {
                return None;
            }
            let site = self.quest_mining_status.as_ref().map_or("", |it| it.site);
            let (has_fuel, has_provisions) = self.has_for(site);
            if !has_provisions {
                return Some(if is_stickney {
                    ("provisions", "room.p09_commissary", "Yard Commissary")
                } else {
                    ("provisions", "room.c08_chandlery", "Co-op Chandlery")
                });
            }
            if !has_fuel {
                return Some(if is_stickney {
                    ("propellant", "room.p08_exchange", "Materials Exchange")
                } else {
                    ("propellant", "room.c07_exchange", "Exchange Hall")
                });
            }
            return None;
        }
        let dest = self.quest_dest_port.as_ref()?;
        if cur.eq_ignore_ascii_case(&dest.port_id) {
            return None;
        }
        let pf = self.quest_departure()?;
        if !pf.cargo_ok {
            return None;
        }
        if !pf.provisions_ok {
            return Some(if is_stickney {
                ("provisions", "room.p09_commissary", "Yard Commissary")
            } else {
                ("provisions", "room.c08_chandlery", "Co-op Chandlery")
            });
        }
        if !pf.propellant_ok {
            return Some(if is_stickney {
                ("propellant", "room.p08_exchange", "Materials Exchange")
            } else {
                ("propellant", "room.c07_exchange", "Exchange Hall")
            });
        }
        None
    }

    /// True when an Ask listing supplies empty pre-flight `provisions` or `propellant` while
    /// docked at the origin port preparing for a cross-port haul (`[HAUL]`) or Step 4 launch.
    #[must_use]
    pub fn is_restock_ask(&self, ask: &AskRow) -> bool {
        let (provisions_ok, propellant_ok) = if self.quest_trade_ready_to_sail_dest().is_some() {
            let Some(pf) = self.quest_departure() else {
                return false;
            };
            (pf.provisions_ok, pf.propellant_ok)
        } else if self.origin_port_restock_desk().is_some() {
            let site = self.quest_mining_status.as_ref().map_or("", |it| it.site);
            let (has_fuel, has_provisions) = self.has_for(site);
            (has_provisions, has_fuel)
        } else {
            return false;
        };
        match supply_of(ask) {
            Some("provisions") => !provisions_ok,
            Some(_) => !propellant_ok,
            None => false,
        }
    }

    /// True when the tracked quest is a cross-port trade run whose cargo to buy
    /// is not yet loaded in live ship stowage, so wayfinding should route to the local Exchange
    /// before heading to Berth Gallery.
    #[must_use]
    pub fn needs_origin_port_procurement(&self) -> bool {
        if !self.stowage_loaded || self.quest_room_turn_in {
            return false;
        }
        let Some(need) = self.quest_trade_need.as_ref() else {
            return false;
        };
        if !need.wants_buy {
            return false;
        }
        if need.commodity_slug == "propellant" || need.commodity_slug == "provisions" {
            return false;
        }
        self.quest_stowage_readiness().is_some_and(|r| !r.ready)
    }

    /// Normalized corridor port slug while aboard a station-docked ship (e.g. `"ceres"`, `"stickney"`).
    /// Returns `None` while settled on a planetary surface landing pad.
    #[must_use]
    pub fn docked_port_slug(&self) -> Option<&str> {
        if self.aboard_ship && self.docked && !self.settled_pad {
            self.docked_port.as_deref()
        } else {
            None
        }
    }

    /// Whether the simulator that the pilot stands at is the center and not a ship's own bay. The
    /// server refuses every drill there (B-471).
    fn in_sim_center(&self) -> bool {
        self.simulator.as_ref().is_some_and(|s| !s.is_ship_sim)
    }

    /// The rows of the simulator drawer.
    fn sim_loadouts(&self) -> &'static [(&'static str, &'static str)] {
        if self.in_sim_center() {
            &SIM_LOADOUTS[SIM_DRILL_ROWS..]
        } else {
            &SIM_LOADOUTS
        }
    }

    /// Wave 205: Returns the pilot's onboard simulator medal cabinet and next recommended drill.
    #[must_use]
    pub fn sim_career_summary(&self) -> Option<ShipSimCareerSummary> {
        let sim = self.simulator.as_ref()?;
        summarize_ship_sim_career(&sim.tournaments)
    }

    /// Wave 205: Renders compact Simulator Honors lines for the TUI Sheet pane when tournament
    /// drills are present on the vessel/session (returns empty when no simulator telemetry exists).
    #[must_use]
    pub fn sim_honors_sheet_lines(&self) -> Vec<Line<'static>> {
        let Some(career) = self.sim_career_summary() else {
            return Vec::new();
        };
        let header_style = Style::default()
            .fg(if career.all_ace {
                Color::Cyan
            } else {
                Color::Yellow
            })
            .add_modifier(Modifier::BOLD);
        let mut out = vec![
            Line::from(""),
            Line::from(Span::styled("Simulator Honors", header_style)),
            Line::from(Span::raw(career.plain_summary_text)),
        ];
        if !career.recommended_action_label.is_empty() && !self.in_sim_center() {
            out.push(Line::from(Span::styled(
                format!(
                    "Next Drill: {} (SIM DRILL {})",
                    career.recommended_action_label, career.recommended_drill_id
                ),
                Style::default().fg(Color::Cyan),
            )));
        }
        out
    }

    /// Best-effort current port slug across trade venue, docked ship port, or active station pack.
    #[must_use]
    pub fn current_port_slug(&self) -> Option<&str> {
        if let Some(v) = self.current_venue.as_deref().filter(|s| !s.is_empty()) {
            return Some(v);
        }
        if let Some(d) = self.docked_port_slug() {
            return Some(d);
        }
        if !self.aboard_ship {
            if self.pack_id.contains("stickney") {
                return Some("stickney");
            }
            if self.pack_id.contains("ceres") {
                return Some("ceres");
            }
            if self.pack_id.contains("luna") || self.pack_id.contains("aitken") {
                return Some("luna");
            }
            if self.pack_id.contains("deimos") || self.pack_id.contains("voltaire") {
                return Some("deimos");
            }
            if self.pack_id.contains("titan") || self.pack_id.contains("ligeia") {
                return Some("titan");
            }
        }
        None
    }

    /// True while aboard a ship settled on a planetary surface landing pad (not docked at a station).
    #[must_use]
    pub fn settled_pad(&self) -> bool {
        self.aboard_ship && self.settled_pad
    }

    /// True when the tracked quest requires an active surface mining expedition (`!mine_done`),
    /// so a player ashore in a station should head to Berth Gallery to board their Dray-P.
    #[must_use]
    pub fn needs_surface_expedition_boarding(&self) -> bool {
        self.is_pre_mine_surface_expedition() && self.origin_port_restock_desk().is_none()
    }

    fn normalize_port_slug(raw: &str) -> Option<String> {
        let low = raw.trim().to_ascii_lowercase();
        if low.is_empty() {
            return None;
        }
        if low.contains("stickney") || low.contains("phobos") {
            return Some("stickney".to_string());
        }
        if low.contains("aitken") || low.contains("luna") {
            return Some("luna".to_string());
        }
        if low.contains("voltaire") || low.contains("deimos") {
            return Some("deimos".to_string());
        }
        if low.contains("ligeia") || low.contains("titan") {
            return Some("titan".to_string());
        }
        if low.contains("ceres") || low.contains("freeport") {
            return Some("ceres".to_string());
        }
        None
    }

    /// Sync the active quest's target ship interior compartment (`"airlock"`, `"bridge"`, or `"bay"`).
    pub fn observe_quest_ship_target(&mut self, target: Option<&str>) {
        let next = target.filter(|s| !s.is_empty()).map(str::to_string);
        if self.quest_ship_target != next {
            self.quest_ship_target = next;
            self.refresh_npc_quest_labels();
            self.bump_scene();
        }
    }

    /// Compute the immediate next station exit OR ship interior compartment hatch
    /// along the shortest BFS path to the tracked quest's objective room/compartment.
    /// Supports cross-port Berth Gallery boarding (`+ship/board`), docked Airlock
    /// disembark (`+ship/leave`), and Step 4 surface expedition / settled-pad routing.
    #[must_use]
    pub fn next_quest_hop(&self) -> Option<QuestExitBreadcrumb> {
        let mut extra_step_label: Option<&'static str> = None;
        let (target_id, portals): (String, &[PortalGeom]) = if self.aboard_ship {
            let docked_at_station = self.docked_port_slug().is_some();
            let docked_at_objective_port = self
                .docked_port_slug()
                .zip(
                    self.quest_room_entry
                        .as_deref()
                        .and_then(infer_station_port_from_room_entry),
                )
                .is_some_and(|(docked, want)| docked.eq_ignore_ascii_case(want));
            let mining_blocking = self
                .quest_mining_status
                .as_ref()
                .is_some_and(|m| !m.mine_done);
            let raw_target = if let Some(step) = self.pad_step() {
                if step.home { "bridge" } else { "bay" }
            } else if mining_blocking {
                if docked_at_station && !self.settled_pad {
                    if self.origin_port_restock_desk().is_some() {
                        "airlock"
                    } else {
                        "bridge"
                    }
                } else {
                    "bay"
                }
            } else if self.quest_ship_target.as_deref() == Some("airlock")
                || docked_at_objective_port
                || (docked_at_station && self.origin_port_restock_desk().is_some())
            {
                "airlock"
            } else if self.quest_ship_target.as_deref() == Some("bay") {
                "bay"
            } else if self.quest_mining_status.is_some() {
                "bridge"
            } else {
                self.quest_ship_target
                    .as_deref()
                    .or_else(|| self.quest_dest_port.as_ref().map(|_| "bridge"))?
            };
            // Whoever sits at the helm is where the way to the bridge ends, and is shown the way out alone.
            if self.seated_at_helm && raw_target != "airlock" {
                return None;
            }
            if raw_target == "airlock" && self.active_location_key == "airlock" {
                return Some(QuestExitBreadcrumb {
                    next_room_entry: "ashore".into(),
                    next_room_name: "Cycle Ashore".into(),
                    next_exit_command: "+ship/leave".into(),
                    target_room_name: "Cycle Ashore".into(),
                    hops: 1,
                });
            }
            let resolved = if self.ship_rooms.iter().any(|r| r.entry_id == raw_target) {
                raw_target
            } else if raw_target == "bay" && self.ship_rooms.iter().any(|r| r.entry_id == "hold") {
                "hold"
            } else {
                return None;
            };
            if resolved == "airlock" {
                extra_step_label = Some("Cycle Ashore");
            }
            (resolved.to_string(), &self.ship_portals)
        } else if self.needs_surface_expedition_boarding() {
            let berth = self
                .rooms
                .iter()
                .find(|r| r.entry_id.to_ascii_lowercase().contains("berth_gallery"))?;
            if self.active_location_key == berth.entry_id {
                return Some(QuestExitBreadcrumb {
                    next_room_entry: "ship".into(),
                    next_room_name: "Board Ship".into(),
                    next_exit_command: "+ship/board".into(),
                    target_room_name: "Board Ship".into(),
                    hops: 1,
                });
            }
            extra_step_label = Some("Board Ship");
            (berth.entry_id.clone(), &self.portals)
        } else if self.is_pre_mine_surface_expedition()
            && let Some((_, restock_entry, _)) = self.origin_port_restock_desk()
            && let Some(desk_room) = self
                .rooms
                .iter()
                .find(|r| r.entry_id == restock_entry)
                .or_else(|| self.find_same_station_role_room(restock_entry))
        {
            if self.active_location_key == desk_room.entry_id {
                return None;
            }
            (desk_room.entry_id.clone(), &self.portals)
        } else {
            let raw_target = self.quest_room_entry.as_deref()?;
            if self.rooms.iter().any(|r| r.entry_id == raw_target) {
                (raw_target.to_string(), &self.portals)
            } else if let Some(role_room) = self.find_same_station_role_room(raw_target) {
                (role_room.entry_id.clone(), &self.portals)
            } else if infer_station_port_from_room_entry(raw_target).is_some() {
                if self.needs_origin_port_procurement()
                    && let Some(exchange) = self
                        .rooms
                        .iter()
                        .find(|r| r.entry_id.to_ascii_lowercase().contains("exchange"))
                        .or_else(|| {
                            self.rooms.iter().find(|r| {
                                let low = r.entry_id.to_ascii_lowercase();
                                low.contains("chandlery") || low.contains("service")
                            })
                        })
                {
                    if self.active_location_key == exchange.entry_id {
                        return None;
                    }
                    (exchange.entry_id.clone(), &self.portals)
                } else if let Some((_, restock_entry, _)) = self.origin_port_restock_desk()
                    && let Some(desk_room) = self
                        .rooms
                        .iter()
                        .find(|r| r.entry_id == restock_entry)
                        .or_else(|| self.find_same_station_role_room(restock_entry))
                {
                    if self.active_location_key == desk_room.entry_id {
                        return None;
                    }
                    (desk_room.entry_id.clone(), &self.portals)
                } else {
                    let berth = self
                        .rooms
                        .iter()
                        .find(|r| r.entry_id.to_ascii_lowercase().contains("berth_gallery"))?;
                    if self.active_location_key == berth.entry_id {
                        return Some(QuestExitBreadcrumb {
                            next_room_entry: "ship".into(),
                            next_room_name: "Board Ship".into(),
                            next_exit_command: "+ship/board".into(),
                            target_room_name: "Board Ship".into(),
                            hops: 1,
                        });
                    }
                    extra_step_label = Some("Board Ship");
                    (berth.entry_id.clone(), &self.portals)
                }
            } else {
                return None;
            }
        };
        if target_id.is_empty() || self.active_location_key == target_id {
            return None;
        }
        type BfsHop = (String, String);
        let mut queue: VecDeque<(String, Option<BfsHop>, usize)> = VecDeque::new();
        let mut visited: HashSet<String> = HashSet::new();
        queue.push_back((self.active_location_key.clone(), None, 0));
        visited.insert(self.active_location_key.clone());

        while let Some((cur, first_hop, depth)) = queue.pop_front() {
            for p in portals {
                let valid_cmd = p.command.starts_with("goto ")
                    || (self.aboard_ship && p.command.starts_with("+tv/bay "));
                if p.from_room != cur || visited.contains(&p.to_room) || !valid_cmd {
                    continue;
                }
                let hop = first_hop
                    .clone()
                    .unwrap_or_else(|| (p.command.clone(), p.to_room.clone()));
                let next_depth = depth + 1;
                if p.to_room == target_id {
                    let (cmd, next_room_entry) = hop;
                    let next_room_name = self
                        .find_room(&next_room_entry)
                        .map_or_else(|| next_room_entry.clone(), |r| r.name.clone());
                    let base_target_name = self
                        .find_room(&target_id)
                        .map_or_else(|| target_id.clone(), |r| r.name.clone());
                    let (target_room_name, hops) = if let Some(suffix) = extra_step_label {
                        (format!("{base_target_name} ({suffix})"), next_depth + 1)
                    } else {
                        (base_target_name, next_depth)
                    };
                    return Some(QuestExitBreadcrumb {
                        next_room_entry,
                        next_room_name,
                        next_exit_command: cmd,
                        target_room_name,
                        hops,
                    });
                }
                visited.insert(p.to_room.clone());
                queue.push_back((p.to_room.clone(), Some(hop), next_depth));
            }
        }
        None
    }

    fn active_trade_qty_setting(&self) -> i64 {
        self.custom_trade_qty
            .unwrap_or_else(|| QTY_PRESETS.get(self.qty_preset_idx).copied().unwrap_or(1))
    }

    fn apply_quest_trade_jump(&mut self) -> bool {
        let Some(need) = self.effective_quest_trade_need() else {
            return false;
        };
        let is_aboard = self
            .stowage_readiness_for(&need)
            .is_some_and(|has| has.ready);
        if self.quest_trade_ready_to_sail_dest().is_some() || (need.wants_buy && is_aboard) {
            let said = self
                .purchase_unrecorded()
                .unwrap_or("All that it asks for is aboard.");
            self.push_wrapped_log(format!("[QUEST] {said}"));
            return true;
        }
        // What is aboard counts. Nothing at all is no quantity here: 0 stands for the most.
        let target_qty = self
            .quest_purchase()
            .map_or(need.target_quantity, |buy| buy.possible())
            .max(1);
        if let Some(pidx) = QTY_PRESETS.iter().position(|&p| p == target_qty) {
            self.qty_preset_idx = pidx;
            self.custom_trade_qty = None;
        } else {
            self.custom_trade_qty = Some(target_qty);
        }
        if need.wants_buy
            && let Some(idx) = self
                .asks
                .iter()
                .position(|a| need.matches_listing(&a.good_id, &a.good_name, false))
        {
            self.show_row(0, idx);
        } else if need.wants_sell
            && let Some(idx) = self
                .bids
                .iter()
                .position(|b| need.matches_listing(&b.good_id, &b.good_name, true))
        {
            self.show_row(1, idx);
        }
        self.push_drawer_log(format!(
            "[QUEST] Target {} x {target_qty} ({})",
            need.commodity_slug.replace('_', " "),
            need.quest_title
        ));
        true
    }

    fn sailing_quest_target_code(&self) -> Option<&str> {
        if let Some(ref hint) = self.quest_dest_port {
            return Some(hint.port_id.as_str());
        }
        // On a pad and on the way it sends her nowhere.
        let lies_at_port = !self.aboard_ship || (self.docked && !self.settled_pad);
        self.quest_mining_status
            .as_ref()
            .filter(|m| !m.mine_done && lies_at_port)
            .map(|m| m.site)
    }

    fn apply_quest_destination_jump(&mut self) -> bool {
        if let Some(hint) = self.quest_dest_port.clone() {
            self.push_drawer_log(format!(
                "[QUEST] Selected corridor destination: {} ({})",
                hint.port_label, hint.quest_title
            ));
            self.picked_port = Some(hint.port_id);
            return true;
        }
        if let Some(qm) = self.quest_mining_status.clone()
            && !qm.mine_done
        {
            self.picked_port = Some(qm.site.to_owned());
            self.push_drawer_log(format!(
                "[QUEST] Selected surface extraction site: {} ({})",
                port_label(qm.site).unwrap_or(qm.site),
                qm.target_ore_slug.replace('_', " ")
            ));
            return true;
        }
        false
    }

    fn find_quest_marker(&self, npc_id: &str, npc_name: &str) -> Option<&QuestMarker> {
        self.quest_markers
            .iter()
            .filter(|m| {
                (!npc_id.is_empty() && m.npc_id == npc_id)
                    || (!npc_name.is_empty() && m.npc_name.eq_ignore_ascii_case(npc_name))
            })
            .min_by_key(|m| super::quests::marker_sort_key(m))
    }

    fn count_npc_quest_markers(&self, npc_id: &str, npc_name: &str) -> usize {
        let mut keys: Vec<String> = Vec::new();
        for m in &self.quest_markers {
            let matches = (!npc_id.is_empty() && m.npc_id == npc_id)
                || (!npc_name.is_empty() && m.npc_name.eq_ignore_ascii_case(npc_name));
            if matches {
                let k = if m.quest_key.is_empty() {
                    format!("{}:{}", m.marker, m.quest_title)
                } else {
                    m.quest_key.clone()
                };
                if !keys.contains(&k) {
                    keys.push(k);
                }
            }
        }
        keys.len()
    }

    fn is_step6_turn_in_blocked(&self, m: &QuestMarker, npc_name: &str) -> bool {
        self.quest_mining_ore_stowed() == Some(false)
            && m.marker == "turn_in"
            && (m.quest_key.is_empty()
                || m.quest_key.contains("surface_mining")
                || self
                    .quest_mining_status
                    .as_ref()
                    .is_some_and(|qm| qm.quest_title == m.quest_title)
                || self.npc_quest_briefs.iter().any(|b| {
                    b.npc_name.trim().eq_ignore_ascii_case(npc_name.trim())
                        && b.status_line.contains("[RECOVER RIG FIRST]")
                }))
    }

    fn format_npc_interact_label(&self, id: &str, name: &str, npc: bool) -> String {
        if npc && let Some(m) = self.find_quest_marker(id, name) {
            let extra = self.count_npc_quest_markers(id, name).saturating_sub(1);
            let more = if extra > 0 {
                format!(" (+{extra} more)")
            } else {
                String::new()
            };
            let step = super::quests::guided_step_badge(&m.quest_key);
            let recover_rig = self.is_step6_turn_in_blocked(m, name);
            return match m.marker.as_str() {
                "turn_in" if recover_rig => format!("[!] {name} — Recover Rig First{step}{more}"),
                "turn_in" => format!("[?] {name} — Turn In Quest{step}{more}"),
                "available" => format!("[!] {name} — Quest Available{step}{more}"),
                "passenger" => format!("[$] {name} — Seeking Passage"),
                "crew_hire" => format!("[#] {name} — Crew for Hire"),
                _ => format!("[?] Talk to {name}{step}{more}"),
            };
        }
        if npc {
            format!("Talk to {name}")
        } else {
            format!("Greet {name}")
        }
    }

    fn interactable_quest_priority(&self, target: &InteractableTarget) -> u8 {
        match &target.action {
            InteractAction::OpenNpc { id, name } => self
                .find_quest_marker(id, name)
                .map_or(3, Self::quest_marker_priority),
            InteractAction::Command(cmd) => {
                let docked_before_surface =
                    self.is_docked_at_station_port() && self.is_pre_mine_surface_expedition();
                let is_bay_quest = *cmd == "+tv/bay in"
                    && (self.quest_mining_ore_stowed() == Some(false)
                        || (!docked_before_surface
                            && (self
                                .quest_mining_status
                                .as_ref()
                                .is_some_and(|m| !m.mine_done)
                                || self.quest_ship_target.as_deref() == Some("bay"))));
                let is_hop_cmd = (*cmd == "+ship/board" || *cmd == "+ship/leave")
                    && self
                        .next_quest_hop()
                        .is_some_and(|hop| hop.next_exit_command == *cmd);
                if is_bay_quest || is_hop_cmd { 1 } else { 3 }
            }
            InteractAction::PlanSite | InteractAction::PadStep => 1,
            InteractAction::OpenShop(shop) if self.quest_shop() == Some(shop) => 1,
            InteractAction::GoTo(room) if self.quest_ship_target.as_deref() == Some(*room) => 1,
            _ => 3,
        }
    }

    fn sort_interactables_quest_first(&mut self, preserve_focus: bool) {
        if self.interactables.len() <= 1 {
            return;
        }
        let focused_action = if preserve_focus {
            self.interactables
                .get(self.focus_idx)
                .map(|t| t.action.clone())
        } else {
            None
        };
        let priorities: Vec<u8> = self
            .interactables
            .iter()
            .map(|t| self.interactable_quest_priority(t))
            .collect();
        let mut indexed: Vec<(u8, usize, InteractableTarget)> = self
            .interactables
            .drain(..)
            .enumerate()
            .map(|(i, t)| (priorities[i], i, t))
            .collect();
        indexed.sort_by_key(|(prio, idx, _)| (*prio, *idx));
        self.interactables = indexed.into_iter().map(|(_, _, t)| t).collect();
        if let Some(prev) = focused_action
            && let Some(new_idx) = self.interactables.iter().position(|t| t.action == prev)
        {
            self.focus_idx = new_idx;
        } else if !self.interactables.is_empty() {
            self.focus_idx = self.focus_idx.min(self.interactables.len() - 1);
        }
    }

    fn refresh_npc_quest_labels(&mut self) {
        let bay_recover = self.quest_mining_ore_stowed() == Some(false);
        let docked_before_surface =
            self.is_docked_at_station_port() && self.is_pre_mine_surface_expedition();
        let bay_quest = !docked_before_surface
            && (self
                .quest_mining_status
                .as_ref()
                .is_some_and(|m| !m.mine_done)
                || self.quest_ship_target.as_deref() == Some("bay"));
        let restock_ashore =
            self.is_docked_at_station_port() && self.origin_port_restock_desk().is_some();
        let mut updates: Vec<(usize, String)> = Vec::new();
        for (idx, target) in self.interactables.iter().enumerate() {
            match &target.action {
                InteractAction::OpenNpc { id, name } => {
                    let is_npc = self
                        .actors
                        .iter()
                        .find(|a| {
                            (!id.is_empty() && a.id == *id) || a.name.eq_ignore_ascii_case(name)
                        })
                        .is_none_or(|a| a.npc);
                    let next_label = self.format_npc_interact_label(id, name, is_npc);
                    if target.label != next_label {
                        updates.push((idx, next_label));
                    }
                }
                InteractAction::OpenShop(shop) => {
                    let next_label = self.shop_label(shop);
                    if target.label != next_label {
                        updates.push((idx, next_label));
                    }
                }
                InteractAction::Command("+tv/bay in") => {
                    let next_label = if bay_recover {
                        "[!] Enter Vehicle Bay — Recover Rig (+tv/bay in)".to_string()
                    } else if bay_quest {
                        "[Q] Enter Vehicle Bay (+tv/bay in)".to_string()
                    } else {
                        "Enter Vehicle Bay (+tv/bay in)".to_string()
                    };
                    if target.label != next_label {
                        updates.push((idx, next_label));
                    }
                }
                InteractAction::PadStep => {
                    let next_label = self.pad_step_label();
                    if target.label != next_label {
                        updates.push((idx, next_label));
                    }
                }
                InteractAction::Command("+ship/leave") if self.active_location_key == "airlock" => {
                    let next_label = if restock_ashore {
                        "[!] Step Ashore to Restock (+ship/leave)".to_string()
                    } else {
                        self.airlock_step_ashore_interactable_label().to_string()
                    };
                    if target.label != next_label {
                        updates.push((idx, next_label));
                    }
                }
                _ => {}
            }
        }
        for (idx, lbl) in updates {
            if let Some(target) = self.interactables.get_mut(idx) {
                target.label = lbl;
            }
        }
        self.sort_interactables_quest_first(true);
    }

    /// The people of the room on screen are now those of `view`. If the talk drawer is open with somebody
    /// who was there and is not any more, it closes, and their name comes back.
    pub(super) fn observe_people(&mut self, view: &RoomView) -> Option<String> {
        let focused = self.interactables.get(self.focus_idx);
        let focused = focused.map(|target| target.action.clone());
        let talking = self.drawer == Some(PortDrawerKind::Npc)
            && self.actors.iter().any(|a| a.name == self.selected_npc_name);
        self.last_room_view = Some(view.clone());
        self.rebuild_last_room_interactions();
        // The keys go on to act on what they acted on.
        if let Some(at) = focused.and_then(|action| {
            let mut targets = self.interactables.iter();
            targets.position(|target| target.action == action)
        }) {
            self.focus_idx = at;
        }
        self.bump_scene();
        if !talking || self.actors.iter().any(|a| a.name == self.selected_npc_name) {
            return None;
        }
        self.close_drawer();
        Some(std::mem::take(&mut self.selected_npc_name))
    }

    /// Whether a figure with this name stands in the room.
    #[cfg(test)]
    pub(super) fn has_person(&self, name: &str) -> bool {
        self.actors.iter().any(|a| a.name == name)
    }

    /// Open the talk drawer with this person.
    #[cfg(test)]
    pub(super) fn talk_to(&mut self, name: &str) {
        self.selected_npc_name = name.into();
        self.drawer = Some(PortDrawerKind::Npc);
    }

    /// Observe a live `RoomView` from the server.
    pub fn observe_room(&mut self, view: &RoomView, self_name: Option<&str>) {
        let was_aboard = self.aboard_ship;
        let prev_deck_rank = self.current_deck_rank();
        let clean_name = sanitize(&view.name);
        self.room_title = clean_name.clone();
        let clean_self = self_name.map(sanitize);
        self.last_room_view = Some(view.clone());
        self.last_self_name.clone_from(&clean_self);

        let tac = view.ambient.get("tacsim").and_then(Value::as_object);
        let atlas = view.ambient.get("atlas").and_then(Value::as_object);

        let mut received_room_stowage = false;
        if let Some(st) = tac
            .and_then(|t| t.get("stowage").or_else(|| t.get("own_stowage")))
            .and_then(Value::as_object)
        {
            self.decode_stowage_obj(st);
            received_room_stowage = true;
        }

        if let Some(t) = tac {
            if let Some(own_h_val) = t.get("own_hull_name") {
                if let Some(own_h) = own_h_val.as_str() {
                    let clean_h = sanitize(own_h);
                    if !self.own_hull_name.is_empty()
                        && self.own_hull_name != clean_h
                        && !received_room_stowage
                    {
                        self.own_hull_id = None;
                        self.reset_stowage();
                    }
                    self.own_hull_name = clean_h;
                } else if own_h_val.is_null() {
                    self.own_hull_id = None;
                    self.own_hull_name.clear();
                    if !received_room_stowage {
                        self.reset_stowage();
                    }
                }
            }
            if let Some(docked_here) = t.get("own_hull_docked_here").and_then(Value::as_bool) {
                self.own_hull_docked_here = docked_here;
            }
        }

        // Detect ship interior vs station room authoritatively (`SSH-M-06`):
        // Trust `ambient.tacsim.mode == "interior"` when ambient metadata is present;
        // never let `" - "` inside a station room title falsely trigger ship interior mode.
        let mode_str = tac
            .and_then(|t| t.get("mode"))
            .and_then(Value::as_str)
            .unwrap_or("");
        let is_interior = if mode_str == "interior" {
            true
        } else if tac.is_some() || atlas.is_some() {
            false
        } else {
            clean_name
                .rsplit_once(" - ")
                .and_then(|(_, right)| self.match_ship_compartment(right))
                .is_some()
        };

        if is_interior {
            // Load unit-specific interior layout if known & cached, or queue its pack.
            if let Some(unit_raw) = tac.and_then(|t| t.get("unit")).and_then(Value::as_str) {
                let slug = normalize_unit_slug(&sanitize(unit_raw));
                if !slug.is_empty() && slug != self.ship_unit_id {
                    self.ship_unit_id = slug.clone();
                    self.missing_packs.remove(&slug);
                    if let Some((sr, sp)) = self.unit_cache.get(&slug).cloned() {
                        self.ship_rooms = sr;
                        self.ship_portals = sp;
                    } else {
                        let (sr, sp) = builtin_dray_layout();
                        self.ship_rooms = sr;
                        self.ship_portals = sp;
                        if !self.is_pack_loaded_current(&slug) {
                            self.pending_pack_requests.push(slug);
                        }
                    }
                }
            }

            let comp_from_tac = tac
                .and_then(|t| t.get("room"))
                .and_then(Value::as_str)
                .map(sanitize)
                .and_then(|r| self.match_ship_compartment(&r));
            let comp_from_title = clean_name
                .rsplit_once(" - ")
                .and_then(|(_, right)| self.match_ship_compartment(right));
            let comp = comp_from_tac
                .or(comp_from_title)
                .unwrap_or_else(|| "airlock".to_string());

            self.aboard_ship = true;
            let new_hull_name = tac
                .and_then(|t| t.get("hull_name"))
                .and_then(Value::as_str)
                .map(sanitize)
                .or_else(|| clean_name.split_once(" - ").map(|(h, _)| h.to_string()))
                .unwrap_or_else(|| "Charter Hull".to_string());
            if !self.hull_name.is_empty()
                && self.hull_name != new_hull_name
                && !received_room_stowage
            {
                self.own_hull_id = None;
                self.reset_stowage();
            }
            self.hull_name = new_hull_name;
            let was_docked = was_aboard.then_some(self.docked);
            self.docked = tac
                .and_then(|t| t.get("docked"))
                .and_then(Value::as_bool)
                .unwrap_or(true);
            self.settled_pad = tac
                .and_then(|t| t.get("settled_pad"))
                .and_then(Value::as_bool)
                .unwrap_or(false);
            self.follow_room(tac, was_docked);
            if !self.docked || self.settled_pad {
                self.docked_port = None;
            } else if let Some(raw_port) = tac
                .and_then(|t| t.get("port").or_else(|| t.get("port_entry")))
                .and_then(Value::as_str)
            {
                self.docked_port = Self::normalize_port_slug(&sanitize(raw_port));
            }
            if comp != "bridge" {
                self.seated_at_helm = false;
            }
            if !was_aboard {
                self.pending_move_target = None;
                self.pending_interaction = None;
            }
            self.server_location_key.clone_from(&comp);
            if let Some((pt, _)) = &self.pending_move_target
                && pt == &comp
            {
                self.pending_move_target = None;
            }
            let now = self.last_tick.unwrap_or_else(Instant::now);
            let new_deck_rank = Self::ship_compartment_deck_rank(&comp);
            if !was_aboard {
                self.deck_transition_cue = None;
            } else if let Some(prev) = prev_deck_rank {
                if new_deck_rank > prev {
                    self.deck_transition_cue =
                        Some(("Climbing Stairs", now + Duration::from_millis(2400)));
                } else if new_deck_rank < prev {
                    self.deck_transition_cue =
                        Some(("Descending Stairs", now + Duration::from_millis(2400)));
                }
            }
            self.advance_pending_interaction_move(now);
            if !was_aboard
                || !self
                    .ship_rooms
                    .iter()
                    .any(|r| r.entry_id == self.active_location_key)
                || (self.active_location_key != comp && self.pending_move_target.is_none())
            {
                self.snap_to_room(&comp);
            }
            self.rebuild_actors_and_interactables(view, clean_self.as_deref());
            self.resume_pending_interaction_if_arrived();
            self.bump_scene();
            return;
        }

        // Station / OOC room
        self.aboard_ship = false;
        self.seated_at_helm = false;
        if was_aboard {
            self.pending_move_target = None;
            self.pending_interaction = None;
        }

        let atlas_pack = atlas
            .and_then(|a| {
                a.get("pack")
                    .or_else(|| a.get("neighborhood_pack"))
                    .and_then(Value::as_str)
            })
            .map(sanitize)
            .filter(|s| !s.is_empty());

        let want_pack = if let Some(p) = atlas_pack {
            p
        } else if mode_str == "simulator"
            || clean_name.to_ascii_lowercase().contains("simulator")
            || clean_name.to_ascii_lowercase().contains("red room")
            || clean_name.to_ascii_lowercase().contains("blue room")
        {
            "neighborhood.ooc_area".to_string()
        } else {
            "neighborhood.ceres_freeport".to_string()
        };

        let atlas_entry = atlas
            .and_then(|a| a.get("entry"))
            .and_then(Value::as_str)
            .map(sanitize)
            .filter(|s| !s.is_empty());

        if self.pack_id != want_pack {
            self.pack_id = want_pack.clone();
            self.missing_packs.remove(&want_pack);
            if let Some((r, p)) = self.neighborhood_cache.get(&want_pack).cloned() {
                self.rooms = r;
                self.portals = p;
            } else if want_pack == "neighborhood.ooc_area" || want_pack.contains("ooc") {
                let (r, p) = builtin_ooc_layout();
                self.rooms = r;
                self.portals = p;
                if !self.is_pack_loaded_current(&want_pack) {
                    self.pending_pack_requests.push(want_pack.clone());
                }
            } else if want_pack == "neighborhood.ceres_freeport" {
                let (r, p) = builtin_ceres_layout();
                self.rooms = r;
                self.portals = p;
                if !self.is_pack_loaded_current(&want_pack) {
                    self.pending_pack_requests.push(want_pack.clone());
                }
            } else {
                // Unknown/non-Ceres port whose neighborhood pack hasn't arrived yet:
                // create a placeholder room for the real entry (never falsely render Ceres!)
                // and queue an immediate `tacsim.content` pack request.
                let fallback_entry = atlas_entry
                    .clone()
                    .unwrap_or_else(|| "room.current".to_string());
                let kind = classify_room_kind(&fallback_entry, false, "indoor");
                self.rooms = vec![RoomGeom {
                    entry_id: fallback_entry,
                    name: clean_name.clone(),
                    floor: 0,
                    min_x: -12.0,
                    min_y: -10.0,
                    max_x: 12.0,
                    max_y: 10.0,
                    kind,
                }];
                self.portals = Vec::new();
                if !self.is_pack_loaded_current(&want_pack) {
                    self.pending_pack_requests.push(want_pack.clone());
                }
            }
        }

        // If the player moves to another room inside an uncached non-Ceres/non-OOC port
        // before its neighborhood pack arrives, keep the single placeholder synced to the
        // new `atlas_entry` so `server_location_key` snaps cleanly once the pack lands.
        if !self.neighborhood_cache.contains_key(&self.pack_id)
            && self.pack_id != "neighborhood.ceres_freeport"
            && self.pack_id != "neighborhood.ooc_area"
            && !self.pack_id.contains("ooc")
            && let Some(ref e) = atlas_entry
            && !self.rooms.iter().any(|r| r.entry_id == *e)
            && self.rooms.len() == 1
        {
            let kind = classify_room_kind(e, false, "indoor");
            self.rooms[0].entry_id.clone_from(e);
            self.rooms[0].name.clone_from(&clean_name);
            self.rooms[0].kind = kind;
        }

        let entry = atlas_entry
            .as_deref()
            .and_then(|e| {
                self.rooms
                    .iter()
                    .find(|r| r.entry_id == e)
                    .map(|r| r.entry_id.clone())
            })
            .or_else(|| {
                let lower = clean_name.trim().to_ascii_lowercase();
                self.rooms
                    .iter()
                    .find(|r| {
                        let rlow = r.name.to_ascii_lowercase();
                        rlow == lower || (!rlow.is_empty() && lower.contains(&rlow))
                    })
                    .map(|r| r.entry_id.clone())
            })
            .or_else(|| self.rooms.first().map(|r| r.entry_id.clone()))
            .unwrap_or_else(|| "room.c03_arrivals".to_string());

        self.server_location_key.clone_from(&entry);
        if let Some((pt, _)) = &self.pending_move_target
            && pt == &entry
        {
            self.pending_move_target = None;
        }
        let now = self.last_tick.unwrap_or_else(Instant::now);
        let new_floor = self
            .rooms
            .iter()
            .find(|r| r.entry_id == entry)
            .map(|r| r.floor);
        if was_aboard {
            self.deck_transition_cue = None;
        } else if let (Some(prev), Some(next)) = (prev_deck_rank, new_floor) {
            if next > prev {
                self.deck_transition_cue =
                    Some(("Climbing Stairs", now + Duration::from_millis(2400)));
            } else if next < prev {
                self.deck_transition_cue =
                    Some(("Descending Stairs", now + Duration::from_millis(2400)));
            }
        }
        self.advance_pending_interaction_move(now);
        if was_aboard
            || !self
                .rooms
                .iter()
                .any(|r| r.entry_id == self.active_location_key)
        {
            self.snap_to_room(&entry);
        } else if self.active_location_key != entry && self.pending_move_target.is_none() {
            let dist = self.find_room(&entry).map_or(99.0, |r| {
                let (cx, cy) = r.center();
                ((cx - self.you_x).powi(2) + (cy - self.you_y).powi(2)).sqrt()
            });
            if dist > 16.0 {
                self.snap_to_room(&entry);
            } else {
                self.active_location_key.clone_from(&entry);
            }
        }

        self.rebuild_actors_and_interactables(view, clean_self.as_deref());
        self.resume_pending_interaction_if_arrived();
        self.bump_scene();
    }

    /// Observe narrative speech for 2.5D/1P actor speech bubbles and drawer transcript.
    /// Always prunes expired bubbles and caps size even when `StationWalk` is closed (`SSH-H-03`).
    pub fn observe_narrative(
        &mut self,
        _kind: NarrativeKind,
        actor: Option<&ObjRef>,
        plain_text: &str,
        now: Instant,
    ) {
        self.speech_bubbles.retain(|_, (_, exp)| *exp > now);
        let clean = sanitize(plain_text);
        let trimmed = clean.trim();
        if trimmed.is_empty() {
            return;
        }
        if let Some(act) = actor {
            let clean_actor = sanitize(&act.name);
            let clean_id = sanitize(&act.id.to_string());
            let bubble = truncate_str(trimmed, MAX_SPEECH_CHARS);
            let exp = now + SPEECH_TTL;
            self.insert_speech_bubble(clean_id, bubble.clone(), exp);
            if !clean_actor.is_empty() {
                self.insert_speech_bubble(clean_actor.to_ascii_lowercase(), bubble, exp);
            }
            self.bump_scene();
        }
        if self.drawer.is_some() {
            let actor_prefix = actor.map(|a| sanitize(&a.name));
            for part in trimmed.lines() {
                let p = part.trim();
                if p.is_empty() {
                    continue;
                }
                let line = match actor_prefix.as_deref() {
                    Some(name) if !name.is_empty() => format!("{name}: {p}"),
                    _ => p.to_string(),
                };
                self.push_drawer_log(line);
            }
        }
    }

    fn insert_speech_bubble(&mut self, key: String, text: String, exp: Instant) {
        if key.is_empty() {
            return;
        }
        if !self.speech_bubbles.contains_key(&key) {
            while self.speech_bubbles.len() >= MAX_SPEECH_BUBBLES {
                let oldest = self
                    .speech_bubbles
                    .iter()
                    .min_by_key(|(_, (_, e))| *e)
                    .map(|(k, _)| k.clone());
                match oldest {
                    Some(k) => {
                        self.speech_bubbles.remove(&k);
                    }
                    None => break,
                }
            }
        }
        self.speech_bubbles.insert(key, (text, exp));
    }

    /// Puts the game's lines into the log of the open drawer. It shows them as they came and takes nothing
    /// from them.
    pub fn show_in_drawer(&mut self, text: &str) {
        if self.drawer.is_none() {
            return;
        }
        for raw_line in text.lines() {
            let clean = sanitize(raw_line);
            let trimmed = clean.trim();
            if !trimmed.is_empty() {
                self.push_drawer_log(trimmed.to_string());
            }
        }
    }

    /// Observe `port.trade` panel/query keyframe against live `crates/tacsim/src/client_sync.rs`
    /// (`build_port_trade_frame`) and run 1-click Quote-to-Accept verification (`SSH-H-02`, `C-20`).
    ///
    /// Any auto-accepted `+market/accept` command is queued once into `self.pending_orders`
    /// (retrieved via [`take_orders`](Self::take_orders)); returns whether to ask again after it.
    pub fn observe_port_trade(&mut self, data: &Value, now: Instant) -> bool {
        let mut asks_again = false;
        let Some(obj) = data.as_object() else {
            return false;
        };
        let mut visual_changed = false;
        let venue_before = self.current_venue.clone();
        let picked = self.picked_listing();
        let desks = self.shop_desks();

        let balance = obj
            .get("balance_minor")
            .or_else(|| obj.get("credits_minor"));
        self.credits_minor = balance.and_then(Value::as_i64).or(self.credits_minor);
        if let Some(bt) = obj.get("balance_text").and_then(Value::as_str) {
            self.balance_text = sanitize(bt);
        }
        if let Some(venue_val) = obj.get("venue") {
            if venue_val.is_null() {
                self.current_venue = None;
            } else if let Some(v) = venue_val.as_str() {
                let clean_v = sanitize(v);
                let trimmed = clean_v.trim();
                self.current_venue =
                    if trimmed.is_empty() || trimmed.chars().any(char::is_whitespace) {
                        None
                    } else {
                        Some(trimmed.to_string())
                    };
            }
        }
        if let Some(pn_val) = obj.get("port_name") {
            if pn_val.is_null() {
                self.port_name.clear();
            } else if let Some(pn) = pn_val.as_str() {
                self.port_name = sanitize(pn);
            }
        }
        if let Some(adp_val) = obj.get("aboard_docked_port") {
            if adp_val.is_null() {
                if !self.docked {
                    self.docked_port = None;
                }
            } else if let Some(adp) = adp_val.as_str() {
                self.docked_port = Self::normalize_port_slug(&sanitize(adp));
            }
        }
        if self.current_venue != venue_before {
            self.forget_port();
        }

        // Live `port.trade.ship` (`client_sync.rs:1296-1327`)
        if let Some(ship_val) = obj.get("ship") {
            if ship_val.is_null() {
                if !self.own_hull_name.is_empty()
                    || self.own_hull_id.is_some()
                    || self.stowage_loaded
                    || self.stowage.cargo_kg != 0
                    || !self.cargo_lots.is_empty()
                {
                    visual_changed = true;
                }
                self.own_hull_id = None;
                self.own_hull_name.clear();
                self.reset_stowage();
                self.place = super::voyage_strip::ShipPlace::default();
            } else if let Some(ship_obj) = ship_val.as_object() {
                let new_hull_id = ship_obj
                    .get("hull_id")
                    .map(|v| match v {
                        Value::String(s) => sanitize(s),
                        Value::Number(n) => n.to_string(),
                        _ => String::new(),
                    })
                    .filter(|s| !s.is_empty());
                let new_hull_name = ship_obj
                    .get("hull_name")
                    .and_then(Value::as_str)
                    .map(sanitize);
                let ship_changed = match (&self.own_hull_id, &new_hull_id) {
                    (Some(old), Some(new)) => old != new,
                    (None, Some(_)) => !self.own_hull_name.is_empty() || self.stowage_loaded,
                    _ => new_hull_name
                        .as_deref()
                        .is_some_and(|n| !self.own_hull_name.is_empty() && self.own_hull_name != n),
                };
                if let Some(hid) = new_hull_id {
                    if self.own_hull_id.as_deref() != Some(hid.as_str()) {
                        visual_changed = true;
                    }
                    self.own_hull_id = Some(hid);
                }
                if let Some(clean_h) = new_hull_name
                    && self.own_hull_name != clean_h
                {
                    self.own_hull_name = clean_h;
                    visual_changed = true;
                }
                if let Some(unit) = ship_obj.get("unit").and_then(Value::as_str) {
                    let slug = normalize_unit_slug(&sanitize(unit));
                    if !slug.is_empty() && !self.is_pack_loaded_current(&slug) {
                        self.pending_pack_requests.push(slug);
                    }
                }
                if ship_changed {
                    self.last_trade_snapshot = None;
                }
                let stowage_val = ship_obj.get("stowage");
                if let Some(st) = stowage_val.and_then(Value::as_object) {
                    let old_kg = self.stowage.cargo_kg;
                    if ship_changed {
                        self.reset_stowage();
                    }
                    self.decode_stowage_obj(st);
                    if ship_changed || self.stowage.cargo_kg != old_kg {
                        visual_changed = true;
                    }
                } else if ship_changed || stowage_val.is_some_and(Value::is_null) {
                    self.reset_stowage();
                    visual_changed = true;
                }
                self.follow_feed(ship_val, now);
            }
        }

        // Wave G: Daily corridor market bulletins (`port.trade.market_bulletins`)
        if let Some(mb_val) = obj.get("market_bulletins") {
            if mb_val.is_null() {
                self.bulletins = None;
            } else if let Some(b) = super::trade_desk::MarketBulletinState::decode(mb_val) {
                self.bulletins = Some(b);
            }
        }

        // Wave H: Port storage locker (`port.trade.locker`)
        if let Some(lk_val) = obj.get("locker") {
            if lk_val.is_null() {
                self.locker = None;
            } else if let Some(lk) = super::trade_desk::LockerState::decode(lk_val) {
                self.locker = Some(lk);
            }
        }

        // Legacy top-level `stowage` fallback
        if let Some(stowage_val) = obj.get("stowage") {
            if stowage_val.is_null() {
                if self.stowage_loaded || self.stowage.cargo_kg != 0 || !self.cargo_lots.is_empty()
                {
                    visual_changed = true;
                }
                self.reset_stowage();
            } else if let Some(st) = stowage_val.as_object() {
                let old_kg = self.stowage.cargo_kg;
                self.decode_stowage_obj(st);
                if self.stowage.cargo_kg != old_kg {
                    visual_changed = true;
                }
            }
        }

        // Live `port.trade.berth` (`port/ship.rs:1593-1647`)
        if let Some(berth_val) = obj.get("berth") {
            if berth_val.is_null() {
                if !self.berth_docked_hulls.is_empty() {
                    self.berth_docked_hulls.clear();
                    visual_changed = true;
                }
            } else if let Some(berth) = berth_val.as_object() {
                if let Some(dh_arr) = berth.get("docked_hulls").and_then(Value::as_array) {
                    let mut parsed = Vec::new();
                    for item in dh_arr.iter().take(16) {
                        let id = item
                            .get("id")
                            .and_then(Value::as_str)
                            .map(sanitize)
                            .unwrap_or_default();
                        let name = item
                            .get("name")
                            .and_then(Value::as_str)
                            .map(sanitize)
                            .unwrap_or_default();
                        let unit = item
                            .get("unit")
                            .and_then(Value::as_str)
                            .map(sanitize)
                            .unwrap_or_default();
                        if !name.is_empty() {
                            parsed.push(DockedHullInfo { id, name, unit });
                        }
                    }
                    self.berth_docked_hulls = parsed;
                    visual_changed = true;
                }
                if let Some(own_name_val) = berth.get("own_hull_name") {
                    if let Some(n) = own_name_val.as_str() {
                        let clean = sanitize(n);
                        if self.own_hull_name != clean {
                            self.own_hull_name = clean;
                            visual_changed = true;
                        }
                    } else if own_name_val.is_null() && obj.get("ship").is_none() {
                        self.own_hull_name.clear();
                        visual_changed = true;
                    }
                }
                if let Some(dh) = berth.get("own_hull_docked_here").and_then(Value::as_bool) {
                    self.own_hull_docked_here = dh;
                }
            }
        }

        // Live `port.trade.simulator` (`port/ship.rs:1652-1706`)
        if let Some(sim_val) = obj.get("simulator") {
            if sim_val.is_null() {
                self.simulator = None;
            } else if let Some(sim_obj) = sim_val.as_object() {
                let mut slots = Vec::new();
                if let Some(s_arr) = sim_obj.get("slots").and_then(Value::as_array) {
                    for s in s_arr.iter().take(16) {
                        slots.push(SimulatorSlotInfo {
                            team: s
                                .get("team")
                                .and_then(Value::as_str)
                                .map(sanitize)
                                .unwrap_or_default(),
                            index: s.get("index").and_then(Value::as_u64).unwrap_or(0),
                            pilot_name: s
                                .get("pilot_name")
                                .and_then(Value::as_str)
                                .map(sanitize)
                                .unwrap_or_default(),
                            unit: s
                                .get("unit")
                                .and_then(Value::as_str)
                                .map(sanitize)
                                .unwrap_or_default(),
                            seated: s.get("seated").and_then(Value::as_bool).unwrap_or(false),
                        });
                    }
                }
                let mut tournaments = Vec::new();
                if let Some(t_arr) = sim_obj.get("tournaments").and_then(Value::as_array) {
                    for t in t_arr.iter().take(8) {
                        let mut leaderboard = Vec::new();
                        if let Some(l_arr) = t.get("leaderboard").and_then(Value::as_array) {
                            for (idx, row) in l_arr.iter().take(10).enumerate() {
                                leaderboard.push(SimulatorTournamentRowInfo {
                                    rank: row
                                        .get("rank")
                                        .and_then(Value::as_u64)
                                        .unwrap_or((idx + 1) as u64),
                                    pilot_name: row
                                        .get("pilot_name")
                                        .and_then(Value::as_str)
                                        .map(sanitize)
                                        .unwrap_or_default(),
                                    hull_name: row
                                        .get("hull_name")
                                        .and_then(Value::as_str)
                                        .map(sanitize)
                                        .unwrap_or_default(),
                                    score: row.get("score").and_then(Value::as_u64).unwrap_or(0),
                                    medal: row
                                        .get("medal")
                                        .and_then(Value::as_str)
                                        .filter(|s| !s.is_empty() && *s != "None")
                                        .map(sanitize),
                                    elapsed_ms: row
                                        .get("elapsed_ms")
                                        .and_then(Value::as_i64)
                                        .unwrap_or(0),
                                    digest: row
                                        .get("digest")
                                        .and_then(Value::as_str)
                                        .map(sanitize)
                                        .unwrap_or_default(),
                                    relay_delay_s: row
                                        .get("relay_delay_s")
                                        .and_then(Value::as_u64)
                                        .unwrap_or(0),
                                });
                            }
                        }
                        tournaments.push(SimulatorTournamentDrillInfo {
                            id: t
                                .get("id")
                                .and_then(Value::as_str)
                                .map(sanitize)
                                .unwrap_or_default(),
                            title: t
                                .get("title")
                                .and_then(Value::as_str)
                                .map(sanitize)
                                .unwrap_or_default(),
                            target_s: t.get("target_s").and_then(Value::as_u64).unwrap_or(180),
                            my_best_score: t.get("my_best_score").and_then(Value::as_u64),
                            my_best_rank: t.get("my_best_rank").and_then(Value::as_u64),
                            my_best_medal: t
                                .get("my_best_medal")
                                .and_then(Value::as_str)
                                .filter(|s| !s.is_empty() && *s != "None")
                                .map(sanitize),
                            leaderboard,
                        });
                    }
                }
                let sim_my_unit = sim_obj.get("my_unit").and_then(Value::as_str).map(sanitize);
                let sim_max_ai = sim_obj
                    .get("max_ai_per_side")
                    .and_then(Value::as_u64)
                    .unwrap_or(6);
                // B-108: seed local setup builder from server-reported SimulatorState.
                if let Some(ref unit_name) = sim_my_unit
                    && let Some(idx) =
                        super::ground_tactics::SIM_CHASSIS_DOSSIERS
                            .iter()
                            .position(|d| {
                                d.id.eq_ignore_ascii_case(unit_name)
                                    || d.title.eq_ignore_ascii_case(unit_name)
                            })
                {
                    self.sim_chassis_idx = idx;
                }
                self.sim_ai_count = self.sim_ai_count.clamp(1, sim_max_ai.clamp(1, 6));
                self.simulator = Some(SimulatorState {
                    is_ship_sim: sim_obj
                        .get("is_ship_sim")
                        .and_then(Value::as_bool)
                        .unwrap_or(false),
                    rig_name: sim_obj
                        .get("rig_name")
                        .and_then(Value::as_str)
                        .map(sanitize),
                    hull_name: sim_obj
                        .get("hull_name")
                        .and_then(Value::as_str)
                        .map(sanitize),
                    max_pods: sim_obj.get("max_pods").and_then(Value::as_u64).unwrap_or(2),
                    max_ai_per_side: sim_max_ai,
                    relay_delay_s: sim_obj
                        .get("relay_delay_s")
                        .and_then(Value::as_u64)
                        .unwrap_or(0),
                    relay_summary: sim_obj
                        .get("relay_summary")
                        .and_then(Value::as_str)
                        .map(sanitize),
                    arena: sim_obj
                        .get("arena")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default(),
                    match_state: sim_obj
                        .get("match_state")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default(),
                    my_team: sim_obj.get("my_team").and_then(Value::as_str).map(sanitize),
                    my_unit: sim_my_unit,
                    slots,
                    tournaments,
                    last_debrief: sim_obj
                        .get("last_debrief")
                        .and_then(Value::as_object)
                        .and_then(|d| {
                            let drill_id = d
                                .get("drill_id")
                                .and_then(Value::as_str)
                                .map(sanitize)
                                .unwrap_or_default();
                            if drill_id.is_empty() {
                                return None;
                            }
                            Some(SimulatorDebriefInfo {
                                drill_title: d
                                    .get("drill_title")
                                    .and_then(Value::as_str)
                                    .map(sanitize)
                                    .unwrap_or_else(|| drill_id.clone()),
                                drill_id,
                                outcome: d
                                    .get("outcome")
                                    .and_then(Value::as_str)
                                    .map(sanitize)
                                    .unwrap_or_else(|| "done".to_string()),
                                score: d.get("score").and_then(Value::as_u64).unwrap_or(0),
                                medal: d
                                    .get("medal")
                                    .and_then(Value::as_str)
                                    .map(sanitize)
                                    .filter(|s| !s.is_empty() && !s.eq_ignore_ascii_case("none")),
                                next_medal: d
                                    .get("next_medal")
                                    .and_then(Value::as_str)
                                    .map(sanitize)
                                    .filter(|s| !s.is_empty()),
                                next_medal_score: d.get("next_medal_score").and_then(Value::as_u64),
                                elapsed_ms: d
                                    .get("elapsed_ms")
                                    .and_then(Value::as_u64)
                                    .unwrap_or(0),
                                kills: d.get("kills").and_then(Value::as_u64).unwrap_or(0),
                                hits: d.get("hits").and_then(Value::as_u64).unwrap_or(0),
                                shots: d.get("shots").and_then(Value::as_u64).unwrap_or(0),
                                integrity_pct: d
                                    .get("integrity_pct")
                                    .and_then(Value::as_u64)
                                    .unwrap_or(0),
                                rank: d.get("rank").and_then(Value::as_u64),
                                is_new_pb: d
                                    .get("is_new_pb")
                                    .and_then(Value::as_bool)
                                    .unwrap_or(false),
                                previous_best_score: d
                                    .get("previous_best_score")
                                    .and_then(Value::as_u64),
                                digest: d
                                    .get("digest")
                                    .and_then(Value::as_str)
                                    .map(sanitize)
                                    .unwrap_or_default(),
                                relay_delay_s: d
                                    .get("relay_delay_s")
                                    .and_then(Value::as_u64)
                                    .unwrap_or(0),
                                next_drill_id: d
                                    .get("next_drill_id")
                                    .and_then(Value::as_str)
                                    .map(sanitize)
                                    .unwrap_or_default(),
                            })
                        }),
                });
            }
        }

        // Live `port.trade.listings[]` (`client_sync.rs:1280-1292`; 48e L8, clients:G3)
        if let Some(listings_arr) = obj.get("listings").and_then(Value::as_array) {
            self.decode_shops(obj.get("shops"));
            // A further page belongs to the list only where the list ends. A refresh may have been
            // answered since that page was asked for, and it begins the list anew.
            let after = data["params"]["after"].as_u64();
            let belongs = after.is_none() || after == self.trade_next_after;
            let (mut old_asks, mut old_bids) = (Vec::new(), Vec::new());
            if belongs {
                let next = obj.get("next_after").and_then(Value::as_u64);
                self.trade_next_after = next.filter(|next| after.is_none_or(|after| *next < after));
                self.trade_page = None;
                // The rows of the page are new. Those behind it stay on the open board until their page is read again.
                let from = after.map_or(i64::MAX, purchase::listing_id);
                let to = self.trade_next_after.map_or(0, purchase::listing_id);
                let keeps = after.is_some() || self.board_open();
                old_asks = std::mem::take(&mut self.asks);
                old_bids = std::mem::take(&mut self.bids);
                self.asks = old_asks
                    .extract_if(.., |ask| ask.listing_id >= from)
                    .collect();
                self.bids = old_bids
                    .extract_if(.., |bid| bid.listing_id >= from)
                    .collect();
                old_asks.retain(|ask| keeps && ask.listing_id < to);
                old_bids.retain(|bid| keeps && bid.listing_id < to);
            }
            for item in listings_arr.iter().take(128).filter(|_| belongs) {
                let lid = item
                    .get("id")
                    .or_else(|| item.get("listing_id"))
                    .and_then(Value::as_i64)
                    .unwrap_or(0);
                let gid = item
                    .get("good")
                    .and_then(Value::as_str)
                    .map(sanitize)
                    .unwrap_or_default();
                if lid <= 0 || gid.is_empty() {
                    continue;
                }
                let side = item.get("side").and_then(Value::as_str).unwrap_or("ask");
                let (meta_name, mass_kg, vol_dm3) = self.lookup_goods_meta(&gid);
                let gname = item
                    .get("good_label")
                    .and_then(Value::as_str)
                    .map(sanitize)
                    .filter(|s| !s.is_empty())
                    .unwrap_or(meta_name);
                let vendor_name = item
                    .get("vendor_name")
                    .and_then(Value::as_str)
                    .map(sanitize)
                    .unwrap_or_default();
                let qty = item
                    .get("available_qty")
                    .or_else(|| item.get("quantity"))
                    .or_else(|| item.get("qty"))
                    .and_then(Value::as_i64);
                let price = item
                    .get("unit_price_minor")
                    .or_else(|| item.get("price_minor"))
                    .and_then(Value::as_i64);
                let funded = item.get("funded").and_then(Value::as_bool);
                let shop = item.get("shop").and_then(Value::as_str).map(sanitize);
                if side == "bid" {
                    if !self.bids.iter().any(|b| b.listing_id == lid) && self.bids.len() < 256 {
                        self.bids.push(BidRow {
                            listing_id: lid,
                            good_id: gid,
                            good_name: gname,
                            vendor_name,
                            shop,
                            quantity_wanted: qty,
                            unit_price_minor: price,
                            funded,
                        });
                    }
                } else if !self.asks.iter().any(|a| a.listing_id == lid) && self.asks.len() < 256 {
                    self.asks.push(AskRow {
                        listing_id: lid,
                        good_id: gid,
                        good_name: gname,
                        vendor_name,
                        shop,
                        quantity: qty,
                        sold_whole: item.get("is_exact_lot").and_then(Value::as_bool) == Some(true),
                        unit_price_minor: price,
                        unit_mass_kg: mass_kg,
                        unit_vol_dm3: vol_dm3,
                    });
                }
            }
            if belongs && self.reads_on() {
                self.asks.append(&mut old_asks);
                self.bids.append(&mut old_bids);
                if self.board_open() {
                    self.trade_page = self.trade_next_after;
                }
            }
        } else {
            // Legacy separate `asks` / `bids` fallback
            if let Some(asks_arr) = obj.get("asks").and_then(Value::as_array) {
                self.asks.clear();
                for item in asks_arr.iter().take(64) {
                    let lid = item
                        .get("listing_id")
                        .or_else(|| item.get("id"))
                        .and_then(Value::as_i64)
                        .unwrap_or(0);
                    let gid = item
                        .get("good")
                        .or_else(|| item.get("good_id"))
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    if lid <= 0 || gid.is_empty() {
                        continue;
                    }
                    let (gname, mass_kg, vol_dm3) = self.lookup_goods_meta(&gid);
                    let qty = item
                        .get("available_qty")
                        .or_else(|| item.get("quantity"))
                        .or_else(|| item.get("qty"))
                        .and_then(Value::as_i64);
                    let price = item
                        .get("unit_price_minor")
                        .or_else(|| item.get("price_minor"))
                        .and_then(Value::as_i64);
                    self.asks.push(AskRow {
                        listing_id: lid,
                        good_id: gid,
                        good_name: gname,
                        vendor_name: String::new(),
                        shop: None,
                        quantity: qty,
                        sold_whole: false,
                        unit_price_minor: price,
                        unit_mass_kg: mass_kg,
                        unit_vol_dm3: vol_dm3,
                    });
                }
            }

            if let Some(bids_arr) = obj.get("bids").and_then(Value::as_array) {
                self.bids.clear();
                for item in bids_arr.iter().take(64) {
                    let lid = item
                        .get("listing_id")
                        .or_else(|| item.get("id"))
                        .and_then(Value::as_i64)
                        .unwrap_or(0);
                    let gid = item
                        .get("good")
                        .or_else(|| item.get("good_id"))
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    if lid <= 0 || gid.is_empty() {
                        continue;
                    }
                    let (gname, _, _) = self.lookup_goods_meta(&gid);
                    let qty = item
                        .get("available_qty")
                        .or_else(|| item.get("quantity_wanted"))
                        .or_else(|| item.get("quantity"))
                        .and_then(Value::as_i64);
                    let price = item
                        .get("unit_price_minor")
                        .or_else(|| item.get("price_minor"))
                        .and_then(Value::as_i64);
                    self.bids.push(BidRow {
                        listing_id: lid,
                        good_id: gid,
                        good_name: gname,
                        vendor_name: String::new(),
                        shop: None,
                        quantity_wanted: qty,
                        unit_price_minor: price,
                        funded: None,
                    });
                }
            }
        }

        // Legacy top-level `cargo` / `lots` fallback if `ship.stowage.items` was not present
        if let Some(cargo_arr) = obj
            .get("cargo")
            .or_else(|| obj.get("lots"))
            .and_then(Value::as_array)
        {
            self.decode_cargo_items_arr(cargo_arr);
        }

        // Live `port.trade.open_quotes[]` (`client_sync.rs:1188-1220`), fallback `own.quotes` / `quotes`
        if let Some(q_arr) = obj
            .get("open_quotes")
            .or_else(|| obj.get("own").and_then(|o| o.get("quotes")))
            .or_else(|| obj.get("quotes"))
            .and_then(Value::as_array)
        {
            self.own_quotes.clear();
            for q in q_arr.iter().take(64) {
                let qid = q
                    .get("quote_id")
                    .or_else(|| q.get("id"))
                    .map(|v| match v {
                        Value::String(s) => sanitize(s),
                        Value::Number(n) => n.to_string(),
                        _ => String::new(),
                    })
                    .unwrap_or_default();
                let lid = q.get("listing_id").and_then(Value::as_i64).unwrap_or(0);
                let qty = q
                    .get("quantity")
                    .or_else(|| q.get("qty"))
                    .and_then(Value::as_i64)
                    .unwrap_or(0);
                let uprice = q
                    .get("unit_price_minor")
                    .and_then(Value::as_i64)
                    .unwrap_or(0);
                let total_minor = q.get("total_minor").and_then(Value::as_i64);
                let expired = q.get("expired").and_then(Value::as_bool).unwrap_or(false);
                if !qid.is_empty() {
                    // The server sends only live quotes (`build_open_quotes_json`).
                    self.own_quotes.push(OwnQuoteRow {
                        quote_id: qid,
                        listing_id: lid,
                        quantity: qty,
                        unit_price_minor: uprice,
                        total_minor,
                        expired,
                    });
                }
            }
        }

        // Verify pending 1-click Quote -> Accept: require exact `listing_id`, exact `quantity`,
        // a fresh `quote_id` not present prior to `+market/quote`, and total <= authorized total.
        if let Some(pq) = self.pending_quote.clone() {
            if now.saturating_duration_since(pq.created_at) > spending::QUOTE_WAIT {
                self.pending_quote = None;
            } else if let Some(matched) = self.own_quotes.iter().find(|q| {
                !q.expired
                    && q.listing_id > 0
                    && q.listing_id == pq.listing_id
                    && q.quantity > 0
                    && q.quantity == pq.quantity
                    && !pq.prior_quote_ids.contains(&q.quote_id)
            }) {
                self.pending_quote = None;
                let effective_total = matched
                    .total_minor
                    .or_else(|| matched.unit_price_minor.checked_mul(matched.quantity));
                let within_authorized = matched.unit_price_minor >= 0
                    && matched.unit_price_minor <= pq.max_unit_price_minor
                    && effective_total
                        .is_some_and(|tot| tot >= 0 && tot <= pq.authorized_total_minor);
                if within_authorized {
                    let accept = format!("+market/accept {}", matched.quote_id);
                    self.push_drawer_log(format!(
                        "[QUOTE VERIFIED] Accepting #{} ({} units)...",
                        matched.quote_id, matched.quantity
                    ));
                    self.pending_orders.push(accept);
                    self.spending.went_out(spending::BOARD);
                    asks_again = true;
                } else {
                    self.push_drawer_log(format!(
                        "[PRICE MOVED] Nothing was bought. It costs {} now, and you agreed to {}.",
                        effective_total.map_or_else(|| "too much".to_string(), format_credits),
                        format_credits(pq.authorized_total_minor),
                    ));
                }
            }
        }

        self.sort_trade_listings(picked);
        if self.shop_due && obj.contains_key("listings") {
            self.show_first_shop();
            self.shop_due &= self.reads_on();
        }
        if self.quest_bid_due && obj.contains_key("listings") {
            self.show_quest_bid();
            self.quest_bid_due &= self.reads_on();
        }
        // A shorter list keeps the cursor on its last row, where it is drawn.
        if self.drawer == Some(PortDrawerKind::Trade) {
            let last = self.trade_row_count().saturating_sub(1);
            self.cursor_row = self.cursor_row.min(last);
        }
        // Wave D: Diff consecutive `port.trade` snapshots for live delta notifications.
        if self.stowage_loaded
            && let Some(credits_minor) = self.credits_minor
        {
            let curr_snap = super::trade_desk::TradeDeltaSnapshot {
                credits_minor,
                cargo_kg: self.stowage.cargo_kg,
                reaction_kg: self.stowage.reaction_kg,
                stores_days: self.stowage.stores_days,
            };
            if let Some(prev_snap) = self.last_trade_snapshot {
                let deltas = super::trade_desk::diff_trade_deltas(prev_snap, curr_snap);
                for msg in deltas {
                    if self.drawer.is_some() {
                        self.push_drawer_log(format!("[Delta] {msg}"));
                    }
                    self.trade_delta_toasts.push(msg);
                }
            }
            self.last_trade_snapshot = Some(curr_snap);
        }
        if (self.aboard_ship && self.active_location_key == "bay")
            || self.quest_mining_status.is_some()
            || self.shop_desks() != desks
        {
            self.rebuild_last_room_interactions();
        }
        if visual_changed {
            self.bump_scene();
        }
        asks_again
    }

    /// Observe `tacsim.content` manifest or pack JSON keyframe (`SSH-C-02`, `C-18`).
    /// Always requests packs with `{"op":"pack","id":id}` and deduplicates requests so
    /// manifests never trigger an infinite request storm.
    pub fn observe_tacsim_content(&mut self, data: &Value) -> Vec<(String, Value)> {
        let mut followups = Vec::new();
        let Some(obj) = data.as_object() else {
            return followups;
        };
        let op = obj.get("op").and_then(Value::as_str);
        if op == Some("manifest") || (op != Some("pack") && obj.get("packs").is_some()) {
            if let Some(packs) = obj.get("packs").and_then(Value::as_array) {
                let mut next_manifest = HashMap::new();
                for p in packs {
                    let id = p
                        .get("id")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    if id.is_empty() {
                        continue;
                    }
                    let sha = p
                        .get("sha256")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    next_manifest.insert(id, sha);
                }
                if next_manifest != self.manifest_packs {
                    self.manifest_packs = next_manifest;
                    self.manifest_gen = self.manifest_gen.wrapping_add(1);
                }
            }
            // Request only the packs we actually need right now (goods, active neighborhood, active ship unit).
            let wanted = [
                "goods".to_string(),
                self.pack_id.clone(),
                self.ship_unit_id.clone(),
            ];
            for id in wanted {
                let available =
                    self.manifest_packs.is_empty() || self.manifest_packs.contains_key(&id);
                if available && self.try_enqueue_pack(&id) {
                    followups.push((
                        TACSIM_CONTENT_FEED.to_string(),
                        json!({ "op": "pack", "id": id }),
                    ));
                }
            }
            return followups;
        }

        let id = obj
            .get("id")
            .and_then(Value::as_str)
            .map(sanitize)
            .unwrap_or_default();
        let requested_id = obj
            .get("requested_id")
            .and_then(Value::as_str)
            .map(sanitize)
            .unwrap_or_default();
        let effective_id = if !id.is_empty() {
            id.clone()
        } else {
            requested_id.clone()
        };
        if !id.is_empty() {
            self.in_flight_packs.remove(&id);
        }
        if !requested_id.is_empty() {
            self.in_flight_packs.remove(&requested_id);
        }

        if obj.get("found").and_then(Value::as_bool) == Some(false) {
            // Do NOT mark missing packs as loaded; record the current manifest generation so
            // duplicate identical manifests don't spin, while a new manifest/revision or revisit retries.
            if !effective_id.is_empty() {
                self.missing_packs
                    .insert(effective_id.clone(), self.manifest_gen);
            }
            if !requested_id.is_empty() && requested_id != effective_id {
                self.missing_packs.insert(requested_id, self.manifest_gen);
            }
            return followups;
        }

        let category = obj.get("category").and_then(Value::as_str).unwrap_or("");
        let parsed_pack = match obj.get("json") {
            Some(Value::String(s)) => serde_json::from_str::<Value>(s).ok(),
            Some(v @ Value::Object(_)) => Some(v.clone()),
            _ => obj.get("pack").cloned(),
        };
        let Some(pack_val) = parsed_pack else {
            return followups;
        };

        let pack_sha = obj
            .get("sha256")
            .and_then(Value::as_str)
            .map(sanitize)
            .filter(|s| !s.is_empty())
            .or_else(|| {
                self.manifest_packs
                    .get(&effective_id)
                    .cloned()
                    .filter(|s| !s.is_empty())
            })
            .unwrap_or_default();
        if !effective_id.is_empty() {
            self.loaded_packs
                .insert(effective_id.clone(), pack_sha.clone());
            self.missing_packs.remove(&effective_id);
        }
        if !requested_id.is_empty() && requested_id != effective_id {
            self.loaded_packs.insert(requested_id.clone(), pack_sha);
            self.missing_packs.remove(&requested_id);
        }

        // 1. Goods pack (`goods.json`: `goods[]` with `measures["si.mass_kg"]`, `measures["si.volume_l"]`)
        if effective_id == "goods" || category == "market" || pack_val.get("goods").is_some() {
            self.parse_goods_pack(&pack_val);
            return followups;
        }

        // 2. Neighborhood pack (`neighborhood.*`: `entries` with `kind: "room"` & `kind: "exit"`)
        if category == "neighborhood" || effective_id.starts_with("neighborhood.") {
            if let Some((rooms, portals)) = parse_neighborhood_pack(&pack_val) {
                let key = if effective_id.is_empty() {
                    self.pack_id.clone()
                } else {
                    effective_id.clone()
                };
                self.neighborhood_cache
                    .insert(key.clone(), (rooms.clone(), portals.clone()));
                if !self.aboard_ship && key == self.pack_id {
                    self.rooms = rooms;
                    self.portals = portals;
                    let target = self.server_location_key.clone();
                    if self.rooms.iter().any(|r| r.entry_id == target) {
                        self.snap_to_room(&target);
                    } else if let Some(by_name) = self
                        .rooms
                        .iter()
                        .find(|r| {
                            let rlow = r.name.to_ascii_lowercase();
                            let tlow = self.room_title.trim().to_ascii_lowercase();
                            rlow == tlow || (!rlow.is_empty() && tlow.contains(&rlow))
                        })
                        .map(|r| r.entry_id.clone())
                    {
                        self.server_location_key.clone_from(&by_name);
                        self.snap_to_room(&by_name);
                    } else if let Some(first) = self.rooms.first().map(|r| r.entry_id.clone()) {
                        self.snap_to_room(&first);
                    }
                    self.rebuild_last_room_interactions();
                    self.bump_scene();
                }
            }
            return followups;
        }

        // 3. Ship Unit interior pack (`entries.*.def.interior`)
        if (category == "unit" || has_unit_interior(&pack_val))
            && let Some((sr, sp)) = parse_unit_interior_pack(&pack_val)
        {
            let slug = normalize_unit_slug(&effective_id);
            if !slug.is_empty() {
                self.unit_cache
                    .insert(slug.clone(), (sr.clone(), sp.clone()));
            }
            if slug == self.ship_unit_id || (self.aboard_ship && slug.is_empty()) {
                self.ship_rooms = sr;
                self.ship_portals = sp;
                if self.aboard_ship {
                    let target = self.server_location_key.clone();
                    if self.ship_rooms.iter().any(|r| r.entry_id == target) {
                        self.snap_to_room(&target);
                    }
                    self.rebuild_last_room_interactions();
                }
                self.bump_scene();
            }
        }

        followups
    }

    fn rebuild_last_room_interactions(&mut self) {
        if let Some(view) = self.last_room_view.clone() {
            let self_name = self.last_self_name.clone();
            self.rebuild_actors_and_interactables(&view, self_name.as_deref());
        }
    }

    fn parse_goods_pack(&mut self, pack_val: &Value) {
        if let Some(goods_arr) = pack_val.get("goods").and_then(Value::as_array) {
            for item in goods_arr {
                let Some(gid_raw) = item.get("id").and_then(Value::as_str) else {
                    continue;
                };
                let gid = sanitize(gid_raw);
                if gid.is_empty() {
                    continue;
                }
                let label = item
                    .get("label")
                    .or_else(|| item.get("name"))
                    .and_then(Value::as_str)
                    .map(sanitize)
                    .filter(|s| !s.is_empty())
                    .unwrap_or_else(|| gid.clone());
                let measures = item.get("measures").and_then(Value::as_object);
                let mass = measures
                    .and_then(|m| m.get("si.mass_kg"))
                    .or_else(|| item.get("unit_mass_kg"))
                    .or_else(|| item.get("mass_kg"))
                    .and_then(Value::as_i64)
                    .unwrap_or(1000)
                    .max(1);
                let vol = measures
                    .and_then(|m| m.get("si.volume_l"))
                    .or_else(|| item.get("unit_volume_dm3"))
                    .or_else(|| item.get("volume_dm3"))
                    .and_then(Value::as_i64)
                    .unwrap_or(1000)
                    .max(1);
                if let Some(unit) = item.get("ledger_unit").and_then(Value::as_str) {
                    self.goods_units.insert(gid.clone(), sanitize(unit));
                }
                self.goods_meta.insert(gid, (label, mass, vol));
            }
            self.refresh_trade_rows_from_goods_meta();
            return;
        }
        // Legacy `entries` fallback
        if let Some(entries) = pack_val.get("entries").and_then(Value::as_object) {
            for (gid, gval) in entries {
                let clean_gid = sanitize(gid);
                let name = gval
                    .get("label")
                    .or_else(|| gval.get("name"))
                    .and_then(Value::as_str)
                    .map(sanitize)
                    .unwrap_or_else(|| clean_gid.clone());
                let mass = gval
                    .get("unit_mass_kg")
                    .or_else(|| gval.get("mass_kg"))
                    .and_then(Value::as_i64)
                    .unwrap_or(1000)
                    .max(1);
                let vol = gval
                    .get("unit_volume_dm3")
                    .or_else(|| gval.get("volume_dm3"))
                    .and_then(Value::as_i64)
                    .unwrap_or(1000)
                    .max(1);
                self.goods_meta.insert(clean_gid, (name, mass, vol));
            }
            self.refresh_trade_rows_from_goods_meta();
        }
    }

    fn refresh_trade_rows_from_goods_meta(&mut self) {
        let mut changed = false;
        let asks_meta: Vec<Option<(String, i64, i64)>> = self
            .asks
            .iter()
            .map(|a| self.lookup_goods_meta_opt(&a.good_id))
            .collect();
        for (ask, meta) in self.asks.iter_mut().zip(asks_meta) {
            if let Some((label, mass_kg, vol_dm3)) = meta {
                if ask.unit_mass_kg != mass_kg || ask.unit_vol_dm3 != vol_dm3 {
                    ask.unit_mass_kg = mass_kg;
                    ask.unit_vol_dm3 = vol_dm3;
                    changed = true;
                }
                if (ask.good_name.is_empty() || ask.good_name == ask.good_id)
                    && ask.good_name != label
                {
                    ask.good_name = label;
                    changed = true;
                }
            }
        }
        let bids_meta: Vec<Option<(String, i64, i64)>> = self
            .bids
            .iter()
            .map(|b| self.lookup_goods_meta_opt(&b.good_id))
            .collect();
        for (bid, meta) in self.bids.iter_mut().zip(bids_meta) {
            if let Some((label, _, _)) = meta
                && (bid.good_name.is_empty() || bid.good_name == bid.good_id)
                && bid.good_name != label
            {
                bid.good_name = label;
                changed = true;
            }
        }
        let lots_meta: Vec<Option<(String, i64, i64)>> = self
            .cargo_lots
            .iter()
            .map(|l| self.lookup_goods_meta_opt(&l.good_id))
            .collect();
        for (lot, meta) in self.cargo_lots.iter_mut().zip(lots_meta) {
            if let Some((label, _, _)) = meta
                && (lot.good_name.is_empty() || lot.good_name == lot.good_id)
                && lot.good_name != label
            {
                lot.good_name = label;
                changed = true;
            }
        }
        if changed {
            self.bump_scene();
        }
    }

    fn lookup_goods_meta_opt(&self, gid: &str) -> Option<(String, i64, i64)> {
        if let Some(v) = self.goods_meta.get(gid) {
            return Some(v.clone());
        }
        let stripped = gid
            .strip_prefix("tacsim:")
            .or_else(|| gid.strip_prefix("tacsim."))
            .unwrap_or(gid);
        if let Some(v) = self.goods_meta.get(stripped) {
            return Some(v.clone());
        }
        None
    }

    fn lookup_goods_meta(&self, gid: &str) -> (String, i64, i64) {
        self.lookup_goods_meta_opt(gid)
            .unwrap_or_else(|| (gid.to_string(), 1000, 1000))
    }

    /// Wave 198: Triggers a timed avatar gesture badge in the Port Walk HUD.
    pub fn trigger_player_emote(&mut self, kind: WalkEmoteKind, now: Instant) {
        self.active_emote = Some((kind, now + Duration::from_millis(2400)));
        self.bump_scene();
    }

    /// Wave 198: Observes an outgoing player command to trigger matching expressive avatar emotes.
    pub fn observe_player_command(&mut self, cmd: &str, now: Instant) {
        if let Some(kind) = infer_emote_from_command(cmd) {
            self.trigger_player_emote(kind, now);
        }
    }

    /// Current active avatar emote kind, if any.
    #[must_use]
    pub fn active_emote(&self) -> Option<WalkEmoteKind> {
        self.active_emote.map(|(kind, _)| kind)
    }

    /// Vertical deck rank for ship interior compartments (`0 = Lower`, `1 = Main`, `2 = Upper`).
    #[must_use]
    pub fn ship_compartment_deck_rank(comp: &str) -> i64 {
        match comp.trim().to_ascii_lowercase().as_str() {
            "bridge" => 2,
            "hold" | "engineering" | "bay" => 0,
            _ => 1,
        }
    }

    fn current_deck_rank(&self) -> Option<i64> {
        if self.aboard_ship {
            if self.active_location_key.is_empty() && self.server_location_key.is_empty() {
                return None;
            }
            let key = if self.active_location_key.is_empty() {
                self.server_location_key.as_str()
            } else {
                self.active_location_key.as_str()
            };
            Some(Self::ship_compartment_deck_rank(key))
        } else {
            let key = if self.active_location_key.is_empty() {
                self.server_location_key.as_str()
            } else {
                self.active_location_key.as_str()
            };
            self.rooms
                .iter()
                .find(|r| r.entry_id == key)
                .map(|r| r.floor)
        }
    }

    /// Wave 202: Crisp deck/floor footing badge for the walk HUD top line.
    #[must_use]
    pub fn deck_footing_badge(&self) -> Option<&'static str> {
        if self.aboard_ship {
            let key = if self.active_location_key.is_empty() {
                self.server_location_key.as_str()
            } else {
                self.active_location_key.as_str()
            };
            if key.is_empty() {
                return None;
            }
            return Some(match Self::ship_compartment_deck_rank(key) {
                2 => "Deck: Upper",
                0 => "Deck: Lower",
                _ => "Deck: Main",
            });
        }
        let multi_floor = self
            .rooms
            .first()
            .is_some_and(|first| self.rooms.iter().any(|r| r.floor != first.floor));
        if !multi_floor {
            return None;
        }
        match self.current_deck_rank()? {
            f if f >= 2 => Some("Floor 3"),
            1 => Some("Floor 2"),
            0 => Some("Floor 1"),
            _ => Some("Lower Deck"),
        }
    }

    /// Active brief stair/ladder vertical transition cue (`Climbing Stairs` / `Descending Stairs`).
    #[must_use]
    pub fn active_deck_transition_cue(&self) -> Option<&'static str> {
        self.deck_transition_cue.map(|(cue, _)| cue)
    }

    /// Wave 212: Formats a deterministic, shareable Onboard Ship Simulator run receipt
    /// mirroring Unity's `FormatShipSimRunReceipt` and Web's `formatShipSimRunReceipt`.
    #[must_use]
    pub fn format_last_sim_debrief_receipt(&self) -> Option<String> {
        let deb = self.simulator.as_ref()?.last_debrief.as_ref()?;
        let title = if deb.drill_title.trim().is_empty() {
            if deb.drill_id.trim().is_empty() {
                "Drill"
            } else {
                deb.drill_id.trim()
            }
        } else {
            deb.drill_title.trim()
        };
        let medal = deb
            .medal
            .as_deref()
            .map(str::trim)
            .filter(|m| !m.is_empty() && !m.eq_ignore_ascii_case("none"))
            .map_or_else(String::new, |m| format!(" ({m})"));
        let total_s = deb.elapsed_ms / 1000;
        let acc = if deb.shots > 0 {
            ((deb.hits as f64 * 100.0) / deb.shots as f64)
                .round()
                .clamp(0.0, 100.0) as u64
        } else {
            0
        };
        let rank_part = deb
            .rank
            .filter(|&r| r > 0)
            .map_or_else(String::new, |r| format!(" · #{r}"));
        let digest_part = if deb.digest.trim().is_empty() {
            String::new()
        } else {
            format!(" · digest:{}", deb.digest.trim())
        };
        let lag_part = if deb.relay_delay_s > 0 {
            format!(" (+{}s lag)", deb.relay_delay_s)
        } else {
            " (port LAN)".to_string()
        };
        Some(format!(
            "[SIM] {title} · {} pts{medal} · {:02}:{:02} · {}K · {acc}% acc · {}% hull{rank_part}{digest_part}{lag_part}",
            deb.score,
            total_s / 60,
            total_s % 60,
            deb.kills,
            deb.integrity_pct,
        ))
    }

    /// Wave 211: Returns the freshest currently speaking occupant `(display_name, speech_snippet)`
    /// in the active room/compartment whose speech bubble has not expired.
    #[must_use]
    pub fn active_room_speaker(&self, now: Instant) -> Option<(&str, &str)> {
        let mut best: Option<(&str, &str, Instant)> = None;
        for a in &self.actors {
            let entry = self
                .speech_bubbles
                .get(&a.id)
                .or_else(|| self.speech_bubbles.get(&a.name.to_ascii_lowercase()));
            if let Some((snippet, exp)) = entry
                && *exp > now
                && best.is_none_or(|(_, _, prev_exp)| *exp > prev_exp)
            {
                best = Some((a.name.as_str(), snippet.as_str(), *exp));
            }
        }
        best.map(|(name, snippet, _)| (name, snippet))
    }

    /// Wave 214: Returns the first active room NPC currently marked as `npc.thinking`.
    #[must_use]
    pub fn active_thinking_npc(&self) -> Option<&str> {
        self.actors
            .iter()
            .find(|a| a.npc && self.is_npc_thinking(&a.name))
            .map(|a| a.name.as_str())
    }

    /// Wave 214: Detects when `speech_text` by `speaker_name` opens with another present room NPC's
    /// full or given name followed by `,` or `:` (a colleague referral handoff), returning that
    /// colleague's unambiguous short address name.
    #[must_use]
    pub fn detect_handoff_colleague(
        &self,
        speaker_name: &str,
        speech_text: &str,
    ) -> Option<String> {
        let mut trimmed = speech_text.trim_start();
        for opener in ["hey ", "hi "] {
            if let Some((start, rest)) = trimmed.split_at_checked(opener.len())
                && !rest.is_empty()
                && start.eq_ignore_ascii_case(opener)
            {
                trimmed = rest.trim_start();
                break;
            }
        }
        let sep = trimmed.find([',', ':'])?;
        if sep == 0 || sep > 48 {
            return None;
        }
        let lead = trimmed[..sep].trim().trim_start_matches('@').to_lowercase();
        if lead.chars().count() < 2 {
            return None;
        }
        let speaker_low = primary_actor_name(speaker_name).to_lowercase();
        let all_names: Vec<String> = self.actors.iter().map(|a| a.name.clone()).collect();
        for a in &self.actors {
            if !a.npc {
                continue;
            }
            let full = primary_actor_name(&a.name);
            let full_low = full.to_lowercase();
            if full_low == speaker_low {
                continue;
            }
            let first_matches = full
                .split_whitespace()
                .next()
                .map(|w| {
                    w.trim_matches(|c: char| !c.is_alphanumeric() && c != '-')
                        .to_lowercase()
                })
                .is_some_and(|w| w.chars().count() >= 2 && w == lead);
            if full_low == lead || first_matches {
                return Some(resolve_unambiguous_npc_address_name(&full, &all_names));
            }
        }
        None
    }

    /// Wave 206 + 211 + 214: Cross-client living avatar posture & attention badge mirroring Unity/Web
    /// rigging states (`Seated: Helm`, `Climbing Stairs`/`Descending Stairs`, active emote,
    /// `Walking`, `Listening: <speaker>` / `Listening: <speaker> -> <colleague>`, `Awaiting: <npc>…`,
    /// `Attentive: <focused target>`, or `At Ease`).
    #[must_use]
    pub fn avatar_posture_badge(&self, now: Instant) -> String {
        if self.seated_at_helm {
            return "Seated: Helm".to_string();
        }
        if let Some((cue, _)) = self.deck_transition_cue {
            return cue.to_string();
        }
        if let Some((emote, _)) = self.active_emote {
            return emote.badge().to_string();
        }
        let recently_moved = self
            .last_step_at
            .is_some_and(|t| now.saturating_duration_since(t) < Duration::from_millis(650));
        if self.held_fwd != 0 || self.held_strafe != 0 || recently_moved {
            return "Walking".to_string();
        }
        if let Some((speaker, snippet)) = self.active_room_speaker(now)
            && !speaker.is_empty()
        {
            if let Some(colleague) = self.detect_handoff_colleague(speaker, snippet) {
                let all_names: Vec<String> = self.actors.iter().map(|a| a.name.clone()).collect();
                let short_speaker = resolve_unambiguous_npc_address_name(speaker, &all_names);
                return format!(
                    "Listening: {} -> {}",
                    truncate_str(&short_speaker, 14),
                    truncate_str(&colleague, 14)
                );
            }
            return format!("Listening: {}", truncate_str(speaker, 24));
        }
        if let Some(thinking_npc) = self.active_thinking_npc()
            && !thinking_npc.is_empty()
        {
            let all_names: Vec<String> = self.actors.iter().map(|a| a.name.clone()).collect();
            let short = resolve_unambiguous_npc_address_name(thinking_npc, &all_names);
            return format!(
                "Awaiting: {}…",
                truncate_str(&short, 20).trim_end_matches('…')
            );
        }
        if let Some(target) = self.interactables.get(self.focus_idx)
            && !target.label.is_empty()
        {
            return format!("Attentive: {}", truncate_str(&target.label, 24));
        }
        "At Ease".to_string()
    }

    /// Advance 20 Hz continuous avatar walking, turning, doorway collision, and BFS room sync.
    pub fn tick(&mut self, dt: Duration, now: Instant) -> Vec<String> {
        let mut cmds = Vec::new();
        let before_bubbles = self.speech_bubbles.len();
        self.speech_bubbles.retain(|_, (_, exp)| *exp > now);
        if self.speech_bubbles.len() != before_bubbles {
            self.bump_scene();
        }
        if let Some((_, exp)) = self.active_emote
            && now >= exp
        {
            self.active_emote = None;
            self.bump_scene();
        }
        if let Some((_, exp)) = self.deck_transition_cue
            && now >= exp
        {
            self.deck_transition_cue = None;
            self.bump_scene();
        }

        // Throttle bridge holotank pulse animation to ~2 Hz and ONLY when on a ship bridge
        // in 2.5D cutaway mode so idle SSH sessions produce zero PNG re-encodes (`SSH-H-01`).
        if self.aboard_ship
            && self.camera == WalkCamera::Cutaway25D
            && self.active_location_key == "bridge"
        {
            match self.last_pulse_at {
                None => {
                    self.last_pulse_at = Some(now);
                }
                Some(t) if now.saturating_duration_since(t) >= HOLOTANK_PULSE_INTERVAL => {
                    self.last_pulse_at = Some(now);
                    self.pulse_phase = (self.pulse_phase + 1) % 3;
                    self.bump_scene();
                }
                Some(_) => {}
            }
        }

        if let Some((_, sent_at)) = &self.pending_move_target
            && now.saturating_duration_since(*sent_at) > PENDING_MOVE_TIMEOUT
        {
            self.pending_move_target = None;
            self.pending_interaction = None;
        }
        if let Some(pi) = &self.pending_interaction
            && now.saturating_duration_since(pi.created_at) > PENDING_MOVE_TIMEOUT * 2
        {
            self.pending_interaction = None;
        }

        if self.drawer.is_some() {
            return cmds;
        }

        let secs = dt.as_secs_f64().clamp(0.0, 0.25);
        if self.held_turn != 0 {
            let delta =
                ((TURN_MDEG_PER_S as f64) * secs * f64::from(self.held_turn)).round() as i64;
            if delta != 0 {
                self.you_heading_mdeg = (self.you_heading_mdeg + delta).rem_euclid(360_000);
                self.bump_scene();
            }
        }

        if self.held_fwd != 0 || self.held_strafe != 0 {
            self.step_avatar(
                f64::from(self.held_fwd) * WALK_SPEED_MPS * secs,
                f64::from(self.held_strafe) * WALK_SPEED_MPS * secs,
                now,
                &mut cmds,
            );
        }

        cmds
    }

    /// Handle a key while either a Port Drawer OR `PictureKind::StationWalk` is active.
    ///
    /// `arrows_held` is true when Kitty keyboard protocol is pushed (arrow press/release supported);
    /// `letters_held` is true when Kitty flag 8 is active (letter press/release supported, `SSH-M-01`).
    pub fn handle_key(
        &mut self,
        key: Key,
        arrows_held: bool,
        letters_held: bool,
        manifest_panels: &[String],
        now: Instant,
    ) -> WalkKeyOutcome {
        if self.drawer.is_some() {
            return self.handle_drawer_key(key, manifest_panels, now);
        }

        let mut out = WalkKeyOutcome {
            consumed: true,
            redraw: true,
            ..WalkKeyOutcome::default()
        };

        // Pass global screen digits, chat triggers, palette, F7-F12 (Workshop/Quests), and Ctrl/Alt chords to `TuiApp`!
        if matches!(
            key,
            Key::Char('0'..='9' | '"' | ':' | ';' | '\\' | '/' | '?')
                | Key::Enter
                | Key::F(7..=12)
                | Key::Ctrl(_)
                | Key::Alt(_)
        ) {
            out.consumed = false;
            out.redraw = false;
            return out;
        }

        match key {
            Key::Esc => {
                self.stop_motion();
                self.pending_interaction = None;
                out.close_pixel_view = true;
            }
            Key::Char('v' | 'V') => {
                self.camera = self.camera.next();
                self.bump_scene();
            }
            Key::Tab => {
                if !self.interactables.is_empty() {
                    self.focus_idx = (self.focus_idx + 1) % self.interactables.len();
                    self.bump_scene();
                }
            }
            Key::Char('e' | 'E') => {
                self.trigger_focused_interactable(manifest_panels, now, &mut out);
            }
            Key::Char('m' | 'M') => {
                self.open_drawer(PortDrawerKind::Trade, manifest_panels, &mut out.queries);
            }
            Key::Char('j' | 'J') => {
                self.open_drawer(PortDrawerKind::Jobs, manifest_panels, &mut out.queries);
            }
            Key::Char('i' | 'I') => {
                self.open_drawer(PortDrawerKind::Industry, manifest_panels, &mut out.queries);
            }
            Key::Char('k' | 'K') => {
                self.open_drawer(PortDrawerKind::Sailing, manifest_panels, &mut out.queries);
            }
            Key::Char('o' | 'O') => {
                self.open_drawer(PortDrawerKind::Coop, manifest_panels, &mut out.queries);
            }
            Key::Char('f' | 'F') => {
                self.trigger_walk_quest_quick_action(manifest_panels, now, &mut out);
            }
            // Held releases under Kitty keyboard protocol (`CSI > 15 u`)
            Key::Release(Arrow::Up) | Key::CharRelease('w' | 'W') => {
                if self.held_fwd > 0 {
                    self.held_fwd = 0;
                }
                out.redraw = false;
            }
            Key::Release(Arrow::Down) | Key::CharRelease('s' | 'S') => {
                if self.held_fwd < 0 {
                    self.held_fwd = 0;
                }
                out.redraw = false;
            }
            Key::Release(Arrow::Left) | Key::CharRelease('a' | 'A') => {
                if self.held_turn < 0 {
                    self.held_turn = 0;
                }
                out.redraw = false;
            }
            Key::Release(Arrow::Right) | Key::CharRelease('d' | 'D') => {
                if self.held_turn > 0 {
                    self.held_turn = 0;
                }
                out.redraw = false;
            }
            Key::CharRelease('q' | 'Q') => {
                if self.held_strafe < 0 {
                    self.held_strafe = 0;
                }
                out.redraw = false;
            }
            Key::CharRelease('x' | 'X') => {
                if self.held_strafe > 0 {
                    self.held_strafe = 0;
                }
                out.redraw = false;
            }
            // Suppress OS key-repeats when Kitty hold-release is active (`SSH-M-01`)
            Key::Repeat(Arrow::Up | Arrow::Down | Arrow::Left | Arrow::Right) if arrows_held => {
                out.redraw = false;
            }
            Key::CharRepeat(
                'w' | 'W' | 's' | 'S' | 'a' | 'A' | 'd' | 'D' | 'q' | 'Q' | 'x' | 'X',
            ) if letters_held => {
                out.redraw = false;
            }
            Key::Up | Key::Repeat(Arrow::Up) => {
                if arrows_held {
                    self.held_fwd = 1;
                    out.redraw = false;
                } else {
                    self.step_avatar(1.35, 0.0, now, &mut out.commands);
                }
            }
            Key::Down | Key::Repeat(Arrow::Down) => {
                if arrows_held {
                    self.held_fwd = -1;
                    out.redraw = false;
                } else {
                    self.step_avatar(-1.15, 0.0, now, &mut out.commands);
                }
            }
            Key::Char('w' | 'W') | Key::CharRepeat('w' | 'W') => {
                if letters_held {
                    self.held_fwd = 1;
                    out.redraw = false;
                } else {
                    self.step_avatar(1.35, 0.0, now, &mut out.commands);
                }
            }
            Key::Char('s' | 'S') | Key::CharRepeat('s' | 'S') => {
                if letters_held {
                    self.held_fwd = -1;
                    out.redraw = false;
                } else {
                    self.step_avatar(-1.15, 0.0, now, &mut out.commands);
                }
            }
            Key::Left | Key::Repeat(Arrow::Left) => {
                if arrows_held {
                    self.held_turn = -1;
                    out.redraw = false;
                } else {
                    self.you_heading_mdeg = (self.you_heading_mdeg - 22_500).rem_euclid(360_000);
                    self.bump_scene();
                }
            }
            Key::Right | Key::Repeat(Arrow::Right) => {
                if arrows_held {
                    self.held_turn = 1;
                    out.redraw = false;
                } else {
                    self.you_heading_mdeg = (self.you_heading_mdeg + 22_500).rem_euclid(360_000);
                    self.bump_scene();
                }
            }
            Key::Char('a' | 'A') | Key::CharRepeat('a' | 'A') => {
                if letters_held {
                    self.held_turn = -1;
                    out.redraw = false;
                } else {
                    self.you_heading_mdeg = (self.you_heading_mdeg - 22_500).rem_euclid(360_000);
                    self.bump_scene();
                }
            }
            Key::Char('d' | 'D') | Key::CharRepeat('d' | 'D') => {
                if letters_held {
                    self.held_turn = 1;
                    out.redraw = false;
                } else {
                    self.you_heading_mdeg = (self.you_heading_mdeg + 22_500).rem_euclid(360_000);
                    self.bump_scene();
                }
            }
            Key::Char('q' | 'Q') | Key::CharRepeat('q' | 'Q') => {
                if letters_held {
                    self.held_strafe = -1;
                    out.redraw = false;
                } else {
                    self.step_avatar(0.0, -1.2, now, &mut out.commands);
                }
            }
            Key::Char('x' | 'X') | Key::CharRepeat('x' | 'X') => {
                if letters_held {
                    self.held_strafe = 1;
                    out.redraw = false;
                } else {
                    self.step_avatar(0.0, 1.2, now, &mut out.commands);
                }
            }
            _ => {
                out.consumed = false;
                out.redraw = false;
            }
        }

        out
    }

    fn resolved_feed_quest_target(&self) -> Option<String> {
        if self.aboard_ship {
            let docked_at_station = self.docked_port_slug().is_some();
            let docked_at_objective_port = self
                .docked_port_slug()
                .zip(
                    self.quest_room_entry
                        .as_deref()
                        .and_then(infer_station_port_from_room_entry),
                )
                .is_some_and(|(docked, want)| docked.eq_ignore_ascii_case(want));
            let mining_blocking = self
                .quest_mining_status
                .as_ref()
                .is_some_and(|m| !m.mine_done);
            let raw_target = if let Some(step) = self.pad_step() {
                if step.home { "bridge" } else { "bay" }
            } else if mining_blocking {
                if docked_at_station && !self.settled_pad {
                    if self.origin_port_restock_desk().is_some() {
                        "airlock"
                    } else {
                        "bridge"
                    }
                } else {
                    "bay"
                }
            } else if self.quest_ship_target.as_deref() == Some("airlock")
                || docked_at_objective_port
                || (docked_at_station && self.origin_port_restock_desk().is_some())
            {
                "airlock"
            } else if self.quest_ship_target.as_deref() == Some("bay") {
                "bay"
            } else if self.quest_mining_status.is_some() {
                "bridge"
            } else {
                self.quest_ship_target
                    .as_deref()
                    .or_else(|| self.quest_dest_port.as_ref().map(|_| "bridge"))?
            };
            if self.seated_at_helm && raw_target != "airlock" {
                None
            } else if self.ship_rooms.iter().any(|r| r.entry_id == raw_target) {
                Some(raw_target.to_string())
            } else if raw_target == "bay" && self.ship_rooms.iter().any(|r| r.entry_id == "hold") {
                Some("hold".to_string())
            } else {
                None
            }
        } else {
            self.resolved_station_quest_target().map(|(id, _)| id)
        }
    }

    fn parse_station_room_prefix_role(entry: &str) -> Option<(&str, &str)> {
        let rest = entry.strip_prefix("room.")?;
        let prefix_char = rest.chars().next()?;
        if !matches!(
            prefix_char.to_ascii_lowercase(),
            'c' | 'p' | 'l' | 'd' | 't'
        ) {
            return None;
        }
        let after_prefix = &rest[prefix_char.len_utf8()..];
        let digits_len = after_prefix.bytes().take_while(u8::is_ascii_digit).count();
        if digits_len == 0 {
            return None;
        }
        let role = after_prefix[digits_len..].strip_prefix('_')?;
        if role.is_empty() {
            return None;
        }
        let prefix_end = "room.".len() + prefix_char.len_utf8();
        Some((&entry[..prefix_end], role))
    }

    /// Match a canonical corridor station room entry (e.g. `room.c08_chandlery`) onto a loaded
    /// room sharing the exact same station prefix and role suffix (e.g. `room.c06_chandlery`)
    /// without ever crossing stations.
    fn find_same_station_role_room(&self, raw_target: &str) -> Option<&RoomGeom> {
        let (prefix, role) = Self::parse_station_room_prefix_role(raw_target)?;
        self.rooms.iter().find(|r| {
            Self::parse_station_room_prefix_role(&r.entry_id).is_some_and(|(p, r_role)| {
                p.eq_ignore_ascii_case(prefix) && r_role.eq_ignore_ascii_case(role)
            })
        })
    }

    /// Resolve the active quest's target room onto the currently loaded station map
    /// (returns `None` while aboard ship), returning `(local_room_entry, is_boarding_target)`
    /// for 2.5D station markers and room-arrival callouts.
    #[must_use]
    pub fn resolved_station_quest_target(&self) -> Option<(String, bool)> {
        if self.aboard_ship {
            return None;
        }
        if self.needs_surface_expedition_boarding() {
            return self
                .rooms
                .iter()
                .find(|r| r.entry_id.to_ascii_lowercase().contains("berth_gallery"))
                .map(|r| (r.entry_id.clone(), true));
        }
        if self.is_pre_mine_surface_expedition()
            && let Some((_, restock_entry, _)) = self.origin_port_restock_desk()
            && let Some(desk_room) = self
                .rooms
                .iter()
                .find(|r| r.entry_id == restock_entry)
                .or_else(|| self.find_same_station_role_room(restock_entry))
        {
            return Some((desk_room.entry_id.clone(), false));
        }
        let raw_target = self.quest_room_entry.as_deref()?;
        if self.rooms.iter().any(|r| r.entry_id == raw_target) {
            return Some((raw_target.to_string(), false));
        }
        if let Some(role_room) = self.find_same_station_role_room(raw_target) {
            return Some((role_room.entry_id.clone(), false));
        }
        if infer_station_port_from_room_entry(raw_target).is_some() {
            if self.needs_origin_port_procurement()
                && let Some(exchange) = self
                    .rooms
                    .iter()
                    .find(|r| r.entry_id.to_ascii_lowercase().contains("exchange"))
                    .or_else(|| {
                        self.rooms.iter().find(|r| {
                            let low = r.entry_id.to_ascii_lowercase();
                            low.contains("chandlery") || low.contains("service")
                        })
                    })
            {
                return Some((exchange.entry_id.clone(), false));
            }
            if let Some((_, restock_entry, _)) = self.origin_port_restock_desk()
                && let Some(desk_room) = self
                    .rooms
                    .iter()
                    .find(|r| r.entry_id == restock_entry)
                    .or_else(|| self.find_same_station_role_room(restock_entry))
            {
                return Some((desk_room.entry_id.clone(), false));
            }
            return self
                .rooms
                .iter()
                .find(|r| r.entry_id.to_ascii_lowercase().contains("berth_gallery"))
                .map(|r| (r.entry_id.clone(), true));
        }
        None
    }

    /// Synthesize the [`mush_pixel::station_walk::STATION_WALK_FEED`] JSON keyframe.
    #[must_use]
    pub fn to_feed_value(&self) -> Value {
        let active_rooms = if self.aboard_ship {
            &self.ship_rooms
        } else {
            &self.rooms
        };
        let active_portals = if self.aboard_ship {
            &self.ship_portals
        } else {
            &self.portals
        };

        let feed_quest_target = self.resolved_feed_quest_target();
        let rooms_json: Vec<Value> = active_rooms
            .iter()
            .map(|r| {
                let is_quest_target = feed_quest_target
                    .as_deref()
                    .is_some_and(|e| e == r.entry_id);
                json!({
                    "id": r.entry_id,
                    "name": r.name,
                    "floor": r.floor,
                    "min_x": r.min_x,
                    "min_y": r.min_y,
                    "max_x": r.max_x,
                    "max_y": r.max_y,
                    "active": r.entry_id == self.active_location_key,
                    "kind": r.kind,
                    "quest_target": is_quest_target,
                    "quest_turn_in": is_quest_target && !self.aboard_ship && self.quest_room_turn_in,
                })
            })
            .collect();

        let doors_json: Vec<Value> = active_portals
            .iter()
            .map(|p| {
                json!({
                    "x_m": p.x_m,
                    "y_m": p.y_m,
                    "floor": p.floor,
                    "width_m": p.width_m,
                    "stairs_to": p.stairs_to,
                })
            })
            .collect();

        let props_json: Vec<Value> = self
            .interactables
            .iter()
            .filter_map(|it| {
                let kind = match &it.action {
                    InteractAction::OpenDrawer(PortDrawerKind::Sim) => "pod",
                    InteractAction::OpenDrawer(_) | InteractAction::OpenShop(_) => "desk",
                    InteractAction::TakeBridgeHelm => "helm",
                    InteractAction::Command(c) if c.starts_with("+ship/") => "airlock",
                    InteractAction::GoTo(_) => "airlock",
                    InteractAction::Command(_)
                    | InteractAction::PlanSite
                    | InteractAction::PadStep => "plaque",
                    InteractAction::OpenNpc { .. } => return None,
                };
                Some(json!({
                    "x_m": it.x_m,
                    "y_m": it.y_m,
                    "floor": it.floor,
                    "kind": kind,
                    "label": it.label,
                }))
            })
            .collect();

        let mut props_all = props_json;
        if self.aboard_ship
            && let Some(br) = self.ship_rooms.iter().find(|r| r.entry_id == "bridge")
        {
            let (bx, by) = br.center();
            props_all.push(json!({
                "x_m": bx,
                "y_m": by - 0.8,
                "floor": br.floor,
                "kind": "holotank",
                "label": "Holo-Tank",
            }));
        }

        // Render REAL moored ships from `port.trade.berth.docked_hulls` outside the active
        // berth gallery's exterior glass side (never fabricated ships, `SSH-H-02`).
        let mut moored_json = Vec::new();
        if !self.aboard_ship
            && let Some(berth_room) = self.rooms.iter().find(|r| r.kind == "berth")
        {
            let south_glass = self.room_glass_is_south(berth_room);
            let moored_y = if south_glass {
                berth_room.min_y - 10.0
            } else {
                berth_room.max_y + 10.0
            };
            let span_x = (berth_room.max_x - berth_room.min_x).max(12.0);
            if !self.berth_docked_hulls.is_empty() {
                let count = self.berth_docked_hulls.len().min(8);
                for (idx, hull) in self.berth_docked_hulls.iter().take(count).enumerate() {
                    let frac = ((idx as f64) + 1.0) / ((count as f64) + 1.0);
                    let hx = berth_room.min_x + span_x * frac;
                    let u_low = hull.unit.to_ascii_lowercase();
                    let style = if u_low.contains("corvette")
                        || u_low.contains("cutter")
                        || u_low.contains("raider")
                    {
                        "corvette"
                    } else {
                        "freighter"
                    };
                    let is_own = self
                        .own_hull_id
                        .as_deref()
                        .is_some_and(|oid| !oid.is_empty() && oid == hull.id)
                        || (!self.own_hull_name.is_empty() && hull.name == self.own_hull_name);
                    moored_json.push(json!({
                        "x_m": hx,
                        "y_m": moored_y,
                        "name": hull.name,
                        "style": style,
                        "own": is_own,
                    }));
                }
            } else if self.own_hull_docked_here && !self.own_hull_name.is_empty() {
                let (cx, _) = berth_room.center();
                moored_json.push(json!({
                    "x_m": cx,
                    "y_m": moored_y,
                    "name": self.own_hull_name,
                    "style": "freighter",
                    "own": true,
                }));
            }
        }

        let actors_json: Vec<Value> = self
            .actors
            .iter()
            .map(|a| {
                let speech = self
                    .speech_bubbles
                    .get(&a.id)
                    .or_else(|| self.speech_bubbles.get(&a.name.to_ascii_lowercase()))
                    .map_or("", |(s, _)| s.as_str());
                let qm = if a.npc {
                    self.find_quest_marker(&a.id, &a.name)
                } else {
                    None
                };
                let (quest_marker, quest_gold) = match qm {
                    Some(m) => (
                        Value::String(m.symbol.clone()),
                        Value::Bool(matches!(m.marker.as_str(), "turn_in" | "available")),
                    ),
                    None => (Value::Null, Value::Bool(false)),
                };
                let tint = self.room_avatar_tints.get(&a.id);
                json!({
                    "x_m": a.x_m,
                    "y_m": a.y_m,
                    "floor": a.floor,
                    "name": a.name,
                    "npc": a.npc,
                    "speech": speech,
                    "quest_marker": quest_marker,
                    "quest_gold": quest_gold,
                    "primary_hex": tint.map(|(p, _)| p.as_str()),
                    "accent_hex": tint.map(|(_, x)| x.as_str()),
                })
            })
            .collect();

        let focus_json = self.interactables.get(self.focus_idx).map(|f| {
            json!({
                "x_m": f.x_m,
                "y_m": f.y_m,
                "floor": f.floor,
                "label": f.label,
            })
        });

        let cargo_permille = if self.stowage.max_cargo_kg > 0 {
            (self.stowage.cargo_kg.saturating_mul(1000) / self.stowage.max_cargo_kg).clamp(0, 1000)
        } else {
            0
        };

        let subtitle = if self.aboard_ship {
            format!(
                "{}  |  {}",
                self.hull_name,
                self.place.words(Instant::now()).0
            )
        } else if !self.own_hull_name.is_empty() {
            format!("Deck {:+}  |  Hull: {}", self.you_floor, self.own_hull_name)
        } else {
            format!("Deck {:+}  |  No Active Charter", self.you_floor)
        };

        json!({
            "camera": self.camera.as_str(),
            "mode": if self.aboard_ship { "interior" } else { "station" },
            "title": self.room_title,
            "subtitle": subtitle,
            "you": {
                "x_m": self.you_x,
                "y_m": self.you_y,
                "floor": self.you_floor,
                "heading_mdeg": self.you_heading_mdeg,
                "stride": self.you_stride,
                "primary_hex": self.self_avatar_tint.as_ref().map(|(p, _)| p.as_str()),
                "accent_hex": self.self_avatar_tint.as_ref().map(|(_, x)| x.as_str()),
            },
            "cargo_fill_permille": cargo_permille,
            "pulse_phase": self.pulse_phase,
            "focus": focus_json,
            "rooms": rooms_json,
            "doors": doors_json,
            "props": props_all,
            "moored": moored_json,
            "actors": actors_json,
        })
    }

    fn room_glass_is_south(&self, room: &RoomGeom) -> bool {
        let mut has_north_door = false;
        let mut has_south_door = false;
        for p in &self.portals {
            if p.floor != room.floor && p.stairs_to != Some(room.floor) {
                continue;
            }
            if p.x_m >= room.min_x - 1.0 && p.x_m <= room.max_x + 1.0 {
                if (p.y_m - room.max_y).abs() <= 1.6 {
                    has_north_door = true;
                }
                if (p.y_m - room.min_y).abs() <= 1.6 {
                    has_south_door = true;
                }
            }
        }
        has_north_door && !has_south_door
    }

    /// Whether the quest goes on ashore at the station where she lies.
    #[must_use]
    pub fn goes_ashore(&self) -> bool {
        self.docked_step_ashore_reason().is_some()
    }

    fn docked_step_ashore_reason(&self) -> Option<&'static str> {
        if !self.is_docked_at_station_port()
            || self.quest_mining_ore_stowed() == Some(false)
            || self.origin_port_restock_desk().is_some()
        {
            return None;
        }
        if let Some(ref act) = self.quest_coop_action
            && act.command.starts_with("+coop/refit")
        {
            if self.quest_refit_hold_readiness().is_some_and(|r| !r.ready) {
                return Some("clear_hold");
            }
            return Some("refit");
        }
        if self.needs_origin_port_procurement()
            && self.quest_ship_target.as_deref() == Some("airlock")
        {
            return Some("buy_cargo");
        }
        if self.quest_arrived_at_destination()
            || self.quest_ship_target.as_deref() == Some("airlock")
        {
            return Some("arrived");
        }
        None
    }

    fn airlock_step_ashore_interactable_label(&self) -> &'static str {
        match self.docked_step_ashore_reason() {
            Some("clear_hold") => "[!] Step Ashore to Clear Hold (+ship/leave)",
            Some("buy_cargo") => "[!] Step Ashore to Buy Cargo (+ship/leave)",
            Some("refit") => "[Q] Step Ashore to Refit (+ship/leave)",
            Some("arrived") => "[Q] Step Ashore (+ship/leave)",
            _ => "Disembark to Berth (+ship/leave)",
        }
    }

    /// Contextual one-key (`f`) quest quick-action hint surfaced in the
    /// `StationWalk` bottom legend while walking (matching Web & Unity
    fn is_step7_missing_mined_ore(&self) -> bool {
        let arrived_dest = self.is_docked_at_station_port()
            && self.quest_dest_port.as_ref().is_some_and(|d| {
                self.current_port_slug()
                    .is_some_and(|p| p.eq_ignore_ascii_case(&d.port_id))
            });
        !arrived_dest
            && self
                .quest_departure()
                .is_some_and(|pf| !pf.cargo_ok && !pf.cargo_needs_buy)
    }

    /// contextual quick-action buttons for Step 2 refit & Step 4 rig recovery).
    #[must_use]
    pub fn walk_quest_quick_action_label(&self) -> Option<Cow<'static, str>> {
        if let Some(step) = self.pad_step() {
            let key = if step.command.is_some() { "f:" } else { "" };
            return Some(format!("[Q] {key}{}", step.words()).into());
        }
        if let Some(act) = &self.quest_fit_out {
            return Some(format!("[Q] f:{} ({})", act.label, act.command).into());
        }
        if self.can_plan_site() {
            return Some(format!("[Q] f:{}", self.plan_site_label()).into());
        }
        if self.quest_mining_ore_stowed() == Some(false)
            || (self.aboard_ship && self.is_step7_missing_mined_ore())
        {
            let recover = recover_rig_command(self.rig_out);
            return Some(format!("[!] f:Recover Rig ({recover})").into());
        }
        self.walk_quest_other_action_label().map(Cow::Borrowed)
    }

    /// In the bay, with the ship at a station and ready for the hop to the landing site.
    fn can_plan_site(&self) -> bool {
        self.is_docked_at_station_port()
            && self.active_location_key == "bay"
            && self.is_pre_mine_surface_expedition()
            && self.stowage_loaded
            && self.origin_port_restock_desk().is_none()
            && self.docked_step_ashore_reason().is_none()
    }

    /// The quick action of a quest that waits for no rig.
    fn walk_quest_other_action_label(&self) -> Option<&'static str> {
        if self.is_docked_at_station_port() && self.origin_port_restock_desk().is_some() {
            return Some("[!] f:Step Ashore to Restock (+ship/leave)");
        }
        if let Some(reason) = self.docked_step_ashore_reason() {
            return Some(match reason {
                "clear_hold" => "[!] f:Step Ashore to Clear Hold (+ship/leave)",
                "buy_cargo" => "[!] f:Step Ashore to Buy Cargo (+ship/leave)",
                "refit" => "[Q] f:Step Ashore to Refit (+ship/leave)",
                _ => "[Q] f:Step Ashore (+ship/leave)",
            });
        }
        if self.aboard_ship
            && self.active_location_key == "bay"
            && self.quest_mining_ore_stowed() == Some(true)
        {
            return Some("[Q] f:Back to Hold (+tv/bay out)");
        }
        if let Some(ref act) = self.quest_coop_action
            && act.command.starts_with("+coop/refit")
            && let Some(refit) = self.quest_refit_hold_readiness()
        {
            if refit.ready {
                return Some("[Q] f:Refit Dray-P (+coop/refit prospector)");
            }
            return Some("[!] f:Clear Hold (Exchange)");
        }
        if self
            .effective_ready_turn_in()
            .is_some_and(|(r, _)| r.can_finish_now && !r.finish_cmd.is_empty())
        {
            return Some("[?] f:Turn In Quest");
        }
        None
    }

    fn trigger_walk_quest_quick_action(
        &mut self,
        manifest_panels: &[String],
        now: Instant,
        out: &mut WalkKeyOutcome,
    ) {
        if let Some(step) = self.pad_step() {
            out.commands.extend(step.command.clone());
            return;
        }
        if let Some(act) = &self.quest_fit_out {
            if act.command == LICENSE_COMMAND {
                // The desk of the Co-op has the terms, and sells the license with two presses.
                out.open_treasury = true;
            } else if act.command == WORKS_COMMAND {
                out.open_list = Some((ExchangeTab::Works, None));
            } else {
                // The server says the terms, and the line waits for the player's Enter.
                out.commands.push(act.command.clone());
                out.prefill_input = Some(format!("{} go", act.command));
            }
            return;
        }
        if self.can_plan_site() {
            out.commands.extend(self.plan_site_command());
            return;
        }
        if self.quest_mining_ore_stowed() == Some(false)
            || (self.aboard_ship && self.is_step7_missing_mined_ore())
        {
            out.commands
                .push(recover_rig_command(self.rig_out).to_string());
            return;
        }
        if self.is_docked_at_station_port()
            && (self.origin_port_restock_desk().is_some()
                || self.docked_step_ashore_reason().is_some())
        {
            self.step_ashore(now, out);
            return;
        }
        if self.aboard_ship
            && self.active_location_key == "bay"
            && self.quest_mining_ore_stowed() == Some(true)
        {
            out.commands.push("+tv/bay out".to_string());
            return;
        }
        if let Some(act) = self.quest_coop_action.clone()
            && act.command.starts_with("+coop/refit")
            && let Some(refit) = self.quest_refit_hold_readiness()
        {
            if refit.ready {
                out.commands.push(act.command);
            } else {
                self.open_drawer(PortDrawerKind::Trade, manifest_panels, &mut out.queries);
            }
            return;
        }
        if let Some((ready, _)) = self.effective_ready_turn_in()
            && ready.can_finish_now
            && !ready.finish_cmd.is_empty()
        {
            out.commands.push(ready.finish_cmd.clone());
        }
    }

    /// HUD top status line and bottom legend when `PictureKind::StationWalk` is active.
    #[must_use]
    pub fn hud_lines(&self, encoder_name: &str) -> (String, String) {
        let cam_name = match self.camera {
            WalkCamera::Cutaway25D => "2.5D Cutaway",
            WalkCamera::FirstPersonRaycast => "1P Corridor",
        };
        let mode_word = if self.aboard_ship {
            "Ship Interior"
        } else {
            "Spaceport"
        };
        let wallet = self.wallet_text();
        let mut top = format!(
            "{mode_word} ({cam_name})  |  {}  |  {wallet}  |  drawing {encoder_name}",
            self.room_title,
        );
        if let Some(deck) = self.deck_footing_badge() {
            top.push_str(&format!("  |  {deck}"));
        }
        if self.aboard_ship {
            let strip = self.living_bridge_transit_banner(Instant::now());
            top.push_str(&format!("  |  {strip}"));
        }
        if let Some((cue, _)) = self.deck_transition_cue {
            top.push_str(&format!("  |  {cue}"));
        } else if let Some((emote, _)) = self.active_emote {
            top.push_str(&format!("  |  {}", emote.badge()));
        } else if self.settled_pad() && self.active_location_key == "airlock" {
            let (title, line) = sealed_lock(&self.pad_name(), self.has_bay());
            top.push_str(&format!("  |  {title}. {line}"));
        } else if self.seated_at_helm {
            top.push_str("  |  Seated: Helm");
        } else if let Some(target) = self.interactables.get(self.focus_idx)
            && !target.label.is_empty()
        {
            top.push_str(&format!(
                "  |  Attentive: {}",
                truncate_str(&target.label, 24)
            ));
        }
        let step_suffix = self.quest_step_badge.as_str();
        let needs_rig_recovery = self.quest_mining_ore_stowed() == Some(false);
        let ore_hold_ready = self.quest_mining_ore_stowed() == Some(true);
        if let Some(hop) = self.next_quest_hop() {
            let hop_word = if hop.hops == 1 { "hop" } else { "hops" };
            top.push_str(&format!(
                "  |  [QUEST -> {} ({} {hop_word})]{step_suffix}",
                hop.next_room_name, hop.hops
            ));
        }
        if self.aboard_ship
            && let Some(ref target_comp) = self.quest_ship_target
            && !target_comp.eq_ignore_ascii_case(&self.active_location_key)
        {
            let lower = target_comp.to_ascii_lowercase();
            if lower == "bay" && needs_rig_recovery {
                top.push_str(&format!(
                    "  |  [RECOVER RIG FIRST -> Deck: Vehicle Bay ({})]{step_suffix}",
                    recover_rig_command(self.rig_out)
                ));
            } else {
                let deck_lbl = match lower.as_str() {
                    "bridge" => "Bridge",
                    "bay" => "Vehicle Bay (+tv/bay in)",
                    "airlock" => "Airlock (+ship/leave)",
                    other => other,
                };
                top.push_str(&format!("  |  [QUEST -> Deck: {deck_lbl}]{step_suffix}"));
            }
        }
        if self.aboard_ship
            && self.active_location_key == "bay"
            && let Some(qm) = &self.quest_mining_status
        {
            let chk = |done: bool| if done { "[x]" } else { "[ ]" };
            let ore_qty = if self.stowage_loaded {
                Some(self.hold_commodity_quantity(&qm.target_ore_slug))
            } else {
                None
            };
            let docked_pre_mine = !qm.mine_done && self.is_docked_at_station_port();
            let docked_restock = if docked_pre_mine {
                self.origin_port_restock_desk()
            } else {
                None
            };
            let hold_state_tag = if qm.mine_done {
                match self.quest_mining_ore_stowed() {
                    Some(true) => "[ORE HOLD READY]",
                    Some(false) => "[RECOVER RIG FIRST]",
                    None => "[QUEST]",
                }
            } else if docked_restock.is_some() {
                "[CHECK HOLD]"
            } else if docked_pre_mine && self.stowage_loaded {
                &self.passages().to(qm.site).tag
            } else {
                "[QUEST]"
            };
            let plan_site = format!("+ship/plan {}", qm.site);
            let pad_words = self.pad_step().map(PadStep::words);
            let rig_cmd = if let Some(words) = &pad_words {
                words.as_str()
            } else if qm.mine_done && (ore_hold_ready || !qm.recover_rig) {
                "+tv/bay out"
            } else if qm.mine_done {
                recover_rig_command(self.rig_out)
            } else if docked_restock.is_some() {
                "+ship/leave"
            } else if docked_pre_mine && self.stowage_loaded {
                plan_site.as_str()
            } else {
                LAUNCH
            };
            top.push_str(&format!(
                "  |  {hold_state_tag} Rig Bay: {} Scan {} Sound {} Mine {} ({rig_cmd}){step_suffix}",
                chk(qm.scan_done),
                chk(qm.sound_done),
                chk(qm.mine_done),
                qm.target_ore_slug
            ));
            if let Some((slug, _, desk_name)) = docked_restock {
                let fuel_t = self.stowage.reaction_kg.max(0) / 1000;
                let prov_d = self.stowage.stores_days.max(0);
                top.push_str(&format!(
                    "  |  Restock {slug} at {desk_name} (Fuel {fuel_t}t | Stores {prov_d}d)"
                ));
            } else if docked_pre_mine && self.stowage_loaded {
                let fuel_t = self.stowage.reaction_kg.max(0) / 1000;
                let prov_d = self.stowage.stores_days.max(0);
                top.push_str(&format!(
                    "  |  Sail to Ceres landing site (Fuel {fuel_t}t | Stores {prov_d}d)"
                ));
            }
            if let Some(qty) = ore_qty {
                top.push_str(&format!(
                    "  |  Hold: {qty}t {}",
                    qm.target_ore_slug.replace('_', " ")
                ));
            }
            if qm.mine_done && !needs_rig_recovery {
                if let Some(dest) = &self.quest_dest_port {
                    top.push_str(&format!(
                        "  |  Return: {} (+ship/plan {})",
                        dest.port_label, dest.port_id
                    ));
                } else {
                    let ret_slug = self
                        .quest_room_entry
                        .as_deref()
                        .and_then(infer_station_port_from_room_entry)
                        .unwrap_or("ceres");
                    let ret_label = port_label(ret_slug).unwrap_or("Ceres Freeport");
                    top.push_str(&format!("  |  Return: {ret_label} (+ship/plan {ret_slug})"));
                }
                if ore_qty.is_some_and(|q| q > 0)
                    && let Some(ref ready) = self.quest_ready_turn_in
                {
                    top.push_str(&format!(
                        "  |  [QUEST READY] {}Turn in to {}",
                        if self.settled_pad {
                            ""
                        } else {
                            "+ship/leave -> "
                        },
                        ready.turn_in_name
                    ));
                }
            }
        } else if self.aboard_ship
            && let Some(dest) = &self.quest_dest_port
        {
            let arrived_dest = self.is_docked_at_station_port()
                && self
                    .current_port_slug()
                    .is_some_and(|p| p.eq_ignore_ascii_case(&dest.port_id));
            if needs_rig_recovery {
                top.push_str(&format!(
                    "  |  [RECOVER RIG FIRST] Recover Rig ({}){step_suffix}",
                    recover_rig_command(self.rig_out)
                ));
            } else if arrived_dest {
                top.push_str(&format!(
                    "  |  [QUEST ARRIVED] At {} (+ship/leave){step_suffix}",
                    dest.port_label
                ));
            } else if ore_hold_ready {
                top.push_str(&format!(
                    "  |  [ORE HOLD READY] Dest: {}{step_suffix}",
                    dest.port_label
                ));
            } else if let Some(pf) = self.quest_departure() {
                if pf.stocked {
                    top.push_str(&format!(
                        "  |  [QUEST] Dest: {}{step_suffix} | {}",
                        dest.port_label, pf.passage.tag
                    ));
                } else if self.is_docked_at_station_port()
                    && let Some((slug, _, _)) = self.origin_port_restock_desk()
                {
                    top.push_str(&format!(
                        "  |  [QUEST] Dest: {}{step_suffix} | [CHECK HOLD] Restock {slug} (+ship/leave)",
                        dest.port_label
                    ));
                } else if self.is_docked_at_station_port() && !pf.cargo_ok && pf.cargo_needs_buy {
                    top.push_str(&format!(
                        "  |  [QUEST] Dest: {}{step_suffix} | [CHECK HOLD] Buy {} (+ship/leave)",
                        dest.port_label, pf.cargo_label
                    ));
                } else if !pf.cargo_ok && !pf.cargo_needs_buy {
                    top.push_str(&format!(
                        "  |  [QUEST] Dest: {}{step_suffix} | [CHECK HOLD] Recover Rig ({})",
                        dest.port_label,
                        recover_rig_command(self.rig_out)
                    ));
                } else {
                    top.push_str(&format!(
                        "  |  [QUEST] Dest: {}{step_suffix} | [CHECK HOLD]",
                        dest.port_label
                    ));
                }
            } else {
                top.push_str(&format!(
                    "  |  [QUEST] Dest: {}{step_suffix}",
                    dest.port_label
                ));
            }
        }
        let bottom = if self.drawer.is_some() {
            "Tab: tab  Up/Dn: row  [/]: qty  PgUp/PgDn: log  Enter: run  Esc: close".to_string()
        } else {
            let base = "WASD/Arr: walk  Tab/e: [E]  m:trade j:jobs i:works k:sail o:coop  v: 2.5D/1P  Enter:chat  Esc:close";
            if let Some(quick) = self.walk_quest_quick_action_label() {
                format!("{quick}  |  {base}")
            } else {
                base.to_string()
            }
        };
        (top, bottom)
    }

    /// Draw the bottom-third panel under `PictureKind::StationWalk`: either the
    /// active interactive Port Drawer, or Stowage Gauges + `[E]` Nearby + Comms.
    pub fn draw_bottom_panel(
        &self,
        frame: &mut Frame<'_>,
        area: Rect,
        utf8: bool,
        comms: &dyn Fn(Rect),
    ) {
        if area.height < 2 {
            return;
        }
        if self.drawer.is_some() {
            let [drawer_area, talk_area] =
                Layout::horizontal([Constraint::Fill(3), Constraint::Fill(2)])
                    .spacing(1)
                    .areas(area);
            self.draw_drawer(frame, drawer_area, utf8, "Ctrl+G");
            draw_comms_col(frame, talk_area, comms);
            return;
        }

        let [stow_area, near_area, talk_area] = Layout::horizontal([
            Constraint::Length(36),
            Constraint::Fill(3),
            Constraint::Fill(4),
        ])
        .spacing(1)
        .areas(area);

        let stow_lines = self.stowage_gauge_lines(utf8);
        draw_titled_col(frame, stow_area, "Stowage & Wallet", stow_lines);

        let mut near_lines = Vec::new();
        let focused_subtitle = self.focused_interactable_quest_subtitle();
        if self.interactables.is_empty() {
            near_lines.push(Line::from(Span::styled(
                "Walk to a desk, hatch, or crewmate.",
                Style::default().fg(Color::DarkGray),
            )));
        } else {
            let max_rows = if focused_subtitle.is_some() { 5 } else { 6 };
            let win = visible_window(self.interactables.len(), self.focus_idx, max_rows);
            for idx in win {
                if let Some(it) = self.interactables.get(idx) {
                    let focused = idx == self.focus_idx;
                    let prefix = if focused { "[E] > " } else { "      " };
                    let is_recover_rig = it.label.contains("Recover Rig");
                    let is_turn_in = !is_recover_rig
                        && it.label.starts_with("[?]")
                        && it.label.contains("Turn In");
                    let is_offer_or_q = !is_recover_rig
                        && (it.label.starts_with("[!]") || it.label.starts_with("[Q]"));
                    let is_in_progress =
                        !is_recover_rig && it.label.starts_with("[?]") && !is_turn_in;
                    let is_passenger = !is_recover_rig && it.label.starts_with("[$]");
                    let is_crew_hire = !is_recover_rig && it.label.starts_with("[#]");
                    let style = if is_recover_rig {
                        Style::default()
                            .fg(Color::LightRed)
                            .add_modifier(Modifier::BOLD)
                    } else if is_turn_in || is_passenger {
                        Style::default()
                            .fg(Color::Green)
                            .add_modifier(Modifier::BOLD)
                    } else if is_offer_or_q {
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD)
                    } else if is_in_progress || is_crew_hire {
                        Style::default()
                            .fg(Color::Cyan)
                            .add_modifier(Modifier::BOLD)
                    } else if focused {
                        Style::default()
                            .fg(Color::Green)
                            .add_modifier(Modifier::BOLD)
                    } else {
                        Style::default().fg(Color::Gray)
                    };
                    near_lines.push(Line::from(Span::styled(
                        format!("{prefix}{}", it.label),
                        style,
                    )));
                    if focused && let Some((ref sub, scol)) = focused_subtitle {
                        near_lines.push(Line::from(Span::styled(
                            format!("  {sub}"),
                            Style::default().fg(scol),
                        )));
                    }
                }
            }
        }
        draw_titled_col(
            frame,
            near_area,
            "Nearby Interactables (Tab / e)",
            near_lines,
        );
        draw_comms_col(frame, talk_area, comms);
    }

    /// Draw the Port Services Drawer as a centered modal overlay when invoked via `Ctrl+T`
    /// in plain ANSI SSH TUI mode (when Kitty/Sixel pixel view is closed).
    pub fn draw_modal_overlay(&self, frame: &mut Frame<'_>, body: Rect, utf8: bool) {
        if self.drawer.is_none() || body.width < 30 || body.height < 8 {
            return;
        }
        let w = window_width(body.width, 120);
        let h = body.height.saturating_sub(2).min(26);
        let x = body.x + (body.width.saturating_sub(w)) / 2;
        let y = body.y + (body.height.saturating_sub(h)) / 2;
        let rect = Rect::new(x, y, w, h);
        frame.render_widget(Clear, rect);
        self.draw_drawer_box(frame, rect, utf8);
    }

    // ---- Private Helpers ----------------------------------------------------

    fn handle_drawer_key(
        &mut self,
        key: Key,
        manifest_panels: &[String],
        now: Instant,
    ) -> WalkKeyOutcome {
        let mut out = WalkKeyOutcome {
            consumed: true,
            redraw: true,
            ..WalkKeyOutcome::default()
        };
        let Some(kind) = self.drawer else {
            return out;
        };
        // Letting go of a key, or holding it, is no press: it neither cancels nor confirms.
        if matches!(
            key,
            Key::Release(_) | Key::CharRelease(_) | Key::CharRepeat(_)
        ) {
            out.redraw = false;
            return out;
        }
        self.quest_bid_due = false;
        self.shop_due = false;

        // Free-text hull name editing inside Co-op drawer
        if kind == PortDrawerKind::Coop && self.editing_hull_name {
            match key {
                Key::Esc => self.editing_hull_name = false,
                Key::Backspace => {
                    self.custom_hull_input.pop();
                }
                Key::Enter => {
                    self.editing_hull_name = false;
                    self.press_sign_on(now, &mut out);
                }
                Key::Char(c)
                    if (c.is_ascii_alphanumeric() || c == ' ' || c == '-' || c == '\'')
                        && self.custom_hull_input.len() < 28 =>
                {
                    self.custom_hull_input.push(c);
                }
                _ => {}
            }
            return out;
        }

        // Clear any pending drawer confirmation arm unless the user presses the confirming key.
        let keep_arm = matches!(
            (kind, &key),
            (
                PortDrawerKind::Sailing,
                Key::Enter | Key::Char('x' | 'u' | 'w' | 'P')
            ) | (PortDrawerKind::Coop, Key::Enter)
                | (
                    PortDrawerKind::Trade,
                    Key::Enter | Key::Char('b' | 'B' | 'u' | 'U' | 'v' | 'V')
                )
        );
        if !keep_arm {
            self.let_go_of_the_first();
        }

        if kind == PortDrawerKind::Sim && self.matches.open && self.match_list_key(&key, &mut out) {
            return out;
        }

        match key {
            Key::Esc | Key::Ctrl('t') => {
                self.close_drawer();
                return out;
            }
            Key::Tab | Key::BackTab => {
                let next = if key == Key::Tab {
                    kind.next()
                } else {
                    kind.prev()
                };
                self.drawer = Some(next);
                self.cursor_row = 0;
                self.drawer_log_scroll = 0;
                if next == PortDrawerKind::Trade {
                    self.show_board();
                }
                return out;
            }
            Key::PgUp => {
                let max_scroll = self.drawer_log.len().saturating_sub(1);
                self.drawer_log_scroll = self.drawer_log_scroll.saturating_add(4).min(max_scroll);
                return out;
            }
            Key::PgDn => {
                self.drawer_log_scroll = self.drawer_log_scroll.saturating_sub(4);
                return out;
            }
            _ => {}
        }

        match kind {
            PortDrawerKind::Trade => {
                let row_count = self.trade_row_count();
                match key {
                    Key::Left | Key::Right | Key::Char('h' | 'l') => {
                        if self.trade_subtab == 2 {
                            self.locker_pane_right = !self.locker_pane_right;
                            self.cursor_row = 0;
                        } else if self.trade_subtab <= 1 {
                            self.trade_subtab = 1 - self.trade_subtab;
                            self.cursor_row = 0;
                        } else {
                            self.trade_subtab = 0;
                            self.cursor_row = 0;
                        }
                    }
                    Key::Char('i' | 'I') => {
                        self.trade_subtab = if self.trade_subtab == 2 { 0 } else { 2 };
                        self.cursor_row = 0;
                    }
                    Key::Char('a' | 'A') => {
                        self.trade_subtab = if self.trade_subtab == 3 { 0 } else { 3 };
                        self.cursor_row = 0;
                        // The list is of the goods of every shop.
                        self.set_shop(None);
                    }
                    Key::Char('v' | 'V') if self.trade_subtab <= 1 => {
                        self.let_go_of_the_first();
                        self.trade_filter = self.trade_filter.cycle();
                        self.cursor_row = 0;
                    }
                    Key::Char('v' | 'V') if self.trade_subtab == 2 => {
                        self.sell_every_lot(now, &mut out);
                    }
                    Key::Char('m' | 'M') => {
                        self.custom_trade_qty = None;
                        self.qty_preset_idx = QTY_PRESETS.len() - 1; // 0 = Max Fit / Max Sell
                    }
                    Key::Char('u' | 'U') => {
                        let need_fuel = self.stowage.max_reaction_kg <= 0
                            || self.stowage.reaction_kg < self.stowage.max_reaction_kg;
                        let need_stores = self.stowage.max_stores_days <= 0
                            || self.stowage.stores_days < self.stowage.max_stores_days;
                        self.top_up(need_fuel, need_stores, now, &mut out);
                    }
                    Key::Char('o' | 'O') if self.trade_subtab <= 1 => self.switch_shop(),
                    Key::Char('o' | 'O') if self.trade_subtab == 2 => {
                        out.commands.push("+locker/open".to_string());
                        self.push_drawer_log("> +locker/open".to_string());
                        out.refresh_trade = true;
                    }
                    Key::Char('e' | 'E') => {
                        out.open_list = Some((ExchangeTab::default(), None));
                    }
                    Key::Up | Key::Char('k') => {
                        self.cursor_row = self.cursor_row.saturating_sub(1);
                    }
                    Key::Down | Key::Char('j') => {
                        if row_count > 0 {
                            self.cursor_row = (self.cursor_row + 1).min(row_count - 1);
                        }
                    }
                    Key::Char('[') => {
                        self.custom_trade_qty = None;
                        self.qty_preset_idx = self.qty_preset_idx.saturating_sub(1);
                    }
                    Key::Char(']') => {
                        self.custom_trade_qty = None;
                        self.qty_preset_idx = (self.qty_preset_idx + 1).min(QTY_PRESETS.len() - 1);
                    }
                    Key::Char('g' | 'G') => {
                        if (self.quest_trade_ready_to_sail_dest().is_some()
                            || self.origin_port_restock_desk().is_some())
                            && let Some(idx) = self.asks.iter().position(|a| self.is_restock_ask(a))
                        {
                            // With both short, the quantity is that of the row, and not of the desk to walk to.
                            let supply = supply_of(&self.asks[idx]);
                            self.custom_trade_qty = supply.map(|slug| self.restock_qty(slug));
                            self.show_row(0, idx);
                        } else if !self.apply_quest_trade_jump()
                            && self.quest_refit_hold_readiness().is_some_and(|r| !r.ready)
                            && let Some(idx) =
                                self.bids.iter().position(|b| self.is_refit_clear_bid(b))
                        {
                            self.show_row(1, idx);
                        }
                    }
                    Key::Char('c' | 'C') => {
                        if self.trade_subtab == 2 {
                            self.inv_category = self.inv_category.cycle();
                            self.cursor_row = 0;
                        } else if self.quest_refit_hold_readiness().is_some_and(|r| r.ready) {
                            self.drawer = Some(PortDrawerKind::Coop);
                            self.cursor_row = 0;
                            self.drawer_log_scroll = 0;
                        }
                    }
                    Key::Char('f' | 'F') => {
                        if self.effective_quest_trade_need().is_none() {
                            self.try_trigger_quest_ready_turn_in(&mut out);
                        } else if let Some(ref sec) = self.secondary_quest_ready_turn_in
                            && sec.can_finish_now
                            && !sec.finish_cmd.is_empty()
                        {
                            let cmd = sec.finish_cmd.clone();
                            out.commands.push(cmd.clone());
                            self.push_drawer_log(format!("> {cmd}"));
                            self.drawer = None;
                        }
                    }
                    Key::Char('d' | 'D') => {
                        if self.quest_dest_port.is_some() {
                            self.drawer = Some(PortDrawerKind::Sailing);
                            self.cursor_row = 0;
                            self.drawer_log_scroll = 0;
                            self.apply_quest_destination_jump();
                        }
                    }
                    Key::Char('r') => {
                        self.ensure_queries(manifest_panels, &mut out.queries);
                        out.refresh_trade = true;
                    }
                    Key::Char('>' | 'p') => {
                        if let Some(after) = self.trade_next_after {
                            self.trade_page = Some(after);
                            self.push_drawer_log(format!(
                                "[TRADE] Loading next page after #{after}..."
                            ));
                        }
                    }
                    // Strictly bind `b` to Buy Asks, `s` to Sell Bids, and `Enter` to active subtab (`SSH-M-05`).
                    Key::Char('b' | 'B') => {
                        if self.trade_subtab == 0 {
                            self.execute_trade_buy(now, &mut out);
                        } else if self.trade_subtab >= 2 {
                            self.trade_subtab = 0;
                            self.cursor_row = 0;
                        }
                    }
                    Key::Char('s' | 'S') if self.held_bid().is_some() => {
                        self.sell_from_hold(&mut out);
                    }
                    Key::Char('s' | 'S') => {
                        if self.trade_subtab == 1 {
                            self.execute_trade_sell(&mut out);
                        } else if self.trade_subtab >= 2 {
                            self.trade_subtab = 1;
                            self.cursor_row = 0;
                        }
                    }
                    Key::Enter => {
                        if self.trade_subtab == 0 {
                            self.execute_trade_buy(now, &mut out);
                        } else if self.trade_subtab == 1 {
                            self.execute_trade_sell(&mut out);
                        } else if self.trade_subtab == 2
                            && !self.locker_pane_right
                            && let Some(why) = self.hold_stays_aboard.clone()
                        {
                            if self.held_bid().is_some() {
                                self.sell_from_hold(&mut out);
                            } else {
                                self.push_drawer_log(format!("[Locker] {why}"));
                            }
                        } else if self.trade_subtab == 2 {
                            self.execute_locker_transfer(&mut out);
                        } else {
                            self.execute_arbitrage_buy(now, &mut out);
                        }
                    }
                    _ => {}
                }
            }
            PortDrawerKind::Jobs => match key {
                Key::Up | Key::Char('k') => {
                    self.cursor_row = self.cursor_row.saturating_sub(1);
                }
                Key::Down | Key::Char('j') => {
                    self.cursor_row = (self.cursor_row + 1).min(JOB_ROWS.len() - 1);
                }
                Key::Char('o') => {
                    out.commands.push("+locker/open".to_string());
                    self.push_drawer_log("> +locker/open".to_string());
                }
                Key::Char('f' | 'F') => {
                    let recover_rig = self.quest_mining_ore_stowed() == Some(false);
                    let can_finish_here = self
                        .effective_ready_turn_in()
                        .is_some_and(|(r, _)| r.can_finish_now && !r.finish_cmd.is_empty());
                    if recover_rig || can_finish_here {
                        self.try_trigger_quest_ready_turn_in(&mut out);
                    } else if self.quest_mining_status.is_some() {
                        self.press_row(SURVEYS, &mut out);
                    } else if self.quest_dest_port.is_some() || self.quest_tour_mastered {
                        self.press_row(HAULAGE, &mut out);
                    }
                }
                Key::Char('s' | 'S') => {
                    if self.quest_tour_mastered {
                        self.press_row(SURVEYS, &mut out);
                    }
                }
                Key::Enter => {
                    if let Some((_, does)) = JOB_ROWS.get(self.cursor_row) {
                        self.press_row(*does, &mut out);
                    }
                }
                _ => {}
            },
            PortDrawerKind::Industry => match key {
                Key::Up | Key::Char('k') => {
                    self.cursor_row = self.cursor_row.saturating_sub(1);
                }
                Key::Down | Key::Char('j') => {
                    self.cursor_row = (self.cursor_row + 1).min(WORKS_ROWS.len() - 1);
                }
                Key::Char('m') => {
                    out.open_list = Some((ExchangeTab::Listings, None));
                }
                Key::Char('p') => {
                    if let Some(ref act) = self.quest_coop_action
                        && act.command.starts_with("+coop/refit")
                    {
                        if self.quest_refit_hold_readiness().is_some_and(|r| !r.ready) {
                            self.drawer = Some(PortDrawerKind::Trade);
                            self.show_whole_board();
                            self.trade_subtab = 1;
                            self.push_drawer_log(
                                "[Refit] Hold not empty — opening Exchange SELL".to_string(),
                            );
                        } else {
                            out.commands.push(act.command.clone());
                        }
                    }
                }
                Key::Char('h') => {
                    if let Some(need) = self.effective_quest_trade_need() {
                        out.open_list = Some((ExchangeTab::History, Some(need.commodity_slug)));
                    }
                }
                Key::Char('f' | 'F') => {
                    let has_refit = self
                        .quest_coop_action
                        .as_ref()
                        .is_some_and(|a| a.command.starts_with("+coop/refit"));
                    if !has_refit {
                        self.try_trigger_quest_ready_turn_in(&mut out);
                    }
                }
                Key::Enter => {
                    if let Some((_, does)) = WORKS_ROWS.get(self.cursor_row) {
                        self.press_row(*does, &mut out);
                    }
                }
                _ => {}
            },
            PortDrawerKind::Sailing => match key {
                Key::Up | Key::Char('k') => self.step_port(false),
                Key::Down | Key::Char('j') => self.step_port(true),
                Key::Char('r') => {
                    self.queue_depart = !self.queue_depart;
                }
                Key::Char('g' | 'G') => {
                    self.apply_quest_destination_jump();
                }
                Key::Char('c' | 'C') => {
                    out.commands.push("+chart/ground".to_string());
                    self.push_drawer_log("[Sailing] Ground Chart: +chart/ground".to_string());
                }
                Key::Char('b' | 'B') => {
                    self.drawer = Some(PortDrawerKind::Trade);
                    self.show_board();
                }
                Key::Char('l' | 'L') => {
                    let preflight_blocked = self.docked
                        && !self.settled_pad
                        && self.quest_departure().is_some_and(|pf| !pf.stocked);
                    if self.settled_pad() {
                        self.push_drawer_log(PAD_LOCK_REASON.to_string());
                    } else if self.aboard_ship
                        && (self.quest_arrived_at_destination() || preflight_blocked)
                    {
                        self.step_ashore(now, &mut out);
                        self.push_drawer_log("> +ship/leave".to_string());
                        self.drawer = None;
                    }
                }
                Key::Char('f' | 'F') => {
                    if !self.aboard_ship && self.quest_arrived_at_destination() {
                        self.try_trigger_quest_ready_turn_in(&mut out);
                    }
                }
                Key::Char('v' | 'V') => {
                    if self.quest_mining_ore_stowed() == Some(false) {
                        out.commands
                            .push(recover_rig_command(self.rig_out).to_string());
                        self.push_drawer_log(format!(
                            "[Sailing] Recover Rig: {}",
                            recover_rig_command(self.rig_out)
                        ));
                    }
                }
                Key::Char('u') => self.undock(now, &mut out),
                Key::Char('o') => Self::open_plan(&mut out),
                Key::Char('p') => self.act_on_plan("Pause", &mut out),
                Key::Char('P') => self.resume_plan(now, &mut out),
                Key::Char('x') => {
                    const ARM_KEY: &str = "sailing:clear";
                    if self.is_second(ARM_KEY, now) {
                        self.act_on_plan("Clear", &mut out);
                    } else {
                        self.armed_drawer_action.wait(ARM_KEY.to_string(), now);
                        self.push_drawer_log(
                            "[Confirm] Press x again to run +ship/order clear (any other key cancels)."
                                .to_string(),
                        );
                    }
                }
                Key::Char('w') => {
                    if self.has_room_in_plan(2) {
                        self.top_up(true, true, now, &mut out);
                    } else {
                        self.armed_drawer_action.disarm();
                    }
                }
                Key::Char('d') => {
                    // Guard `+helm/dock` while ashore (`SSH-L-01`); while underway in space
                    // (`!self.docked`), prefer the selected corridor (`H-40`) over any stale venue.
                    if !self.aboard_ship {
                        self.push_drawer_log(
                            "[Sailing] Board your ship before issuing +helm/dock.".to_string(),
                        );
                    } else if let Some(target_id) = if !self.docked {
                        self.picked_port.as_ref().or(self.current_venue.as_ref())
                    } else {
                        self.current_venue.as_ref().or(self.picked_port.as_ref())
                    } {
                        out.commands.push(format!("+helm/dock {target_id}"));
                        self.push_drawer_log(format!("> +helm/dock {target_id}"));
                    }
                }
                Key::Enter if self.queue_depart => self.file_departure(now, &mut out),
                Key::Enter => {
                    self.let_go_of_the_first();
                    if let Some(Destination { venue, name, .. }) = self.sail_to() {
                        let cmd = format!("+ship/plan {venue}");
                        out.commands.push(cmd.clone());
                        self.push_drawer_log(format!("[Sailing] {name}: {cmd}"));
                    } else {
                        self.push_drawer_log(format!("[Sailing] {}", self.no_port()));
                    }
                }
                _ => {}
            },
            PortDrawerKind::Coop => match key {
                Key::Char('r') => {
                    self.hull_suggestion_idx =
                        (self.hull_suggestion_idx + 1) % HULL_SUGGESTIONS.len();
                    if let Some(&sug) = HULL_SUGGESTIONS.get(self.hull_suggestion_idx) {
                        self.custom_hull_input = sug.to_string();
                    }
                }
                Key::Char('n' | 'e') => {
                    self.editing_hull_name = true;
                }
                Key::Char('t') => {
                    out.commands.push("+coop".to_string());
                    self.push_drawer_log("> +coop".to_string());
                }
                Key::Char('s') => out.open_treasury = true,
                Key::Char('p') => {
                    if self.quest_refit_hold_readiness().is_some_and(|r| !r.ready) {
                        self.drawer = Some(PortDrawerKind::Trade);
                        self.show_whole_board();
                        self.trade_subtab = 1;
                        self.push_drawer_log(
                            "[Refit] Hold not empty — opening Exchange SELL".to_string(),
                        );
                    } else {
                        out.commands.push("+coop/refit prospector".to_string());
                    }
                }
                Key::Char('f' | 'F') => {
                    if self.quest_coop_action.is_none() {
                        self.try_trigger_quest_ready_turn_in(&mut out);
                    }
                }
                Key::Enter => self.press_sign_on(now, &mut out),
                _ => {}
            },
            PortDrawerKind::Sim => match key {
                Key::Up | Key::Char('k') => {
                    self.cursor_row = self.cursor_row.saturating_sub(1);
                }
                Key::Down | Key::Char('j') => {
                    self.cursor_row = (self.cursor_row + 1).min(self.sim_loadouts().len() - 1);
                }
                Key::Left | Key::Char('[' | 'h') => {
                    let count = self.simulator.as_ref().map_or(0, |s| s.tournaments.len());
                    if count > 0 {
                        let span = count + 1;
                        self.sim_tour_filter = (self.sim_tour_filter + span - 1) % span;
                    }
                }
                Key::Right | Key::Char(']' | 'l' | 'f') => {
                    let count = self.simulator.as_ref().map_or(0, |s| s.tournaments.len());
                    if count > 0 {
                        let span = count + 1;
                        self.sim_tour_filter = (self.sim_tour_filter + 1) % span;
                    }
                }
                Key::Char('v' | 'V') => {
                    self.sim_tour_scope = self.sim_tour_scope.cycle();
                }
                Key::Char('r' | 'R' | 'n' | 'N' | 'c' | 'C') if self.in_sim_center() => {
                    self.push_drawer_log(format!("[SIM] {SIM_DRILLS_ELSEWHERE}"));
                }
                Key::Char('r' | 'R') => {
                    if let Some(drill_id) = self
                        .simulator
                        .as_ref()
                        .and_then(|s| s.last_debrief.as_ref())
                        .map(|d| d.drill_id.clone())
                        .filter(|id| !id.is_empty())
                    {
                        let cmd = format!("SIM DRILL {drill_id}");
                        self.push_drawer_log(format!("[SIM] Re-fly {drill_id} ({cmd})"));
                        out.commands.push(cmd);
                        self.close_drawer();
                    }
                }
                Key::Char('n' | 'N') => {
                    if let Some(next_id) = self
                        .simulator
                        .as_ref()
                        .and_then(|s| s.last_debrief.as_ref())
                        .map(|d| d.next_drill_id.clone())
                        .filter(|id| !id.is_empty())
                    {
                        let cmd = format!("SIM DRILL {next_id}");
                        self.push_drawer_log(format!("[SIM] Next drill {next_id} ({cmd})"));
                        out.commands.push(cmd);
                        self.close_drawer();
                    }
                }
                Key::Char('c' | 'C') => {
                    if let Some(career) = self.sim_career_summary()
                        && !career.recommended_drill_id.is_empty()
                    {
                        let cmd = format!("SIM DRILL {}", career.recommended_drill_id);
                        self.push_drawer_log(format!(
                            "[SIM] {} ({cmd})",
                            career.recommended_action_label
                        ));
                        out.commands.push(cmd);
                        self.close_drawer();
                    }
                }
                Key::Char('s' | 'S') => {
                    if let Some(receipt) = self.format_last_sim_debrief_receipt() {
                        self.push_drawer_log(
                            "[SIM] Prefilled verified run receipt into composer.".to_string(),
                        );
                        out.prefill_input = Some(format!("say {receipt}"));
                        self.close_drawer();
                    }
                }
                Key::Char('u' | 'U') => {
                    let dossiers = super::ground_tactics::SIM_CHASSIS_DOSSIERS;
                    self.sim_chassis_idx = (self.sim_chassis_idx + 1) % dossiers.len();
                    let d = dossiers[self.sim_chassis_idx];
                    let cmd = format!("SIM UNIT {}", d.id);
                    self.push_drawer_log(format!("[Sim] Chassis: {} ({})", d.title, d.weapons));
                    out.commands.push(cmd);
                }
                Key::Char('m' | 'M') => {
                    self.sim_mode_hold = !self.sim_mode_hold;
                    let mode = if self.sim_mode_hold {
                        "hold"
                    } else {
                        "skirmish"
                    };
                    let cmd = format!("SIM MODE {mode}");
                    self.push_drawer_log(format!("> {cmd}"));
                    out.commands.push(cmd);
                }
                Key::Char('a' | 'A') => {
                    let cap = self
                        .simulator
                        .as_ref()
                        .map_or(6, |s| s.max_ai_per_side.clamp(1, 6));
                    self.sim_ai_count = (self.sim_ai_count % cap) + 1;
                    let cmd = format!("SIM AI {}", self.sim_ai_count);
                    self.push_drawer_log(format!("> {cmd}"));
                    out.commands.push(cmd);
                }
                Key::Char('d' | 'D') => {
                    // B-108: onboard ship simulators reject `SIM AI CLASS` (`ship_sim.rs:1479`).
                    if self.simulator.as_ref().is_some_and(|s| s.is_ship_sim) {
                        self.push_drawer_log(
                            "[Sim] AI Core Class is unavailable in onboard ship simulator bays."
                                .to_string(),
                        );
                    } else {
                        let tiers = super::ground_tactics::SIM_AI_CLASS_TIERS;
                        self.sim_ai_class_idx = (self.sim_ai_class_idx + 1) % tiers.len();
                        let (code, lbl) = tiers[self.sim_ai_class_idx];
                        let cmd = format!("SIM AI CLASS {code}");
                        self.push_drawer_log(format!("[Sim] AI Core Cap: {lbl} ({cmd})"));
                        out.commands.push(cmd);
                    }
                }
                Key::Char('p' | 'P') => {
                    // B-108: onboard ship simulators reject `SIM MIND` (`ship_sim.rs:1487`).
                    if self.simulator.as_ref().is_some_and(|s| s.is_ship_sim) {
                        self.push_drawer_log(
                            "[Sim] Mind Doctrine profiles are unavailable in onboard ship simulator bays."
                                .to_string(),
                        );
                    } else {
                        let profiles = super::ground_tactics::SIM_DOCTRINE_PROFILES;
                        self.sim_doctrine_idx = (self.sim_doctrine_idx + 1) % profiles.len();
                        let prof = profiles[self.sim_doctrine_idx];
                        let cmd = format!("SIM MIND Standard PROFILE {prof}");
                        self.push_drawer_log(format!("[Sim] Doctrine Profile: {prof}"));
                        out.commands.push(cmd);
                    }
                }
                Key::Char('H' | 'e' | 'E') => self.show_matches(true),
                Key::Enter => {
                    if let Some(&(label, cmd)) = self.sim_loadouts().get(self.cursor_row) {
                        let running = self
                            .simulator
                            .as_ref()
                            .is_some_and(|s| s.match_state.eq_ignore_ascii_case("running"));
                        if running && (cmd == "SIM START" || cmd.starts_with("SIM DRILL ")) {
                            self.push_drawer_log(
                                "[Sim] Match already running — use SIM ABORT or SIM CONCEDE first."
                                    .to_string(),
                            );
                        } else {
                            out.commands.push(cmd.to_string());
                            self.push_drawer_log(format!("[SIM] {label} ({cmd})"));
                            if cmd == "SIM START" || cmd.starts_with("SIM DRILL ") {
                                // Close drawer proactively so entering cockpit never traps keys (`SSH-C-04`).
                                self.close_drawer();
                            }
                        }
                    }
                }
                _ => {}
            },
            PortDrawerKind::Npc => match key {
                Key::Up | Key::Char('k') => {
                    self.cursor_row = self.cursor_row.saturating_sub(1);
                }
                Key::Down | Key::Char('j') => {
                    let rows = self.keepers_shops().len() + NPC_TOPICS.len();
                    self.cursor_row = (self.cursor_row + 1).min(rows - 1);
                }
                Key::Char('n') => {
                    if !self.actors.is_empty() {
                        let cur = self
                            .actors
                            .iter()
                            .position(|a| a.name == self.selected_npc_name)
                            .unwrap_or(0);
                        if let Some(next_act) = self.actors.get((cur + 1) % self.actors.len()) {
                            self.selected_npc_name.clone_from(&next_act.name);
                        }
                    }
                }
                // A quote or the crew terms book nothing and spend nothing, so one press sends it.
                Key::Char('p' | 'P') => {
                    if let Some(m) = self.selected_npc_service_mark() {
                        let cmd = m.command.clone();
                        self.push_drawer_log(format!("> {cmd}"));
                        out.commands.push(cmd);
                    }
                }
                Key::Char('q' | 'Q') => {
                    if let Some(m) = self.selected_npc_quest_marker().cloned() {
                        self.close_drawer();
                        out.open_quest_for_npc = Some((m.npc_id, m.npc_name));
                    }
                }
                Key::Char('f' | 'F' | 'c' | 'C') => {
                    if let Some(brief) = self.selected_npc_quest_brief().cloned()
                        && brief.quick_action_key == Some('f')
                        && !brief.quick_action_cmd.is_empty()
                    {
                        out.commands.push(brief.quick_action_cmd.clone());
                        self.push_drawer_log(format!("> {}", brief.quick_action_cmd));
                        self.close_drawer();
                    }
                }
                Key::Char('a' | 'A') => {
                    if let Some(brief) = self.selected_npc_quest_brief().cloned()
                        && brief.quick_action_key == Some('a')
                        && !brief.quick_action_cmd.is_empty()
                    {
                        out.commands.push(brief.quick_action_cmd.clone());
                        self.push_drawer_log(format!("> {}", brief.quick_action_cmd));
                        self.close_drawer();
                    }
                }
                Key::Char('t' | 'T') => {
                    let target = if self.selected_npc_name.is_empty() {
                        self.actors
                            .first()
                            .map(|a| a.name.as_str())
                            .unwrap_or_default()
                    } else {
                        self.selected_npc_name.as_str()
                    };
                    let prefill = apply_npc_address_prefill("", target);
                    self.push_drawer_log(format!("[TALK] Prefilled `{prefill}` into composer."));
                    self.close_drawer();
                    out.prefill_input = Some(prefill);
                }
                Key::Enter => {
                    let shops = self.keepers_shops();
                    if let Some(shop) = shops.get(self.cursor_row) {
                        let shop = shop.id.clone();
                        self.open_drawer(PortDrawerKind::Trade, manifest_panels, &mut out.queries);
                        self.open_shop(shop);
                    } else if let Some(&(_, question)) =
                        NPC_TOPICS.get(self.cursor_row - shops.len())
                    {
                        let cmd = if self.selected_npc_name.is_empty() {
                            format!("say {question}")
                        } else {
                            apply_npc_address_prefill(question, &self.selected_npc_name)
                        };
                        out.commands.push(cmd);
                    }
                }
                _ => {}
            },
        }

        out
    }

    /// The rows of the Trade drawer's open list.
    fn trade_row_count(&self) -> usize {
        match self.trade_subtab {
            0 => self.shown_asks().len(),
            1 => self.shown_bids().len(),
            2 if self.locker_pane_right => self.locker.as_ref().map_or(0, |l| l.items.len()),
            2 => self.filtered_hold_items().len(),
            _ => self.current_arbitrage_opps().len(),
        }
    }

    fn execute_trade_buy(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        let Some(ask) = self.shown_asks().get(self.cursor_row).cloned() else {
            return;
        };
        let (Some(stock), Some(price)) = (ask.quantity, ask.unit_price_minor) else {
            self.push_drawer_log(format!(
                "[BUY] The server did not say the price or the stock of #{}.",
                ask.listing_id
            ));
            return;
        };
        if stock <= 0 {
            self.push_drawer_log(format!("[BUY] #{} has no available stock.", ask.listing_id));
            return;
        }
        let preset = self.active_trade_qty_setting();
        let want_qty = if preset == 0 {
            let Some(max_fit) = self.max_fit_for_ask(&ask) else {
                self.push_drawer_log(
                    "[BUY] Hold stowage unavailable; press r to refresh before using Max Fit."
                        .to_string(),
                );
                return;
            };
            if ask.sold_whole {
                stock
            } else {
                max_fit.max(1)
            }
        } else if ask.sold_whole {
            stock
        } else {
            preset.min(stock)
        };
        if let Some(why) = self.purchase_of(&ask, want_qty).block() {
            self.push_drawer_log(format!("[BUY] {why}."));
            return;
        }
        let Some(authorized_total_minor) = price.checked_mul(want_qty) else {
            self.push_drawer_log("[BUY] Quote total overflow; purchase halted.".to_string());
            return;
        };
        // Canonical server syntax (`mush-market/src/commands.rs:700-711`): `+market/quote <id>=<qty>` (`C-20`).
        let quote = format!("+market/quote {}={want_qty}", ask.listing_id);
        let whole = if ask.sold_whole { "Sold whole: " } else { "" };
        let total = format_credits(authorized_total_minor);
        let terms = format!("{whole}{want_qty} x {} for {total}", ask.good_name);
        if !self.confirms(&quote, &terms, spending::BOARD, now) {
            return;
        }
        let prior_quote_ids = self.own_quotes.iter().map(|q| q.quote_id.clone()).collect();
        self.pending_quote = Some(PendingQuote {
            listing_id: ask.listing_id,
            quantity: want_qty,
            max_unit_price_minor: price,
            authorized_total_minor,
            prior_quote_ids,
            created_at: now,
        });
        out.commands.push(quote);
        out.refresh_trade = true;
        self.push_drawer_log(format!(
            "[QUOTE] Requesting {want_qty} x {} @ {}...",
            ask.good_name,
            format_credits(price)
        ));
    }

    fn execute_trade_sell(&mut self, out: &mut WalkKeyOutcome) {
        let Some(bid) = self.shown_bids().get(self.cursor_row).cloned() else {
            return;
        };
        let Some(wanted) = bid.quantity_wanted else {
            self.push_drawer_log(format!(
                "[SELL] The server did not say how much #{} takes.",
                bid.listing_id
            ));
            return;
        };
        if bid.funded == Some(false) || wanted <= 0 {
            self.push_drawer_log(format!(
                "[SELL] Bid #{} is not buying right now: the buyer cannot pay, or takes no more.",
                bid.listing_id
            ));
            return;
        }
        if !self.stowage_loaded {
            self.push_drawer_log(
                "[SELL] Hold stowage unavailable; press r to refresh before selling.".to_string(),
            );
            return;
        }
        let held = self
            .cargo_lots
            .iter()
            .filter(|c| c.good_id == bid.good_id)
            .map(|c| c.quantity)
            .sum::<i64>();
        if held <= 0 {
            self.push_drawer_log(format!("[SELL] Hold carries 0 units of {}.", bid.good_name));
            return;
        }
        let preset = self.active_trade_qty_setting();
        let sell_qty = if preset == 0 {
            held.min(wanted)
        } else {
            preset.min(held).min(wanted)
        };
        if sell_qty <= 0 {
            return;
        }
        // Canonical server syntax (`mush-market/src/commands.rs:889-910`): `+market/sell <id>=<qty>` (`C-20`).
        out.commands
            .push(format!("+market/sell {}={sell_qty}", bid.listing_id));
        out.refresh_trade = true;
        self.push_drawer_log(format!(
            "[SELL] Selling {sell_qty} x {} into bid #{}...",
            bid.good_name, bid.listing_id
        ));
    }

    fn filtered_hold_items(&self) -> Vec<(super::trade_desk::StowageItemDetail, bool)> {
        let mut out = Vec::new();
        for item in &self.stowage_details {
            if self.inv_category.matches(item, false) {
                out.push((item.clone(), false));
            }
        }
        for sup in &self.supply_details {
            if self.inv_category.matches(sup, true) {
                out.push((sup.clone(), true));
            }
        }
        out
    }

    fn current_arbitrage_opps(&self) -> Vec<super::trade_desk::ArbitrageOpportunity> {
        self.bulletins.as_ref().map_or_else(Vec::new, |b| {
            super::trade_desk::compute_arbitrage_opportunities(
                b,
                self.current_venue.as_deref(),
                self.credits_minor.unwrap_or(0),
                12,
            )
        })
    }

    fn stowage_detail_for_good(
        &self,
        good_id: &str,
    ) -> Option<&super::trade_desk::StowageItemDetail> {
        let want = super::trade_desk::normalize_good_code(good_id);
        self.stowage_details
            .iter()
            .find(|i| super::trade_desk::normalize_good_code(&i.good) == want)
    }

    fn execute_locker_transfer(&mut self, out: &mut WalkKeyOutcome) {
        let Some(ref locker) = self.locker else {
            self.push_drawer_log(
                if self.current_venue.is_some() && self.trade_note.is_none() {
                    format!("[Locker] {}", super::trade_desk::LOCKER_UNREAD)
                } else {
                    "[Locker] No port locker data here (press o to open).".to_string()
                },
            );
            return;
        };
        if !locker.open {
            self.push_drawer_log(
                "[Locker] Port locker is closed here — press o to run +locker/open.".to_string(),
            );
            return;
        }
        let preset = self.active_trade_qty_setting();
        let (from_v, to_v, good, qty, locked) = if !self.locker_pane_right {
            let items = self.filtered_hold_items();
            let Some((item, _is_supply)) = items.get(self.cursor_row) else {
                return;
            };
            let move_qty = if preset == 0 {
                item.movable_qty
            } else {
                preset.min(item.movable_qty)
            };
            (
                self.hold_vault_id,
                locker.vault_id,
                item.good.clone(),
                move_qty,
                self.hold_charter_locked,
            )
        } else {
            let Some(item) = locker.items.get(self.cursor_row) else {
                return;
            };
            let move_qty = if preset == 0 {
                item.movable_qty
            } else {
                preset.min(item.movable_qty)
            };
            (
                locker.vault_id,
                self.hold_vault_id,
                item.good.clone(),
                move_qty,
                false,
            )
        };
        if qty <= 0 && !locked {
            self.push_drawer_log(
                "[Locker] Parts and sealed lots stay where they are: only loose goods move."
                    .to_string(),
            );
            return;
        }
        match super::trade_desk::build_vault_transfer_command(from_v, to_v, &good, qty, locked) {
            Ok(cmd) => {
                self.push_drawer_log(format!("> {cmd}"));
                out.commands.push(cmd);
                out.refresh_trade = true;
            }
            Err(reason) => {
                self.push_drawer_log(format!("[Locker] {reason}"));
            }
        }
    }

    fn execute_arbitrage_buy(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        let opps = self.current_arbitrage_opps();
        let Some(opp) = opps.get(self.cursor_row) else {
            return;
        };
        // B-64: refuse non-orderable goods (Parts/Kits) and remote buy ports.
        if !super::trade_desk::is_standing_orderable_good(&opp.good) {
            self.armed_drawer_action.disarm();
            self.push_drawer_log(format!(
                "[Arbitrage] {} cannot be filed as a standing order.",
                opp.good
            ));
            return;
        }
        if !self
            .current_venue
            .as_deref()
            .is_some_and(|cv| cv.eq_ignore_ascii_case(&opp.buy_port_id))
        {
            self.armed_drawer_action.disarm();
            self.push_drawer_log(format!(
                "[Arbitrage] Dock at {} before filing this buy order.",
                opp.buy_port_name
            ));
            return;
        }
        let preset = self.active_trade_qty_setting();
        let qty = if preset == 0 {
            opp.avail_qty.clamp(1, 20)
        } else {
            preset.min(opp.avail_qty).max(1)
        };
        let buy_cmd = super::trade_desk::build_arbitrage_buy_leg(opp, qty);
        let most = super::trade_desk::most_whole_credits(opp.buy_minor).saturating_mul(100);
        let terms = format!(
            "{qty} x {} for {} at most, to sell at {}",
            opp.good,
            format_credits(most.saturating_mul(qty)),
            opp.sell_port_name
        );
        if !self.confirms(&buy_cmd, &terms, spending::PLAN, now) {
            return;
        }
        self.send_plan_orders(vec![buy_cmd], out);
        self.push_drawer_log(format!(
            "[Arbitrage] Queued buy leg only; depart for {} after buy confirms.",
            opp.sell_port_id
        ));
    }

    fn trigger_focused_interactable(
        &mut self,
        manifest_panels: &[String],
        now: Instant,
        out: &mut WalkKeyOutcome,
    ) {
        let Some(target) = self.interactables.get(self.focus_idx).cloned() else {
            return;
        };
        // Keep at most ONE movement command in flight; if a room transition is still
        // unacknowledged, defer the interaction until authoritative `OutputEvent::Room` lands.
        if self.pending_move_target.is_some()
            || self.active_location_key != self.server_location_key
        {
            if self.pending_move_target.is_none() {
                let from = self.server_location_key.clone();
                let dest = self.active_location_key.clone();
                let _ = self.try_send_single_move_hop(&from, &dest, now, &mut out.commands);
            }
            self.pending_interaction = Some(PendingInteraction {
                action: target.action,
                target_room: self.active_location_key.clone(),
                manifest_panels: manifest_panels.to_vec(),
                created_at: now,
            });
            return;
        }

        self.execute_interact_action(target.action, manifest_panels, out);
    }

    fn execute_interact_action(
        &mut self,
        action: InteractAction,
        manifest_panels: &[String],
        out: &mut WalkKeyOutcome,
    ) {
        match action {
            InteractAction::OpenDrawer(kind) => {
                self.open_drawer(kind, manifest_panels, &mut out.queries);
            }
            InteractAction::OpenShop(shop) => {
                self.open_drawer(PortDrawerKind::Trade, manifest_panels, &mut out.queries);
                self.open_shop(shop);
            }
            InteractAction::OpenNpc { id, name } => {
                if let Some(m) = self.find_quest_marker(&id, &name)
                    && matches!(m.marker.as_str(), "available" | "turn_in")
                {
                    out.open_quest_for_npc = Some((id, name));
                    return;
                }
                self.selected_npc_name = name;
                self.open_drawer(PortDrawerKind::Npc, manifest_panels, &mut out.queries);
            }
            InteractAction::Command(cmd) => {
                out.commands.push(cmd.to_string());
            }
            InteractAction::GoTo(room) => {
                let way = |room| self.first_bfs_step(&self.active_location_key, room);
                // The bay is entered from the hold.
                let hop = way(room).or_else(|| way("hold").filter(|_| room == "bay"));
                out.commands.extend(hop.map(|(cmd, _)| cmd));
            }
            InteractAction::PlanSite => out.commands.extend(self.plan_site_command()),
            InteractAction::PadStep => {
                let launch = || Some(LAUNCH.to_owned());
                let step = self
                    .pad_step()
                    .map_or_else(launch, |step| step.command.clone());
                out.commands.extend(step);
            }
            InteractAction::TakeBridgeHelm => {
                self.seated_at_helm = true;
                out.commands.push("+helm/station command".to_string());
                out.enter_helm_cockpit = true;
            }
        }
    }

    /// The lock lets out only who stands in it. From another deck this gives the first step there, and
    /// `+ship/leave` follows when they have come to it. `None` where there is no way to walk.
    pub fn walk_ashore(&mut self, now: Instant) -> Option<Vec<String>> {
        let (from, lock) = (self.server_location_key.clone(), "airlock");
        if !self.aboard_ship || self.first_bfs_step(&from, lock).is_none() {
            return None;
        }
        let mut first = Vec::new();
        self.try_send_single_move_hop(&from, lock, now, &mut first);
        self.pending_interaction = Some(PendingInteraction {
            action: InteractAction::Command("+ship/leave"),
            target_room: lock.to_owned(),
            manifest_panels: Vec::new(),
            created_at: now,
        });
        Some(first)
    }

    fn step_ashore(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        let way = self.walk_ashore(now);
        out.commands
            .extend(way.unwrap_or_else(|| vec!["+ship/leave".to_owned()]));
    }

    fn try_send_single_move_hop(
        &mut self,
        from_id: &str,
        target_id: &str,
        now: Instant,
        cmds: &mut Vec<String>,
    ) -> bool {
        if from_id == target_id || self.pending_move_target.is_some() {
            return false;
        }
        if let Some((cmd, hop_room)) = self.first_bfs_step(from_id, target_id) {
            self.pending_move_target = Some((hop_room, now));
            self.next_move_allowed_at = Some(now + MOVE_STEP_COOLDOWN);
            cmds.push(cmd);
            true
        } else {
            false
        }
    }

    fn advance_pending_interaction_move(&mut self, now: Instant) {
        let Some(target_room) = self
            .pending_interaction
            .as_ref()
            .map(|pi| pi.target_room.clone())
        else {
            return;
        };
        if self.server_location_key == target_room || self.pending_move_target.is_some() {
            return;
        }
        let from = self.server_location_key.clone();
        let mut step_cmds = Vec::new();
        if self.try_send_single_move_hop(&from, &target_room, now, &mut step_cmds) {
            self.pending_orders.extend(step_cmds);
        } else {
            self.pending_interaction = None;
        }
    }

    fn resume_pending_interaction_if_arrived(&mut self) {
        let arrived = self.pending_interaction.as_ref().is_some_and(|pi| {
            self.pending_move_target.is_none() && self.server_location_key == pi.target_room
        });
        if !arrived {
            return;
        }
        let Some(pi) = self.pending_interaction.take() else {
            return;
        };
        let mut out = WalkKeyOutcome::default();
        self.execute_interact_action(pi.action, &pi.manifest_panels, &mut out);
        self.pending_orders.extend(out.commands);
        self.pending_followup_queries.extend(out.queries);
    }

    fn step_avatar(&mut self, fwd_m: f64, strafe_m: f64, now: Instant, cmds: &mut Vec<String>) {
        let old_x = self.you_x;
        let old_y = self.you_y;
        let old_floor = self.you_floor;
        let old_loc = self.active_location_key.clone();

        let rad = ((self.you_heading_mdeg as f64) / 1000.0).to_radians();
        let dx = rad.sin() * fwd_m + rad.cos() * strafe_m;
        let dy = rad.cos() * fwd_m - rad.sin() * strafe_m;
        let cand_x = self.you_x + dx;
        let cand_y = self.you_y + dy;

        let mut moved_avatar = false;
        if self.is_walkable(cand_x, cand_y, self.you_floor) {
            self.you_x = cand_x;
            self.you_y = cand_y;
            moved_avatar = true;
        } else if self.is_walkable(cand_x, self.you_y, self.you_floor) {
            self.you_x = cand_x;
            moved_avatar = true;
        } else if self.is_walkable(self.you_x, cand_y, self.you_floor) {
            self.you_y = cand_y;
            moved_avatar = true;
        }
        if moved_avatar
            && self
                .last_step_at
                .is_none_or(|t| now.saturating_duration_since(t) >= Duration::from_millis(95))
        {
            self.you_stride = (self.you_stride + 1).rem_euclid(8);
            self.last_step_at = Some(now);
        }

        // Clear stair/teleport re-arm latch once the avatar has walked clear of the return portal.
        if let Some((rx, ry, rfloor)) = self.portal_rearm {
            let d = ((self.you_x - rx).powi(2) + (self.you_y - ry).powi(2)).sqrt();
            if rfloor != self.you_floor || d >= STAIR_LANDING_CLEARANCE_M {
                self.portal_rearm = None;
            }
        }

        // Check stairway & non-adjacent doorway portals first (`SSH-C-02`: guarded against ping-pong!)
        let active_portals = if self.aboard_ship {
            &self.ship_portals
        } else {
            &self.portals
        };
        let mut stepped_portal: Option<(i64, String, f64, f64)> = None;
        for p in active_portals {
            if p.from_room != self.active_location_key {
                continue;
            }
            let is_trigger_portal = p.stairs_to.is_some() || p.teleport;
            if !is_trigger_portal {
                continue;
            }
            if let Some((rx, ry, rfloor)) = self.portal_rearm
                && rfloor == p.floor
                && ((p.x_m - rx).powi(2) + (p.y_m - ry).powi(2)).sqrt() < 1.0
            {
                continue;
            }
            let dist = ((p.x_m - self.you_x).powi(2) + (p.y_m - self.you_y).powi(2)).sqrt();
            if dist <= STAIR_TRIGGER_RADIUS_M {
                let dest_floor = p.stairs_to.unwrap_or(p.floor);
                stepped_portal = Some((dest_floor, p.to_room.clone(), p.x_m, p.y_m));
                break;
            }
        }
        if let Some((dest_floor, dest_room, from_px, from_py)) = stepped_portal {
            let prev_room = self.active_location_key.clone();
            self.you_floor = dest_floor;
            self.active_location_key = dest_room.clone();
            // Place avatar cleanly inside `dest_room`, strictly > STAIR_TRIGGER_RADIUS_M from
            // any return portal leaving `dest_room` so stepping onto a stair NEVER ping-pongs (`SSH-C-02`).
            let return_portal = self.active_portals().iter().find(|rp| {
                rp.from_room == dest_room
                    && rp.to_room == prev_room
                    && (rp.stairs_to.is_some() || rp.teleport)
            });
            let (ret_x, ret_y) = return_portal.map_or((from_px, from_py), |rp| (rp.x_m, rp.y_m));
            if let Some(rm) = self.find_room(&dest_room).cloned() {
                let (lx, ly) = safe_stair_landing(&rm, ret_x, ret_y);
                self.you_x = lx;
                self.you_y = ly;
            }
            self.portal_rearm = Some((ret_x, ret_y, dest_floor));
        } else {
            // Check horizontal room transition with hysteresis
            let still_inside_current = self.find_room(&self.active_location_key).is_some_and(|r| {
                r.floor == self.you_floor && r.contains(self.you_x, self.you_y, -0.25)
            });
            if !still_inside_current {
                let rooms = if self.aboard_ship {
                    &self.ship_rooms
                } else {
                    &self.rooms
                };
                if let Some(entered) = rooms
                    .iter()
                    .find(|r| {
                        r.floor == self.you_floor
                            && r.contains(self.you_x, self.you_y, HYSTERESIS_M)
                    })
                    .map(|r| r.entry_id.clone())
                {
                    self.active_location_key = entered;
                }
            }
        }

        if self.active_location_key != old_loc
            && self
                .pending_interaction
                .as_ref()
                .is_some_and(|pi| pi.target_room != self.active_location_key)
        {
            self.pending_interaction = None;
        }

        // 1-in-flight BFS server movement synchronization
        if self.active_location_key != self.server_location_key
            && self.pending_move_target.is_none()
            && self.next_move_allowed_at.is_none_or(|t| now >= t)
            && let Some((cmd, hop_room)) =
                self.first_bfs_step(&self.server_location_key, &self.active_location_key)
        {
            self.pending_move_target = Some((hop_room, now));
            self.next_move_allowed_at = Some(now + MOVE_STEP_COOLDOWN);
            cmds.push(cmd);
        }

        self.refresh_nearest_focus();
        if (self.you_x - old_x).abs() > 1e-6
            || (self.you_y - old_y).abs() > 1e-6
            || self.you_floor != old_floor
            || self.active_location_key != old_loc
        {
            self.bump_scene();
        }
    }

    fn active_portals(&self) -> &[PortalGeom] {
        if self.aboard_ship {
            &self.ship_portals
        } else {
            &self.portals
        }
    }

    fn is_walkable(&self, x: f64, y: f64, floor: i64) -> bool {
        let rooms = if self.aboard_ship {
            &self.ship_rooms
        } else {
            &self.rooms
        };
        if rooms
            .iter()
            .any(|r| r.floor == floor && r.contains(x, y, 0.55))
        {
            return true;
        }
        let portals = self.active_portals();
        portals.iter().any(|p| {
            (p.floor == floor || p.stairs_to == Some(floor))
                && ((p.x_m - x).powi(2) + (p.y_m - y).powi(2)).sqrt() <= (p.width_m * 0.65).max(1.3)
        })
    }

    fn find_room(&self, entry_id: &str) -> Option<&RoomGeom> {
        let list = if self.aboard_ship {
            &self.ship_rooms
        } else {
            &self.rooms
        };
        list.iter().find(|r| r.entry_id == entry_id)
    }

    fn snap_to_room(&mut self, entry_id: &str) {
        self.active_location_key = entry_id.to_string();
        self.portal_rearm = None;
        if let Some(r) = self.find_room(entry_id).cloned() {
            let (cx, cy) = r.center();
            self.you_x = cx;
            self.you_y = cy;
            self.you_floor = r.floor;
        }
    }

    fn first_bfs_step(&self, from_id: &str, to_id: &str) -> Option<(String, String)> {
        if from_id == to_id {
            return None;
        }
        let portals = self.active_portals();
        let mut queue: VecDeque<(String, Option<(String, String)>)> = VecDeque::new();
        let mut visited: HashSet<String> = HashSet::new();
        queue.push_back((from_id.to_string(), None));
        visited.insert(from_id.to_string());

        while let Some((cur, first_hop)) = queue.pop_front() {
            for p in portals {
                if p.from_room != cur
                    || visited.contains(&p.to_room)
                    || !p.command.starts_with("goto ")
                {
                    continue;
                }
                let hop = first_hop
                    .clone()
                    .unwrap_or_else(|| (p.command.clone(), p.to_room.clone()));
                if p.to_room == to_id {
                    return Some(hop);
                }
                visited.insert(p.to_room.clone());
                queue.push_back((p.to_room.clone(), Some(hop)));
            }
        }
        None
    }

    fn match_ship_compartment(&self, raw: &str) -> Option<String> {
        let lower = raw.trim().to_ascii_lowercase();
        for r in &self.ship_rooms {
            if r.entry_id == lower || r.name.to_ascii_lowercase() == lower {
                return Some(r.entry_id.clone());
            }
        }
        if lower.contains("bridge") {
            Some("bridge".to_string())
        } else if lower.contains("airlock") || lower.contains("lock") {
            Some("airlock".to_string())
        } else if lower.contains("passage") || lower.contains("spine") {
            Some("passage".to_string())
        } else if lower.contains("crew")
            || lower.contains("bunk")
            || lower.contains("galley")
            || lower.contains("quarter")
            || lower.contains("mess")
        {
            Some("crew".to_string())
        } else if lower.contains("hold") || lower.contains("cargo") {
            Some("hold".to_string())
        } else if lower.contains("eng") || lower.contains("drive") || lower.contains("crawlway") {
            Some("engineering".to_string())
        } else {
            None
        }
    }

    fn rebuild_actors_and_interactables(&mut self, view: &RoomView, self_name: Option<&str>) {
        self.actors.clear();
        self.interactables.clear();

        let (rcx, rcy, rfloor, rmin_x, rmax_x, rmin_y, rmax_y) = self
            .find_room(&self.active_location_key)
            .map_or((0.0, 0.0, 0, -6.0, 6.0, -6.0, 6.0), |r| {
                let (cx, cy) = r.center();
                (cx, cy, r.floor, r.min_x, r.max_x, r.min_y, r.max_y)
            });

        let clamp_in_room = |x: f64, y: f64| -> (f64, f64) {
            let x0 = (rmin_x + 1.2).min(rcx);
            let x1 = (rmax_x - 1.2).max(rcx);
            let y0 = (rmin_y + 1.2).min(rcy);
            let y1 = (rmax_y - 1.2).max(rcy);
            (x.clamp(x0, x1), y.clamp(y0, y1))
        };

        // Live server schema (`crates/mush-npc/src/module.rs:4500-4592`):
        // `RoomView.ambient["occupants"] = { "npcs": ["#12"], "dormant": ["#13"], "players": ["#14"], "things": ["#15"] }`.
        let mut idx = 0usize;
        if let Some(occ) = view.ambient.get("occupants").and_then(Value::as_object) {
            let id_set = |key: &str| -> HashSet<String> {
                occ.get(key)
                    .and_then(Value::as_array)
                    .map(|arr| {
                        arr.iter()
                            .filter_map(Value::as_str)
                            .map(|s| sanitize(s).to_ascii_lowercase())
                            .collect()
                    })
                    .unwrap_or_default()
            };
            let npc_ids = id_set("npcs");
            let dormant_ids = id_set("dormant");
            let player_ids = id_set("players");
            let thing_ids = id_set("things");

            for item in &view.contents {
                let id_str = sanitize(&item.id.to_string());
                let id_low = id_str.to_ascii_lowercase();
                let name = sanitize(&item.name);
                if name.is_empty() || dormant_ids.contains(&id_low) || thing_ids.contains(&id_low) {
                    continue;
                }
                if npc_ids.contains(&id_low) {
                    let angle = (idx as f64) * 1.25 + 0.5;
                    let (ax, ay) = clamp_in_room(rcx + angle.cos() * 2.6, rcy + angle.sin() * 2.2);
                    let label = self.format_npc_interact_label(&id_str, &name, true);
                    self.actors.push(ActorEntry {
                        id: id_str.clone(),
                        name: name.clone(),
                        npc: true,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                    });
                    self.interactables.push(InteractableTarget {
                        label,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                        action: InteractAction::OpenNpc { id: id_str, name },
                    });
                    idx += 1;
                } else if player_ids.contains(&id_low)
                    && !self_name.is_some_and(|me| me.eq_ignore_ascii_case(&name))
                {
                    let angle = (idx as f64) * 1.25 + 0.9;
                    let (ax, ay) = clamp_in_room(rcx + angle.cos() * 2.4, rcy + angle.sin() * 2.0);
                    self.actors.push(ActorEntry {
                        id: id_str.clone(),
                        name: name.clone(),
                        npc: false,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                    });
                    self.interactables.push(InteractableTarget {
                        label: format!("Greet {name}"),
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                        action: InteractAction::OpenNpc { id: id_str, name },
                    });
                    idx += 1;
                }
            }
        } else {
            // Legacy fallback when `ambient["occupants"]` is absent (e.g. older fixtures)
            let mut dormant = HashSet::new();
            if let Some(d_arr) = view.ambient.get("dormant_npcs").and_then(Value::as_array) {
                for d in d_arr {
                    if let Some(s) = d.as_str() {
                        dormant.insert(sanitize(s).to_ascii_lowercase());
                    }
                }
            }
            let has_explicit =
                view.ambient.contains_key("npcs") || view.ambient.contains_key("players");
            if let Some(npcs) = view.ambient.get("npcs").and_then(Value::as_array) {
                for n in npcs.iter().take(12) {
                    let id = n
                        .get("id")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    let name = n
                        .get("name")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    if name.is_empty()
                        || dormant.contains(&id.to_ascii_lowercase())
                        || dormant.contains(&name.to_ascii_lowercase())
                    {
                        continue;
                    }
                    let angle = (idx as f64) * 1.25 + 0.5;
                    let (ax, ay) = clamp_in_room(rcx + angle.cos() * 2.6, rcy + angle.sin() * 2.2);
                    let label = self.format_npc_interact_label(&id, &name, true);
                    self.actors.push(ActorEntry {
                        id: id.clone(),
                        name: name.clone(),
                        npc: true,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                    });
                    self.interactables.push(InteractableTarget {
                        label,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                        action: InteractAction::OpenNpc { id, name },
                    });
                    idx += 1;
                }
            }
            if let Some(players) = view.ambient.get("players").and_then(Value::as_array) {
                for p in players.iter().take(12) {
                    let id = p
                        .get("id")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    let name = p
                        .get("name")
                        .and_then(Value::as_str)
                        .map(sanitize)
                        .unwrap_or_default();
                    if name.is_empty() || self_name.is_some_and(|me| me.eq_ignore_ascii_case(&name))
                    {
                        continue;
                    }
                    let angle = (idx as f64) * 1.25 + 0.9;
                    let (ax, ay) = clamp_in_room(rcx + angle.cos() * 2.4, rcy + angle.sin() * 2.0);
                    self.actors.push(ActorEntry {
                        id: id.clone(),
                        name: name.clone(),
                        npc: false,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                    });
                    self.interactables.push(InteractableTarget {
                        label: format!("Greet {name}"),
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                        action: InteractAction::OpenNpc { id, name },
                    });
                    idx += 1;
                }
            }
            if !has_explicit {
                for item in view.contents.iter().take(8) {
                    let name = sanitize(&item.name);
                    if name.is_empty()
                        || self_name.is_some_and(|me| me.eq_ignore_ascii_case(&name))
                        || dormant.contains(&name.to_ascii_lowercase())
                    {
                        continue;
                    }
                    let id = sanitize(&item.id.to_string());
                    let angle = (idx as f64) * 1.3 + 0.6;
                    let (ax, ay) = clamp_in_room(rcx + angle.cos() * 2.5, rcy + angle.sin() * 2.0);
                    let label = self.format_npc_interact_label(&id, &name, true);
                    self.actors.push(ActorEntry {
                        id: id.clone(),
                        name: name.clone(),
                        npc: true,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                    });
                    self.interactables.push(InteractableTarget {
                        label,
                        x_m: ax,
                        y_m: ay,
                        floor: rfloor,
                        action: InteractAction::OpenNpc { id, name },
                    });
                    idx += 1;
                }
            }
        }

        // Architectural interactables for current room / compartment
        if self.aboard_ship {
            match self.active_location_key.as_str() {
                "bridge" => {
                    self.interactables.insert(
                        0,
                        InteractableTarget {
                            label: "Take Bridge Helm (+helm/station command)".to_string(),
                            x_m: rcx,
                            y_m: rmax_y - 1.2,
                            floor: rfloor,
                            action: InteractAction::TakeBridgeHelm,
                        },
                    );
                    self.interactables.push(InteractableTarget {
                        label: "Sailing & Corridor Plan".to_string(),
                        x_m: rcx + 1.6,
                        y_m: rcy,
                        floor: rfloor,
                        action: InteractAction::OpenDrawer(PortDrawerKind::Sailing),
                    });
                    self.interactables.push(InteractableTarget {
                        label: "Head Down to Engineering Sim Bay (passage)".to_string(),
                        x_m: rcx - 1.6,
                        y_m: rmin_y + 1.2,
                        floor: rfloor,
                        action: InteractAction::Command("passage"),
                    });
                }
                "airlock" if self.settled_pad => {
                    // Nobody steps out onto a pad, so the lock leads to the bay and to the bridge.
                    let bay = self.has_bay().then_some(("Go to Vehicle Bay", "bay"));
                    let ways = bay.into_iter().chain([("Go to Bridge", "bridge")]);
                    for (idx, (label, room)) in ways.enumerate() {
                        self.interactables.insert(
                            idx,
                            InteractableTarget {
                                label: format!("Outer lock sealed: {label}"),
                                x_m: rcx + 1.6 * idx as f64,
                                y_m: rmax_y - 1.0,
                                floor: rfloor,
                                action: InteractAction::GoTo(room),
                            },
                        );
                    }
                }
                "airlock" => {
                    let restock_ashore = self.is_docked_at_station_port()
                        && self.origin_port_restock_desk().is_some();
                    self.interactables.insert(
                        0,
                        InteractableTarget {
                            label: if restock_ashore {
                                "[!] Step Ashore to Restock (+ship/leave)".to_string()
                            } else {
                                self.airlock_step_ashore_interactable_label().to_string()
                            },
                            x_m: rcx,
                            y_m: rmax_y - 1.0,
                            floor: rfloor,
                            action: InteractAction::Command("+ship/leave"),
                        },
                    );
                }
                "hold" => {
                    self.interactables.insert(
                        0,
                        InteractableTarget {
                            label: "Inspect Hold & Port Exchange".to_string(),
                            x_m: rcx,
                            y_m: rcy,
                            floor: rfloor,
                            action: InteractAction::OpenDrawer(PortDrawerKind::Trade),
                        },
                    );
                    self.interactables.push(InteractableTarget {
                        label: "Cargo Hold Manifest Console (+ship/hold)".to_string(),
                        x_m: rcx - 1.8,
                        y_m: rcy + 1.2,
                        floor: rfloor,
                        action: InteractAction::Command("+ship/hold"),
                    });
                    self.interactables.push(InteractableTarget {
                        label: "Descend to Engineering Sim Bay (engineering)".to_string(),
                        x_m: rcx + 1.8,
                        y_m: rmin_y + 1.2,
                        floor: rfloor,
                        action: InteractAction::Command("engineering"),
                    });
                    if self.ship_rooms.iter().any(|r| r.entry_id == "bay") {
                        let bay_recover = self.quest_mining_ore_stowed() == Some(false);
                        let docked_before_surface = self.is_docked_at_station_port()
                            && self.is_pre_mine_surface_expedition();
                        let bay_quest = !docked_before_surface
                            && (self
                                .quest_mining_status
                                .as_ref()
                                .is_some_and(|m| !m.mine_done)
                                || self.quest_ship_target.as_deref() == Some("bay"));
                        self.interactables.push(InteractableTarget {
                            label: if bay_recover {
                                "[!] Enter Vehicle Bay — Recover Rig (+tv/bay in)".to_string()
                            } else if bay_quest {
                                "[Q] Enter Vehicle Bay (+tv/bay in)".to_string()
                            } else {
                                "Enter Vehicle Bay (+tv/bay in)".to_string()
                            },
                            x_m: rcx,
                            y_m: rmin_y + 1.2,
                            floor: rfloor,
                            action: InteractAction::Command("+tv/bay in"),
                        });
                    }
                }
                "bay" => {
                    let mut bay_exit_promoted = false;
                    if let Some(qm) = &self.quest_mining_status {
                        let docked_pre_mine = !qm.mine_done && self.is_docked_at_station_port();
                        let recover_label =
                            format!("[Q] Recover Rig ({})", recover_rig_command(self.rig_out));
                        let plan_label = format!("[Q] {}", self.plan_site_label());
                        let pad_label = self.pad_step_label();
                        let run = InteractAction::Command;
                        let (lbl, action, y_m) = if self.settled_pad && qm.has_mine_step {
                            let label = pad_label.as_str();
                            (label, InteractAction::PadStep, rmax_y - 1.0)
                        } else if qm.mine_done
                            && (!qm.recover_rig || self.quest_mining_ore_stowed() == Some(true))
                        {
                            bay_exit_promoted = true;
                            (
                                "[Q] Return to Cargo Hold (+tv/bay out)",
                                run("+tv/bay out"),
                                rmin_y + 1.2,
                            )
                        } else if qm.mine_done {
                            (
                                recover_label.as_str(),
                                run(recover_rig_command(self.rig_out)),
                                rmax_y - 1.0,
                            )
                        } else if docked_pre_mine && self.origin_port_restock_desk().is_some() {
                            (
                                "[!] Step Ashore to Restock (+ship/leave)",
                                run("+ship/leave"),
                                rmin_y + 1.2,
                            )
                        } else if docked_pre_mine && self.stowage_loaded {
                            let label = plan_label.as_str();
                            (label, InteractAction::PlanSite, rmin_y + 1.2)
                        } else {
                            (
                                "[Q] Launch Surface Rig (+tv/1 launch go)",
                                run(LAUNCH),
                                rmax_y - 1.0,
                            )
                        };
                        self.interactables.insert(
                            0,
                            InteractableTarget {
                                label: lbl.to_string(),
                                x_m: rcx,
                                y_m,
                                floor: rfloor,
                                action,
                            },
                        );
                    }
                    self.interactables.push(InteractableTarget {
                        label: "Rig Status & Launch Check (+tv)".to_string(),
                        x_m: rcx,
                        y_m: rmax_y - 1.4,
                        floor: rfloor,
                        action: InteractAction::Command("+tv"),
                    });
                    if !bay_exit_promoted {
                        self.interactables.push(InteractableTarget {
                            label: "Return to Cargo Hold (+tv/bay out)".to_string(),
                            x_m: rcx,
                            y_m: rmin_y + 1.2,
                            floor: rfloor,
                            action: InteractAction::Command("+tv/bay out"),
                        });
                    }
                }
                "crew" => {
                    self.interactables.insert(
                        0,
                        InteractableTarget {
                            label: "Crew Quarters Ship Log & Orders (+ship/orders)".to_string(),
                            x_m: rcx - 1.6,
                            y_m: rcy,
                            floor: rfloor,
                            action: InteractAction::Command("+ship/orders"),
                        },
                    );
                    self.interactables.push(InteractableTarget {
                        label: "Async Sim Tournament Board (SIM TOURNAMENT)".to_string(),
                        x_m: rcx + 1.6,
                        y_m: rcy,
                        floor: rfloor,
                        action: InteractAction::Command("SIM TOURNAMENT"),
                    });
                    self.interactables.push(InteractableTarget {
                        label: "Head to Passage & Engineering Sim Bay (passage)".to_string(),
                        x_m: rcx,
                        y_m: rmax_y - 1.2,
                        floor: rfloor,
                        action: InteractAction::Command("passage"),
                    });
                }
                "engineering" => {
                    self.interactables.insert(
                        0,
                        InteractableTarget {
                            label: "Onboard Combat Simulator Bay (SIM)".to_string(),
                            x_m: rcx,
                            y_m: rmax_y - 1.4,
                            floor: rfloor,
                            action: InteractAction::OpenDrawer(PortDrawerKind::Sim),
                        },
                    );
                }
                _ => {}
            }
        } else {
            let key = self.active_location_key.as_str();
            if key.contains("coop") || key.contains("registry") {
                self.interactables.insert(
                    0,
                    InteractableTarget {
                        label: "Co-op Charter & Registry Desk".to_string(),
                        x_m: rcx,
                        y_m: rmax_y - 1.8,
                        floor: rfloor,
                        action: InteractAction::OpenDrawer(PortDrawerKind::Coop),
                    },
                );
            } else if is_market_room(key) {
                // Where the server says the shops of the room, each has a desk of its own, below.
                let board = self.shop_desks().is_empty().then(|| InteractableTarget {
                    label: "Port Commodity Exchange Board".to_string(),
                    x_m: rcx,
                    y_m: rmax_y - 1.8,
                    floor: rfloor,
                    action: InteractAction::OpenDrawer(PortDrawerKind::Trade),
                });
                self.interactables.splice(0..0, board);
                self.interactables.push(InteractableTarget {
                    label: "Port Works, Shipyard & 24-Wk Trends".to_string(),
                    x_m: (rcx + 3.0).min(rmax_x - 1.5),
                    y_m: rmax_y - 1.8,
                    floor: rfloor,
                    action: InteractAction::OpenDrawer(PortDrawerKind::Industry),
                });
            } else if key.contains("slack")
                || key.contains("shift_board")
                || key.contains("arrivals")
                || key.contains("customs")
            {
                self.interactables.insert(
                    0,
                    InteractableTarget {
                        label: "Open Jobs, Haulage & Crew Board".to_string(),
                        x_m: rcx,
                        y_m: rmax_y - 1.8,
                        floor: rfloor,
                        action: InteractAction::OpenDrawer(PortDrawerKind::Jobs),
                    },
                );
            } else if key.contains("works")
                || key.contains("yard")
                || key.contains("service")
                || key.contains("clearing")
                || key.contains("tycho")
                || key.contains("receiving")
                || key.contains("maintenance")
            {
                self.interactables.insert(
                    0,
                    InteractableTarget {
                        label: "Port Works, Shipyard & Core Counter".to_string(),
                        x_m: rcx,
                        y_m: rmax_y - 1.8,
                        floor: rfloor,
                        action: InteractAction::OpenDrawer(PortDrawerKind::Industry),
                    },
                );
            } else if key.contains("concourse") {
                self.interactables.insert(
                    0,
                    InteractableTarget {
                        label: "Port Works, Jobs & Directory Kiosk".to_string(),
                        x_m: rcx,
                        y_m: rcy,
                        floor: rfloor,
                        action: InteractAction::OpenDrawer(PortDrawerKind::Industry),
                    },
                );
                self.interactables.push(InteractableTarget {
                    label: "Open Jobs, Haulage & Crew Board".to_string(),
                    x_m: (rcx - 3.0).max(rmin_x + 1.5),
                    y_m: rcy,
                    floor: rfloor,
                    action: InteractAction::OpenDrawer(PortDrawerKind::Jobs),
                });
            } else if key.contains("dockmaster") || key.contains("harbourmaster") {
                self.interactables.insert(
                    0,
                    InteractableTarget {
                        label: "Sailing & Corridor Route Desk".to_string(),
                        x_m: rcx,
                        y_m: rmax_y - 1.8,
                        floor: rfloor,
                        action: InteractAction::OpenDrawer(PortDrawerKind::Sailing),
                    },
                );
            } else if key.contains("berth") {
                let hatch_y = if self
                    .find_room(key)
                    .is_some_and(|r| self.room_glass_is_south(r))
                {
                    rmin_y + 1.2
                } else {
                    rmax_y - 1.2
                };
                self.interactables.insert(
                    0,
                    InteractableTarget {
                        label: "Board Cradled Hull (+ship/board)".to_string(),
                        x_m: rcx,
                        y_m: hatch_y,
                        floor: rfloor,
                        action: InteractAction::Command("+ship/board"),
                    },
                );
            } else if self.pack_id.contains("ooc")
                || key.contains("simulator")
                || key.contains("sim_red")
                || key.contains("sim_blue")
            {
                self.interactables.insert(
                    0,
                    InteractableTarget {
                        label: "Simulator Pod Console".to_string(),
                        x_m: rcx,
                        y_m: rmax_y - 1.6,
                        floor: rfloor,
                        action: InteractAction::OpenDrawer(PortDrawerKind::Sim),
                    },
                );
            }
            // Side by side along the counter, which stays first for its other desks.
            let desks = self.shop_desks().into_iter().enumerate();
            let desks: Vec<_> = desks
                .map(|(n, (id, label))| InteractableTarget {
                    label,
                    x_m: (rcx - 3.0 * (n + 1) as f64).max(rmin_x + 1.5),
                    y_m: rmax_y - 1.8,
                    floor: rfloor,
                    action: InteractAction::OpenShop(id),
                })
                .collect();
            let at = usize::from(!is_market_room(&self.active_location_key));
            let at = at.min(self.interactables.len());
            self.interactables.splice(at..at, desks);
        }

        self.sort_interactables_quest_first(false);
        self.refresh_nearest_focus();
    }

    fn refresh_nearest_focus(&mut self) {
        if self.interactables.is_empty() {
            self.focus_idx = 0;
            return;
        }
        let mut best_idx = self.focus_idx.min(self.interactables.len() - 1);
        let mut best_dist = f64::MAX;
        for (i, it) in self.interactables.iter().enumerate() {
            if it.floor != self.you_floor {
                continue;
            }
            let d = ((it.x_m - self.you_x).powi(2) + (it.y_m - self.you_y).powi(2)).sqrt();
            if d < best_dist {
                best_dist = d;
                best_idx = i;
            }
        }
        if best_dist <= 5.0 {
            self.focus_idx = best_idx;
        } else {
            self.focus_idx = self.focus_idx.min(self.interactables.len() - 1);
        }
    }

    /// Decode live `hull_stowage_json` (`crates/tacsim/src/port/ship.rs:1763-1773`) with legacy fallbacks.
    fn decode_stowage_obj(&mut self, st: &serde_json::Map<String, Value>) {
        self.stowage_loaded = true;
        self.stowage.unknown = [
            ["cargo_kg", "cargo_limit_kg"],
            ["cargo_l", "cargo_limit_l"],
            ["tank_kg", "tank_limit_kg"],
            ["stores_days", "stores_limit_days"],
        ]
        .map(|keys| {
            keys.iter()
                .any(|key| !st.get(*key).is_some_and(Value::is_number))
        });
        if let Some(v) = st.get("cargo_kg").and_then(Value::as_i64) {
            self.stowage.cargo_kg = v;
        }
        if let Some(v) = st
            .get("cargo_limit_kg")
            .or_else(|| st.get("max_cargo_kg"))
            .and_then(Value::as_i64)
            .filter(|&n| n > 0)
        {
            self.stowage.max_cargo_kg = v;
        }
        if let Some(v) = st.get("cargo_l").and_then(Value::as_f64) {
            self.stowage.cargo_m3 = v / 1000.0;
        } else if let Some(v) = st.get("cargo_m3").and_then(Value::as_f64) {
            self.stowage.cargo_m3 = v;
        }
        if let Some(v) = st
            .get("cargo_limit_l")
            .and_then(Value::as_f64)
            .filter(|&n| n > 0.0)
        {
            self.stowage.max_cargo_m3 = v / 1000.0;
        } else if let Some(v) = st
            .get("max_cargo_m3")
            .and_then(Value::as_f64)
            .filter(|&n| n > 0.0)
        {
            self.stowage.max_cargo_m3 = v;
        }
        if let Some(v) = st
            .get("tank_kg")
            .or_else(|| st.get("reaction_kg"))
            .or_else(|| st.get("fuel_kg"))
            .and_then(Value::as_i64)
        {
            self.stowage.reaction_kg = v;
        }
        if let Some(v) = st
            .get("tank_limit_kg")
            .or_else(|| st.get("max_reaction_kg"))
            .or_else(|| st.get("max_fuel_kg"))
            .and_then(Value::as_i64)
            .filter(|&n| n > 0)
        {
            self.stowage.max_reaction_kg = v;
        }
        if let Some(v) = st.get("stores_days").and_then(Value::as_i64).or_else(|| {
            st.get("stores_person_days")
                .and_then(Value::as_f64)
                .map(|f| f.round() as i64)
        }) {
            self.stowage.stores_days = v;
        }
        if let Some(v) = st
            .get("stores_limit_days")
            .and_then(Value::as_i64)
            .filter(|&n| n > 0)
        {
            self.stowage.max_stores_days = v;
        }
        self.hold_vault_id = st.get("vault_id").and_then(Value::as_u64);
        self.hold_charter_locked = st
            .get("charter_locked")
            .and_then(Value::as_bool)
            .unwrap_or(false);
        let stays = st.get("stays_aboard").and_then(Value::as_str);
        self.hold_stays_aboard = stays.map(sanitize).filter(|words| !words.is_empty());
        if let Some(items) = st.get("items").and_then(Value::as_array) {
            self.decode_cargo_items_arr(items);
            self.stowage_details = items
                .iter()
                .take(64)
                .filter_map(super::trade_desk::StowageItemDetail::decode)
                .collect();
        }
        if let Some(supplies) = st.get("supplies").and_then(Value::as_array) {
            self.supply_details = supplies
                .iter()
                .take(16)
                .filter_map(super::trade_desk::StowageItemDetail::decode)
                .collect();
        }
    }

    fn decode_cargo_items_arr(&mut self, arr: &[Value]) {
        self.cargo_lots.clear();
        for item in arr.iter().take(64) {
            let gid = item
                .get("good")
                .or_else(|| item.get("good_id"))
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default();
            let qty = item
                .get("qty")
                .or_else(|| item.get("quantity"))
                .and_then(Value::as_i64)
                .unwrap_or(0);
            if gid.is_empty() || qty <= 0 {
                continue;
            }
            let (gname, _, _) = self.lookup_goods_meta(&gid);
            self.cargo_lots.push(CargoLotRow {
                good_id: gid,
                good_name: gname,
                quantity: qty,
            });
        }
    }

    pub(super) fn push_drawer_log(&mut self, line: String) {
        let clean = sanitize(&line);
        if clean.is_empty() {
            return;
        }
        self.drawer_log.push_back(clean);
        while self.drawer_log.len() > DRAWER_LOG_CAP {
            self.drawer_log.pop_front();
        }
        self.drawer_log_scroll = 0;
    }

    /// Wave 208: Compact labeled hull deckplan schematic matching Unity/Web compartment codes
    /// (`BRG`, `PSG`, `CRW`, `LCK`, `HLD`, `BAY`, `SIM`), deck elevation arrows (`^`/`v`), and
    /// active compartment highlight.
    #[must_use]
    pub fn ship_deckplan_strip(&self, utf8: bool) -> Option<String> {
        if !self.aboard_ship {
            return None;
        }
        let active = if self.active_location_key.is_empty() {
            self.server_location_key.as_str()
        } else {
            self.active_location_key.as_str()
        };
        let quest_target = self.quest_ship_target.as_deref().unwrap_or("");
        let has_bay = self.ship_rooms.iter().any(|r| r.entry_id == "bay");
        let up = if utf8 { "▲" } else { "^" };
        let dn = if utf8 { "▼" } else { "v" };
        let link = if utf8 { "─" } else { "-" };

        let tag = |id: &str, code: &str, suffix: &str| -> String {
            let is_cur = active.eq_ignore_ascii_case(id);
            let is_q = !quest_target.is_empty() && quest_target.eq_ignore_ascii_case(id);
            let qmark = if is_q { "!" } else { "" };
            if is_cur {
                format!("[{code}{suffix}{qmark}]")
            } else {
                format!("{code}{suffix}{qmark}")
            }
        };

        let lower_wing = if has_bay {
            format!(
                "{}/{}",
                tag("bay", "BAY", ""),
                tag("engineering", "SIM", "*")
            )
        } else {
            tag("engineering", "SIM", "*")
        };
        Some(format!(
            "Deck: {}{link}{}({}/{}){link}{}({lower_wing})",
            tag("bridge", "BRG", up),
            tag("passage", "PSG", ""),
            tag("crew", "CRW", ""),
            tag("airlock", "LCK", ""),
            tag("hold", "HLD", dn),
        ))
    }

    fn stowage_gauge_lines(&self, utf8: bool) -> Vec<Line<'static>> {
        let st = &self.stowage;
        let wallet = self.wallet_text();
        let [no_mass, no_volume, no_tank, no_stores] = if self.stowage_loaded {
            st.unknown
        } else {
            [true; 4]
        };
        let gauge = |unknown: bool, label: &str, used: f64, cap: f64, text: String| {
            if unknown {
                gauge_row(label, 0.0, 1.0, "--".to_string(), utf8)
            } else {
                gauge_row(label, used, cap, text, utf8)
            }
        };
        let readiness = self.quest_stowage_readiness();
        let hold_label = if readiness.as_ref().is_some_and(|r| r.gauge_kind == "cargo") {
            "*Hold Mass"
        } else {
            "Hold Mass"
        };
        let react_label = if readiness
            .as_ref()
            .is_some_and(|r| r.gauge_kind == "propellant")
        {
            "*Reaction"
        } else {
            "Reaction"
        };
        let stores_label = if readiness
            .as_ref()
            .is_some_and(|r| r.gauge_kind == "provisions")
        {
            "*Stores"
        } else {
            "Stores"
        };
        let mut rows = vec![
            Line::from(vec![
                Span::styled("Wallet: ", Style::default().fg(Color::Gray)),
                Span::styled(
                    wallet,
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                ),
            ]),
            gauge(
                no_mass,
                hold_label,
                st.cargo_kg as f64,
                st.max_cargo_kg.max(1) as f64,
                format!(
                    "{:.1}/{:.1} t",
                    st.cargo_kg as f64 / 1000.0,
                    st.max_cargo_kg as f64 / 1000.0
                ),
            ),
            gauge(
                no_volume,
                "Packed Vol",
                st.cargo_m3,
                st.max_cargo_m3.max(1.0),
                format!("{:.0}/{:.0} m3", st.cargo_m3, st.max_cargo_m3),
            ),
            gauge(
                no_tank,
                react_label,
                st.reaction_kg as f64,
                st.max_reaction_kg.max(1) as f64,
                format!("{:.1} t", st.reaction_kg as f64 / 1000.0),
            ),
            gauge(
                no_stores,
                stores_label,
                st.stores_days as f64,
                st.max_stores_days.max(1) as f64,
                format!("{}/{} crew-days", st.stores_days, st.max_stores_days),
            ),
        ];
        if let Some(r) = readiness {
            let (tag, col) = if self.is_quest_loaded() {
                ("[READY]", Color::Green)
            } else {
                ("[QUEST]", Color::Yellow)
            };
            rows.push(Line::from(Span::styled(
                format!(
                    "{tag} {}: {}/{} {}",
                    r.label, r.current_qty, r.target_qty, r.unit
                ),
                Style::default().fg(col).add_modifier(Modifier::BOLD),
            )));
        }
        if let Some(strip) = self.ship_deckplan_strip(utf8) {
            rows.push(Line::from(Span::styled(
                strip,
                Style::default().fg(Color::Cyan),
            )));
        }
        rows
    }

    pub(crate) fn draw_drawer_box(&self, frame: &mut Frame<'_>, area: Rect, utf8: bool) {
        self.draw_drawer(frame, area, utf8, "+ship/plan");
    }

    /// `tells_place` is the key or the command that shows the text of a port that has no room here. Under the walk
    /// the key closes the picture, and the drawer is then a window with room for it.
    fn draw_drawer(&self, frame: &mut Frame<'_>, area: Rect, utf8: bool, tells_place: &str) {
        let Some(active) = self.drawer else {
            return;
        };
        let all_tabs = [
            PortDrawerKind::Trade,
            PortDrawerKind::Jobs,
            PortDrawerKind::Industry,
            PortDrawerKind::Sailing,
            PortDrawerKind::Coop,
            PortDrawerKind::Sim,
            PortDrawerKind::Npc,
        ];
        // Compact tab bar fits cleanly inside 69-col inner width at the 120-col floor (`SSH-M-04`).
        let mut title_spans = vec![Span::raw(" Port: ")];
        for t in all_tabs {
            if t == active {
                let active_lbl = if utf8 {
                    format!("◢ {} ◣ ", t.label())
                } else {
                    format!("[{}] ", t.label())
                };
                title_spans.push(Span::styled(
                    active_lbl,
                    Style::default()
                        .fg(Color::Black)
                        .bg(Color::Cyan)
                        .add_modifier(Modifier::BOLD),
                ));
            } else {
                title_spans.push(Span::styled(
                    format!("{} ", t.label()),
                    Style::default().fg(Color::DarkGray),
                ));
            }
        }
        let border_type = if utf8 {
            ratatui::widgets::BorderType::Double
        } else {
            ratatui::widgets::BorderType::Plain
        };
        let mut block = Block::default()
            .borders(Borders::ALL)
            .border_type(border_type)
            .border_style(Style::default().fg(Color::Cyan))
            .title(Line::from(title_spans));
        let own_key = match active {
            PortDrawerKind::Trade => {
                let desk = "e: prices, depth, your listings, orders and debts";
                match self.sells_here() {
                    Some(sale) if self.trade_subtab == 2 => format!(" v: {sale} | {desk} "),
                    Some(sale) => format!(" i, v: {sale} | {desk} "),
                    None => format!(" {desk} "),
                }
            }
            PortDrawerKind::Sim if self.matches.open => String::new(),
            PortDrawerKind::Sim if self.simulator.as_ref().is_some_and(|sim| sim.is_ship_sim) => {
                " H: the last runs ".to_owned()
            }
            PortDrawerKind::Sim => " H: the last matches and their replays ".to_owned(),
            _ => String::new(),
        };
        if !own_key.is_empty() {
            block = block.title_bottom(own_key);
        }
        let inner = block.inner(area);
        frame.render_widget(block, area);
        if inner.height == 0 || inner.width < 20 {
            return;
        }

        let inner_h = usize::from(inner.height);
        let inner_w = usize::from(inner.width);

        // Reserve dedicated bottom viewport for `drawer_log` so multi-line output is ALWAYS
        // visible and scrollable via PgUp/PgDn (`SSH-H-05`).
        // The terms of signing on need the rows of the log, which has only their beginning.
        let signs = active == PortDrawerKind::Coop && self.armed_sign_on().is_some();
        let log_total = if signs { 0 } else { self.drawer_log.len() };
        let (log_rows, log_hdr_rows) = if log_total == 0 {
            (0usize, 0usize)
        } else if inner_h >= 14 {
            let want = if self.drawer_log_scroll > 0 {
                (inner_h / 2).clamp(4, 12)
            } else {
                (inner_h / 3).clamp(3, 8)
            };
            (want.min(log_total), 1usize)
        } else if inner_h >= 7 {
            (2usize.min(log_total), 1usize)
        } else {
            (1usize.min(log_total), 0usize)
        };
        let main_budget = inner_h.saturating_sub(log_rows + log_hdr_rows).max(1);

        let mut lines: Vec<Line<'static>> = Vec::new();
        let step_suffix = self.quest_step_badge.as_str();
        match active {
            PortDrawerKind::Trade => {
                let gauge_count = if main_budget >= 7 { 3 } else { 1 };
                for g in self.stowage_gauge_lines(utf8).into_iter().take(gauge_count) {
                    lines.push(g);
                }
                let preset = self.active_trade_qty_setting();
                let qty_word = if preset == 0 {
                    "Max".to_string()
                } else {
                    format!("{preset}")
                };
                let buy_style = if self.trade_subtab == 0 {
                    Style::default()
                        .fg(Color::Green)
                        .add_modifier(Modifier::BOLD)
                } else {
                    Style::default().fg(Color::DarkGray)
                };
                let sell_style = if self.trade_subtab == 1 {
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD)
                } else {
                    Style::default().fg(Color::DarkGray)
                };
                let hold_style = if self.trade_subtab == 2 {
                    Style::default()
                        .fg(Color::Cyan)
                        .add_modifier(Modifier::BOLD)
                } else {
                    Style::default().fg(Color::DarkGray)
                };
                let arb_style = if self.trade_subtab == 3 {
                    Style::default()
                        .fg(Color::Magenta)
                        .add_modifier(Modifier::BOLD)
                } else {
                    Style::default().fg(Color::DarkGray)
                };
                let more = self.trade_next_after.is_some();
                let more_tag = if more && !self.reads_on() {
                    " >:more"
                } else {
                    ""
                };
                let and_more = if more { "+" } else { "" };
                let flt_tag = if self.trade_subtab <= 1
                    && self.trade_filter != super::trade_desk::TradeFilterKind::All
                {
                    format!(" Flt:{}", self.trade_filter.label())
                } else {
                    String::new()
                };
                let count_tag = match self.trade_subtab {
                    0 => format!(
                        "{}/{}{and_more}",
                        self.cursor_row
                            .saturating_add(1)
                            .min(self.shown_asks().len()),
                        self.shown_asks().len()
                    ),
                    1 => format!(
                        "{}/{}{and_more}",
                        self.cursor_row
                            .saturating_add(1)
                            .min(self.shown_bids().len()),
                        self.shown_bids().len()
                    ),
                    _ => {
                        let n = self.trade_row_count();
                        format!("{}/{}", self.cursor_row.saturating_add(1).min(n), n)
                    }
                };
                // On these two tabs their letters buy and sell, and an arrow leads to the other one.
                let (buy, sell) = match self.trade_subtab {
                    0 => ("Buy(b)", "Sell(l)"),
                    1 => ("Buy(h)", "Sell(s)"),
                    _ => ("Buy(b)", "Sell(s)"),
                };
                // The names get the room that a row does not need for its numbers.
                let name_room = inner_w.saturating_sub(69).min(20);
                lines.push(Line::from(vec![
                    Span::styled("<", Style::default().fg(Color::DarkGray)),
                    Span::styled(buy, buy_style),
                    Span::raw("|"),
                    Span::styled(sell, sell_style),
                    Span::raw("|"),
                    Span::styled("Hold(i)", hold_style),
                    Span::raw("|"),
                    Span::styled("Arb(a)", arb_style),
                    Span::styled("> ", Style::default().fg(Color::DarkGray)),
                    Span::styled(
                        format!(
                            "Qty[/]/M:{qty_word} [{count_tag}]{flt_tag} v:flt u:refuel r:ref{more_tag}"
                        ),
                        Style::default().fg(Color::Cyan),
                    ),
                ]));

                lines.extend(self.shop_lines(inner_w));

                let effective_need = self.effective_quest_trade_need();
                if let Some(ref need) = effective_need {
                    let side_tag = if need.wants_buy && need.wants_sell {
                        "BUY/SELL"
                    } else if need.wants_sell {
                        "SELL"
                    } else {
                        "BUY"
                    };
                    let readiness = self.stowage_readiness_for(need);
                    let is_ready = self.is_quest_loaded();
                    let hold_suffix = if let Some(ref r) = readiness {
                        if is_ready {
                            format!(" | {}/{} [READY]", r.current_qty, r.target_qty)
                        } else {
                            format!(" | {}/{}", r.current_qty, r.target_qty)
                        }
                    } else {
                        String::new()
                    };
                    let extra_suffix = if self.quest_trade_needs.len() > 1 {
                        let extras: Vec<String> = self
                            .quest_trade_needs
                            .iter()
                            .filter(|n| n.commodity_slug != need.commodity_slug)
                            .map(|n| {
                                let ok = self.stowage_readiness_for(n).is_some_and(|r| r.ready);
                                format!(
                                    "{} {}{}",
                                    n.target_quantity,
                                    n.commodity_slug.replace('_', " "),
                                    if ok { " [OK]" } else { "" }
                                )
                            })
                            .collect();
                        if extras.is_empty() {
                            String::new()
                        } else {
                            format!(" | +{}", extras.join(", "))
                        }
                    } else {
                        String::new()
                    };
                    let qline = format!(
                        "[QUEST] {side_tag} {} x {} (g:jump+qty){hold_suffix}{extra_suffix}{step_suffix}",
                        need.target_quantity,
                        need.commodity_slug.replace('_', " ")
                    );
                    let banner_col = if is_ready {
                        Color::Green
                    } else {
                        Color::Yellow
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&qline, inner_w),
                        Style::default().fg(banner_col).add_modifier(Modifier::BOLD),
                    )));
                    let unrecorded = self.purchase_unrecorded().map(str::to_owned);
                    for words in self.quest_in_the_way().into_iter().chain(unrecorded) {
                        let bold = Style::new().add_modifier(Modifier::BOLD);
                        let words = Span::styled(words, bold.fg(Color::LightYellow));
                        lines.extend(wrap_spans(&[words], inner_w).into_iter().map(Line::from));
                    }
                    if let Some(haul_dest) = self.quest_trade_ready_to_sail_dest() {
                        let pf = self.quest_departure();
                        let short = pf
                            .as_ref()
                            .is_some_and(|pf| !pf.propellant_ok || !pf.provisions_ok);
                        let top_up = if short { "Top up first | " } else { "" };
                        let haul_msg = format!(
                            "[HAUL] -> {} {} (d:Sail | {top_up}do not sell here)",
                            haul_dest.port_label,
                            pf.as_ref().map_or("", |pf| pf.passage.tag.as_str())
                        );
                        let style = departure_style(&haul_msg);
                        lines.push(Line::styled(truncate_str(&haul_msg, inner_w), style));
                        if let Some((slug, _, desk_name)) = self.origin_port_restock_desk()
                            && !self.asks.iter().any(|a| self.is_restock_ask(a))
                        {
                            let restock_msg =
                                format!("[RESTOCK] Buy {slug} at {desk_name} (Esc:walk)");
                            lines.push(Line::from(Span::styled(
                                truncate_str(&restock_msg, inner_w),
                                Style::default()
                                    .fg(Color::LightYellow)
                                    .add_modifier(Modifier::BOLD),
                            )));
                        }
                    } else if let Some(desk) = self.missing_listing_desk_hint(need) {
                        let desk_msg = format!("[DESK] Not listed here -> Try {desk} (Esc:walk)");
                        lines.push(Line::from(Span::styled(
                            truncate_str(&desk_msg, inner_w),
                            Style::default()
                                .fg(Color::LightYellow)
                                .add_modifier(Modifier::BOLD),
                        )));
                    }
                } else if let Some(refit) = self.quest_refit_hold_readiness() {
                    let (banner, col) = if refit.ready {
                        (
                            format!(
                                "[QUEST] [REFIT HOLD CLEAR] Ready -> c:Co-op Desk (+coop/refit prospector){step_suffix}"
                            ),
                            Color::Green,
                        )
                    } else {
                        let cargo_t = format!("{:.1}t", (refit.cargo_kg as f64) / 1000.0);
                        (
                            format!(
                                "[QUEST] [REFIT PREP] Empty hold: Cargo {cargo_t} (g:Bids | tank & stores OK){step_suffix}"
                            ),
                            Color::Yellow,
                        )
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&banner, inner_w),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    )));
                } else if let Some((slug, _, desk_name)) = self.origin_port_restock_desk() {
                    let context = if self.is_pre_mine_surface_expedition() {
                        "before surface expedition"
                    } else {
                        "before departure"
                    };
                    let banner = if self.asks.iter().any(|a| self.is_restock_ask(a)) {
                        format!("[RESTOCK] Buy {slug} {context} (g:Ask | {desk_name}){step_suffix}")
                    } else {
                        format!("[RESTOCK] Buy {slug} at {desk_name} (Esc:walk){step_suffix}")
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&banner, inner_w),
                        Style::default()
                            .fg(Color::LightYellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                } else if let Some((banner, col)) = self.format_quest_ready_banner(step_suffix) {
                    lines.push(Line::from(Span::styled(
                        truncate_str(&banner, inner_w),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    )));
                }
                if (self.effective_quest_trade_need().is_some()
                    || self.quest_refit_hold_readiness().is_some()
                    || self.origin_port_restock_desk().is_some())
                    && let Some(ref sec) = self.secondary_quest_ready_turn_in
                    && sec.can_finish_now
                    && !sec.finish_cmd.is_empty()
                {
                    let sec_line = format!(
                        "[? READY HERE] {} -> f:Turn In to {} (+quest/finish)",
                        sec.quest_title, sec.turn_in_name
                    );
                    lines.push(Line::from(Span::styled(
                        truncate_str(&sec_line, inner_w),
                        Style::default()
                            .fg(Color::Green)
                            .add_modifier(Modifier::BOLD),
                    )));
                }

                lines.extend(self.trade_note.clone());
                let list_rows = main_budget.saturating_sub(lines.len()).max(1);
                if self.trade_subtab == 0 {
                    if self.shown_asks().is_empty() {
                        if self.trade_note.is_none() {
                            lines.push(Line::from(Span::styled(
                                self.empty_board(),
                                Style::default().fg(Color::DarkGray),
                            )));
                        }
                    } else {
                        for idx in
                            visible_window(self.shown_asks().len(), self.cursor_row, list_rows)
                        {
                            if let Some(ask) = self.asks.get(idx) {
                                let sel = idx == self.cursor_row;
                                let q_match = effective_need.as_ref().is_some_and(|n| {
                                    n.matches_listing(&ask.good_id, &ask.good_name, false)
                                });
                                let restock_ask = !q_match && self.is_restock_ask(ask);
                                let highlighted = q_match || restock_ask;
                                let fit_opt = self.max_fit_for_ask(ask);
                                let stock = ask.quantity.unwrap_or(0);
                                let want_q = {
                                    let p = self.active_trade_qty_setting();
                                    if ask.sold_whole {
                                        stock
                                    } else if p == 0 {
                                        1
                                    } else {
                                        p
                                    }
                                };
                                let why_not = self.purchase_of(ask, want_q).block();
                                let fit_text = if let Some(base) = fit_opt {
                                    format!("fit:{base}")
                                } else {
                                    "fit:--".to_string()
                                };
                                let why_text = why_not
                                    .as_ref()
                                    .map_or(String::new(), |why| format!(" {why}"));
                                let held_qty = self
                                    .cargo_lots
                                    .iter()
                                    .filter(|c| c.good_id == ask.good_id)
                                    .map(|c| c.quantity)
                                    .sum::<i64>();
                                let owned_tag = if held_qty > 0 {
                                    format!(" own:{held_qty}")
                                } else {
                                    String::new()
                                };
                                let mark = if sel { "> " } else { "  " };
                                let qtag = if restock_ask {
                                    "[RESTOCK] "
                                } else if q_match {
                                    "[Q] "
                                } else {
                                    ""
                                };
                                let dim_by_filter = match self.trade_filter {
                                    super::trade_desk::TradeFilterKind::All => false,
                                    super::trade_desk::TradeFilterKind::InHold => held_qty <= 0,
                                    super::trade_desk::TradeFilterKind::Profitable => {
                                        why_not.is_some() || fit_opt == Some(0)
                                    }
                                };
                                let st = if sel && highlighted {
                                    Style::default()
                                        .fg(Color::Yellow)
                                        .add_modifier(Modifier::BOLD)
                                } else if sel {
                                    Style::default()
                                        .fg(Color::White)
                                        .add_modifier(Modifier::BOLD)
                                } else if dim_by_filter {
                                    Style::default().fg(Color::DarkGray)
                                } else if highlighted {
                                    Style::default().fg(Color::Yellow)
                                } else {
                                    Style::default().fg(Color::Gray)
                                };
                                let whole_tag = if ask.sold_whole { "sold whole " } else { "" };
                                let name_w = (16 + name_room).saturating_sub(qtag.len()).max(16);
                                let row = format!(
                                    "{mark}{qtag}#{:<4} {:<name_w$} {:>5} {:>10} {whole_tag}{fit_text}{owned_tag}{why_text}{}",
                                    ask.listing_id,
                                    truncate_str(&ask.good_name, name_w),
                                    or_dashes(ask.quantity, |n| n.to_string()),
                                    or_dashes(ask.unit_price_minor, format_credits),
                                    self.shop_of_row(ask.shop.as_deref())
                                );
                                lines.push(Line::from(Span::styled(
                                    truncate_str(&row, inner_w),
                                    st,
                                )));
                            }
                        }
                    }
                } else if self.trade_subtab == 1 {
                    if self.shown_bids().is_empty() {
                        if self.trade_note.is_none() {
                            lines.push(Line::from(Span::styled(
                                self.empty_board(),
                                Style::default().fg(Color::DarkGray),
                            )));
                        }
                    } else {
                        for idx in
                            visible_window(self.shown_bids().len(), self.cursor_row, list_rows)
                        {
                            if let Some(bid) = self.bids.get(idx) {
                                let sel = idx == self.cursor_row;
                                let q_match = effective_need.as_ref().is_some_and(|n| {
                                    n.matches_listing(&bid.good_id, &bid.good_name, true)
                                });
                                let refit_clear = !q_match && self.is_refit_clear_bid(bid);
                                let highlighted = q_match || refit_clear;
                                let held_qty = if self.stowage_loaded {
                                    self.cargo_lots
                                        .iter()
                                        .filter(|c| c.good_id == bid.good_id)
                                        .map(|c| c.quantity)
                                        .sum::<i64>()
                                } else {
                                    0
                                };
                                let hold_text = if self.stowage_loaded {
                                    held_qty.to_string()
                                } else {
                                    "--".to_string()
                                };
                                let wanted = bid.quantity_wanted.unwrap_or(0);
                                let sell_preview_qty = {
                                    let p = self.active_trade_qty_setting();
                                    let base = if p == 0 {
                                        super::trade_desk::clamp_max_sell_qty(wanted, held_qty)
                                    } else {
                                        p.min(wanted)
                                    };
                                    base.max(1)
                                };
                                let held_item = self.stowage_detail_for_good(&bid.good_id);
                                let pl = bid.unit_price_minor.and_then(|price| {
                                    super::trade_desk::evaluate_bid_profit_loss(
                                        price,
                                        sell_preview_qty,
                                        held_item,
                                    )
                                });
                                let pl_suffix = match (&pl, held_item) {
                                    _ if bid.funded == Some(false) => " (unfunded)".to_string(),
                                    _ if bid.unit_price_minor.is_none() => String::new(),
                                    (Some(p), _) => format!(" [{}]", p.badge_text),
                                    (None, Some(_)) => " [Cost unknown]".to_string(),
                                    (None, None) => String::new(),
                                };
                                let dim_by_filter = match self.trade_filter {
                                    super::trade_desk::TradeFilterKind::All => false,
                                    super::trade_desk::TradeFilterKind::InHold => held_qty <= 0,
                                    super::trade_desk::TradeFilterKind::Profitable => {
                                        held_qty <= 0
                                            || !pl.as_ref().is_some_and(|p| p.is_profitable)
                                    }
                                };
                                let mark = if sel { "> " } else { "  " };
                                let qtag = if refit_clear {
                                    "[CLEAR] "
                                } else if q_match {
                                    "[Q] "
                                } else {
                                    ""
                                };
                                let st = if sel && highlighted {
                                    Style::default()
                                        .fg(Color::Yellow)
                                        .add_modifier(Modifier::BOLD)
                                } else if sel {
                                    Style::default()
                                        .fg(Color::White)
                                        .add_modifier(Modifier::BOLD)
                                } else if dim_by_filter {
                                    Style::default().fg(Color::DarkGray)
                                } else if highlighted {
                                    Style::default().fg(Color::Yellow)
                                } else if pl.as_ref().is_some_and(|p| p.is_profitable) {
                                    Style::default().fg(Color::Green)
                                } else if pl.as_ref().is_some_and(|p| p.is_loss) {
                                    Style::default().fg(Color::LightRed)
                                } else {
                                    Style::default().fg(Color::Gray)
                                };
                                let name_w = (14 + name_room).saturating_sub(qtag.len()).max(14);
                                let row = format!(
                                    "{mark}{qtag}#{:<4} {:<name_w$} {:>5} {:>9} hold:{hold_text}{pl_suffix}{}",
                                    bid.listing_id,
                                    truncate_str(&bid.good_name, name_w),
                                    or_dashes(bid.quantity_wanted, |n| n.to_string()),
                                    or_dashes(bid.unit_price_minor, format_credits),
                                    self.shop_of_row(bid.shop.as_deref())
                                );
                                lines.push(Line::from(Span::styled(
                                    truncate_str(&row, inner_w),
                                    st,
                                )));
                            }
                        }
                    }
                } else if self.trade_subtab == 2 {
                    // Wave C & H: Cargo Hold & Port Locker Transfer Pane
                    let tonnes =
                        |kg: Option<i64>| or_dashes(kg, |kg| format!("{:.1}", kg as f64 / 1000.0));
                    let lk_hdr = match &self.locker {
                        Some(lk) if lk.open => {
                            let arr = if lk.arrears_minor == Some(0) {
                                String::new()
                            } else {
                                format!(" Arrears:{}", lk.arrears_text)
                            };
                            format!(
                                "Locker Open ({}/{}t · {}/d{arr})",
                                tonnes(lk.mass_kg),
                                tonnes(lk.mass_limit_kg),
                                lk.rate_text
                            )
                        }
                        Some(_) => "Locker Closed (o: +locker/open)".to_string(),
                        None if self.trade_note.is_some() => "Locker --".to_string(),
                        None if self.current_venue.is_some() => {
                            super::trade_desk::LOCKER_UNREAD.to_string()
                        }
                        None => "No port locker here (o: +locker/open)".to_string(),
                    };
                    let stays_aboard = self.hold_stays_aboard.as_ref();
                    let stays_aboard = stays_aboard.filter(|_| !self.locker_pane_right);
                    let lock_badge = if self.hold_charter_locked && stays_aboard.is_none() {
                        " [Charter Locked]"
                    } else {
                        ""
                    };
                    let (pane_lbl, enter) = if self.locker_pane_right {
                        ("Pane: Port Locker -> Hold", "move")
                    } else if stays_aboard.is_some() {
                        ("Pane: Ship Hold", "sell")
                    } else {
                        ("Pane: Ship Hold -> Locker", "move")
                    };
                    let lk_hdr = if stays_aboard.is_some() && !lk_hdr.starts_with("Locker Open") {
                        "h/l: Port Locker".to_owned()
                    } else {
                        lk_hdr
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!(
                                "{pane_lbl}{lock_badge} | Cat(c):{} | h/l:pane Enter:{enter} | {lk_hdr}",
                                self.inv_category.label()
                            ),
                            inner_w,
                        ),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                    if let Some(why) = stays_aboard {
                        let why = Span::styled(why.clone(), Color::LightYellow);
                        lines.extend(wrap_spans(&[why], inner_w).into_iter().map(Line::from));
                    }
                    let inv_rows = main_budget.saturating_sub(lines.len()).max(1);
                    let hold_w = 18 + name_room;
                    let locker_w = 16 + name_room;
                    if !self.locker_pane_right {
                        let items = self.filtered_hold_items();
                        if items.is_empty() {
                            if self.trade_note.is_none() {
                                lines.push(Line::from(Span::styled(
                                    "No matching ship hold items (press c to change category).",
                                    Style::default().fg(Color::DarkGray),
                                )));
                            }
                        } else {
                            let cur = self.cursor_row.min(items.len() - 1);
                            for idx in visible_window(items.len(), cur, inv_rows) {
                                if let Some((item, is_sup)) = items.get(idx) {
                                    let sel = idx == cur;
                                    let mark = if sel { "> " } else { "  " };
                                    let cost = match (item.unit_cost_minor(), &item.avg_cost_text) {
                                        (None, _) => " cost unknown".to_string(),
                                        (Some(0), _) => " mined".to_string(),
                                        (Some(_), Some(t)) => format!(" avg:{t}"),
                                        (Some(_), None) => String::new(),
                                    };
                                    let sells =
                                        item.bid_here.as_ref().map_or(String::new(), |bid| {
                                            format!(
                                                "  {} (s:sell)",
                                                sells_here(&bid.price_text, &item.unit)
                                            )
                                        });
                                    let tag = if *is_sup { "[Sup] " } else { "" };
                                    let st = if sel {
                                        Style::default()
                                            .fg(Color::White)
                                            .add_modifier(Modifier::BOLD)
                                    } else if *is_sup {
                                        Style::default().fg(Color::Cyan)
                                    } else {
                                        Style::default().fg(Color::Gray)
                                    };
                                    let row = format!(
                                        "{mark}{tag}{:<hold_w$} {:>6} ({}t){cost}{sells}",
                                        truncate_str(&item.label, hold_w),
                                        amount(item.qty, &item.unit),
                                        tonnes(item.total_mass_kg)
                                    );
                                    lines.push(Line::from(Span::styled(
                                        truncate_str(&row, inner_w),
                                        st,
                                    )));
                                }
                            }
                        }
                    } else if let Some(ref lk) = self.locker
                        && !lk.items.is_empty()
                    {
                        let cur = self.cursor_row.min(lk.items.len() - 1);
                        for idx in visible_window(lk.items.len(), cur, inv_rows) {
                            if let Some(item) = lk.items.get(idx) {
                                let sel = idx == cur;
                                let mark = if sel { "> " } else { "  " };
                                let st = if sel {
                                    Style::default()
                                        .fg(Color::Green)
                                        .add_modifier(Modifier::BOLD)
                                } else {
                                    Style::default().fg(Color::Gray)
                                };
                                let row = format!(
                                    "{mark}[Locker] {:<locker_w$} {:>6} ({}t) <- Enter:load",
                                    truncate_str(&item.label, locker_w),
                                    amount(item.qty, &item.unit),
                                    tonnes(item.total_mass_kg)
                                );
                                lines.push(Line::from(Span::styled(
                                    truncate_str(&row, inner_w),
                                    st,
                                )));
                            }
                        }
                    } else if self.trade_note.is_none() {
                        // The header is cut at 120 columns, so an unread locker says so here too.
                        let empty = if self.locker.is_none() && self.current_venue.is_some() {
                            super::trade_desk::LOCKER_UNREAD
                        } else {
                            "Port locker is empty or closed (h/l: Ship Hold | o: +locker/open)."
                        };
                        lines.push(Line::from(Span::styled(
                            empty,
                            Style::default().fg(Color::DarkGray),
                        )));
                    }
                } else {
                    // Wave G & I: Daily Bulletin Arbitrage Planner
                    let age = self.bulletins.as_ref().and_then(|b| b.age_ic_hours);
                    let age = or_dashes(age, |hours| hours.to_string());
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!(
                                "Daily Bulletin Arbitrage ({age}h old) — Enter: queue the buy order"
                            ),
                            inner_w,
                        ),
                        Style::default()
                            .fg(Color::Magenta)
                            .add_modifier(Modifier::BOLD),
                    )));
                    let opps = self.current_arbitrage_opps();
                    let arb_rows = main_budget.saturating_sub(lines.len()).max(1);
                    if opps.is_empty() {
                        if self.trade_note.is_none() {
                            lines.push(Line::from(Span::styled(
                                "No profitable buy-here -> sell-remote spreads in today's bulletin.",
                                Style::default().fg(Color::DarkGray),
                            )));
                        }
                    } else {
                        let cur = self.cursor_row.min(opps.len() - 1);
                        for idx in visible_window(opps.len(), cur, arb_rows) {
                            if let Some(opp) = opps.get(idx) {
                                let sel = idx == cur;
                                let mark = if sel { "> " } else { "  " };
                                let st = if sel {
                                    Style::default()
                                        .fg(Color::Green)
                                        .add_modifier(Modifier::BOLD)
                                } else {
                                    Style::default().fg(Color::Gray)
                                };
                                let (good, _, _) = self.lookup_goods_meta(&opp.good);
                                let (good_w, port_w) = (14 + name_room / 2, 14 + name_room / 2);
                                let row = format!(
                                    "{mark}{:<good_w$} -> {:<port_w$} +{} (+{}%) est:{}",
                                    truncate_str(&good, good_w),
                                    truncate_str(&opp.sell_port_name, port_w),
                                    super::trade_desk::format_minor_credits(opp.spread_minor),
                                    opp.spread_pct,
                                    super::trade_desk::format_minor_credits(opp.est_profit_minor),
                                );
                                lines.push(Line::from(Span::styled(
                                    truncate_str(&row, inner_w),
                                    st,
                                )));
                            }
                        }
                    }
                }
            }
            PortDrawerKind::Jobs => {
                let recover_rig = self.quest_mining_ore_stowed() == Some(false);
                let can_finish_here = self
                    .effective_ready_turn_in()
                    .is_some_and(|(r, _)| r.can_finish_now && !r.finish_cmd.is_empty());
                let quest_jobs: Option<RowDoes> = if (recover_rig || can_finish_here)
                    && let Some((ready_txt, ready_col)) =
                        self.format_quest_ready_banner(step_suffix)
                {
                    lines.push(Line::from(Span::styled(
                        truncate_str(&ready_txt, inner_w),
                        Style::default().fg(ready_col).add_modifier(Modifier::BOLD),
                    )));
                    None
                } else if self.quest_mining_status.is_some() {
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!(
                                "[QUEST] Surface Surveys (f: Survey Commissions){step_suffix}"
                            ),
                            inner_w,
                        ),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                    Some(SURVEYS)
                } else if let Some(ref dest) = self.quest_dest_port {
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!(
                                "[QUEST] Corridor Haul -> {} (f: Haulage Contracts){step_suffix}",
                                dest.port_label
                            ),
                            inner_w,
                        ),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                    Some(HAULAGE)
                } else if let Some((ready_txt, ready_col)) =
                    self.format_quest_ready_banner(step_suffix)
                {
                    lines.push(Line::from(Span::styled(
                        truncate_str(&ready_txt, inner_w),
                        Style::default().fg(ready_col).add_modifier(Modifier::BOLD),
                    )));
                    None
                } else if self.quest_tour_mastered {
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!(
                                "[★ CORRIDOR CAPTAIN {}] Tour Complete — f: Haulage Contracts | s: Survey Commissions",
                                tour_step(GUIDED_TOUR_KEYS.len())
                            ),
                            inner_w,
                        ),
                        Style::default()
                            .fg(Color::Green)
                            .add_modifier(Modifier::BOLD),
                    )));
                    Some(HAULAGE)
                } else {
                    None
                };
                lines.push(Line::from(Span::styled(
                    truncate_str("Jobs & Crew — Up/Dn Enter:open  o:+locker/open", inner_w),
                    Style::default().fg(Color::Cyan),
                )));
                let list_rows = main_budget.saturating_sub(lines.len()).max(1);
                let cur = self.cursor_row.min(JOB_ROWS.len() - 1);
                let label_w = label_width(&JOB_ROWS);
                for idx in visible_window(JOB_ROWS.len(), cur, list_rows) {
                    if let Some(&(label, does)) = JOB_ROWS.get(idx) {
                        let sel = idx == cur;
                        let is_quest_row = quest_jobs == Some(does);
                        let mark = if sel { "> " } else { "  " };
                        let tag = if is_quest_row { "[Q] " } else { "" };
                        let st = if sel {
                            Style::default()
                                .fg(Color::Green)
                                .add_modifier(Modifier::BOLD)
                        } else if is_quest_row {
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD)
                        } else {
                            Style::default().fg(Color::Gray)
                        };
                        let disp = format!("{tag}{label}");
                        let row = format!("{mark}{disp:<label_w$} ({})", does.text());
                        lines.push(Line::from(Span::styled(truncate_str(&row, inner_w), st)));
                    }
                }
            }
            PortDrawerKind::Industry => {
                if let Some(ref act) = self.quest_coop_action
                    && act.command.starts_with("+coop/refit")
                {
                    let refit_opt = self.quest_refit_hold_readiness();
                    let (banner, banner_col) = match refit_opt {
                        Some(ref r) if !r.ready => (
                            format!(
                                "[CLEAR HOLD FIRST] Empty cargo before refit (press p: Exchange SELL){step_suffix}"
                            ),
                            Color::LightYellow,
                        ),
                        Some(_) => (
                            format!(
                                "[READY TO REFIT] Refit Dray-P Prospector (press p: +coop/refit prospector){step_suffix}"
                            ),
                            Color::Green,
                        ),
                        None => (
                            format!(
                                "[QUEST] Refit Dray-P Prospector (press p: +coop/refit prospector){step_suffix}"
                            ),
                            Color::Yellow,
                        ),
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&banner, inner_w),
                        Style::default().fg(banner_col).add_modifier(Modifier::BOLD),
                    )));
                    if let Some(refit) = refit_opt {
                        let (msg, col) = if refit.ready {
                            (
                                format!(
                                    "[READY] Hold empty | Stores {}d OK | Tank {}t OK",
                                    refit.provisions_days, refit.propellant_tonnes
                                ),
                                Color::Green,
                            )
                        } else {
                            let cargo_txt = format!("{}t", (refit.cargo_kg + 999) / 1000);
                            (
                                format!(
                                    "[CLEAR HOLD] Cargo: {cargo_txt} (Stores {}d & Tank {}t OK)",
                                    refit.provisions_days, refit.propellant_tonnes
                                ),
                                Color::LightYellow,
                            )
                        };
                        lines.push(Line::from(Span::styled(
                            truncate_str(&msg, inner_w),
                            Style::default().fg(col).add_modifier(Modifier::BOLD),
                        )));
                    }
                } else if let Some((banner, col)) = self.format_quest_ready_banner(step_suffix) {
                    lines.push(Line::from(Span::styled(
                        truncate_str(&banner, inner_w),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    )));
                }
                let quest_hist_need = self.effective_quest_trade_need();
                if let Some(ref need) = quest_hist_need {
                    let lbl = need.commodity_slug.replace('_', " ").to_ascii_uppercase();
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!(
                                "[QUEST] 24w Trend: {lbl} (h: {}){step_suffix}",
                                ExchangeTab::History.label()
                            ),
                            inner_w,
                        ),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                }
                lines.push(Line::from(Span::styled(
                    truncate_str(
                        "Works, Yard & 24wk — Up/Dn Enter:run  m:My Listings",
                        inner_w,
                    ),
                    Style::default().fg(Color::Cyan),
                )));
                let list_rows = main_budget.saturating_sub(lines.len()).max(1);
                let cur = self.cursor_row.min(WORKS_ROWS.len() - 1);
                let label_w = label_width(&WORKS_ROWS);
                for idx in visible_window(WORKS_ROWS.len(), cur, list_rows) {
                    if let Some(&(label, does)) = WORKS_ROWS.get(idx) {
                        let sel = idx == cur;
                        let is_quest_row = quest_hist_need.as_ref().is_some_and(|need| {
                            matches!(does, RowDoes::List(_, Some(good)) if need.commodity_slug == good)
                        });
                        let mark = if sel { "> " } else { "  " };
                        let st = if sel {
                            Style::default()
                                .fg(Color::Green)
                                .add_modifier(Modifier::BOLD)
                        } else if is_quest_row {
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD)
                        } else {
                            Style::default().fg(Color::Gray)
                        };
                        let disp = if is_quest_row {
                            format!("[Q] {label}")
                        } else {
                            label.to_string()
                        };
                        let row = format!("{mark}{disp:<label_w$} ({})", does.text());
                        lines.push(Line::from(Span::styled(truncate_str(&row, inner_w), st)));
                    }
                }
            }
            PortDrawerKind::Sailing => {
                let mode_lbl = if self.queue_depart {
                    "Depart (+ship/order)"
                } else {
                    "Dry-Run (+ship/plan)"
                };
                lines.push(Line::from(Span::styled(
                    truncate_str(&format!("Mode: {mode_lbl} (r toggle)  Enter:run"), inner_w),
                    Style::default().fg(Color::Cyan),
                )));
                lines.push(Line::from(Span::styled(
                    truncate_str(
                        "u:+ship/undock  d:+helm/dock  o:steps  p/P:pause/res  x:clear  w:refuel",
                        inner_w,
                    ),
                    Style::default().fg(Color::DarkGray),
                )));
                if self.aboard_ship {
                    let transit = self.living_bridge_transit_banner(Instant::now());
                    lines.push(Line::from(Span::styled(
                        truncate_str(&transit, inner_w),
                        Style::default()
                            .fg(Color::LightCyan)
                            .add_modifier(Modifier::BOLD),
                    )));
                }
                lines.extend(self.filed.notes.iter().cloned());
                let legs_at = lines.len();
                lines.extend(self.filed.lines(inner_w));
                let ore_stowed = self.quest_mining_ore_stowed();
                let push_preflight = |lines: &mut Vec<Line<'static>>| {
                    if let Some(pf) = self.quest_departure() {
                        let quest = self.sailing_quest_target_code().unwrap_or("ceres");
                        if self.sail_to().is_none_or(|port| port.venue != quest) {
                            let name = port_label(quest).unwrap_or(quest);
                            let line = self.departure_to(quest, name);
                            let style = departure_style(&line);
                            lines.push(Line::styled(truncate_str(&line, inner_w), style));
                        }
                        if !pf.stocked {
                            let restock_line = if !pf.cargo_ok && !pf.cargo_needs_buy {
                                Some(format!(
                                    "[ORE] Stow/mine {} ({} | +chart/ground)",
                                    pf.cargo_label,
                                    recover_rig_command(self.rig_out)
                                ))
                            } else if self.settled_pad {
                                Some(
                                    "[SURFACE PAD] No market here — return to station port to restock"
                                        .into(),
                                )
                            } else if self.aboard_ship && self.docked {
                                if let Some((slug, _, desk_name)) = self.origin_port_restock_desk()
                                {
                                    Some(format!(
                                        "[RESTOCK] Step ashore (l:+ship/leave) -> {slug} at {desk_name}"
                                    ))
                                } else if !pf.cargo_ok {
                                    Some(format!(
                                        "[RESTOCK] Step ashore (l:+ship/leave) -> buy {}",
                                        pf.cargo_label
                                    ))
                                } else {
                                    Some("[RESTOCK] Step ashore (l:+ship/leave) to restock".into())
                                }
                            } else if let Some((slug, _, desk_name)) =
                                self.origin_port_restock_desk()
                            {
                                Some(format!("[RESTOCK] Buy {slug} at {desk_name} (b:Exchange)"))
                            } else if !pf.cargo_ok {
                                Some(format!(
                                    "[RESTOCK] Buy {} before undocking (b:Exchange)",
                                    pf.cargo_label
                                ))
                            } else {
                                None
                            };
                            if let Some(rl) = restock_line {
                                lines.push(Line::from(Span::styled(
                                    truncate_str(&rl, inner_w),
                                    Style::default()
                                        .fg(Color::LightYellow)
                                        .add_modifier(Modifier::BOLD),
                                )));
                            }
                        }
                    }
                };
                if ore_stowed == Some(false)
                    && let Some(ref qm) = self.quest_mining_status
                {
                    let ore = qm.target_ore_slug.replace('_', " ");
                    let qline = format!(
                        "[RECOVER RIG FIRST] Stow mined {ore} before return! (v:{}){step_suffix}",
                        recover_rig_command(self.rig_out)
                    );
                    lines.push(Line::from(Span::styled(
                        truncate_str(&qline, inner_w),
                        Style::default()
                            .fg(Color::LightRed)
                            .add_modifier(Modifier::BOLD),
                    )));
                } else if let Some(ref hint) = self.quest_dest_port {
                    if self.quest_arrived_at_destination() {
                        if self.aboard_ship {
                            let msg = format!(
                                "[QUEST ARRIVED] Docked at {} -> l:Step Ashore (+ship/leave){step_suffix}",
                                hint.port_label
                            );
                            lines.push(Line::from(Span::styled(
                                truncate_str(&msg, inner_w),
                                Style::default()
                                    .fg(Color::Green)
                                    .add_modifier(Modifier::BOLD),
                            )));
                        } else if let Some((banner, col)) =
                            self.format_quest_ready_banner(step_suffix)
                        {
                            lines.push(Line::from(Span::styled(
                                truncate_str(&banner, inner_w),
                                Style::default().fg(col).add_modifier(Modifier::BOLD),
                            )));
                        } else if let Some(need) = self.effective_quest_trade_need() {
                            let verb = if need.wants_sell { "Sell" } else { "Buy" };
                            let msg = format!(
                                "[QUEST ARRIVED] At {} -> b:Exchange ({verb} {} x {}){step_suffix}",
                                hint.port_label,
                                need.target_quantity,
                                need.commodity_slug.replace('_', " ")
                            );
                            lines.push(Line::from(Span::styled(
                                truncate_str(&msg, inner_w),
                                Style::default()
                                    .fg(Color::Green)
                                    .add_modifier(Modifier::BOLD),
                            )));
                        } else {
                            let msg = format!(
                                "[QUEST ARRIVED] At {} (Esc:walk){step_suffix}",
                                hint.port_label
                            );
                            lines.push(Line::from(Span::styled(
                                truncate_str(&msg, inner_w),
                                Style::default()
                                    .fg(Color::Green)
                                    .add_modifier(Modifier::BOLD),
                            )));
                        }
                    } else {
                        let (qline, qcol) = if ore_stowed == Some(true) {
                            (
                                format!(
                                    "[ORE HOLD READY] Return: {} (g:select){step_suffix}",
                                    hint.port_label
                                ),
                                Color::Green,
                            )
                        } else {
                            (
                                format!(
                                    "[QUEST] Dest: {} (g:select){step_suffix}",
                                    hint.port_label
                                ),
                                Color::Yellow,
                            )
                        };
                        lines.push(Line::from(Span::styled(
                            truncate_str(&qline, inner_w),
                            Style::default().fg(qcol).add_modifier(Modifier::BOLD),
                        )));
                        push_preflight(&mut lines);
                    }
                } else if ore_stowed == Some(true) {
                    let qline =
                        format!("[ORE HOLD READY] Return: Ceres Freeport (g:select){step_suffix}");
                    lines.push(Line::from(Span::styled(
                        truncate_str(&qline, inner_w),
                        Style::default()
                            .fg(Color::Green)
                            .add_modifier(Modifier::BOLD),
                    )));
                    push_preflight(&mut lines);
                } else if let Some(ref qm) = self.quest_mining_status
                    && !qm.mine_done
                {
                    let act = match self.pad_step() {
                        Some(step) => step.words(),
                        None => "c:+chart/ground".to_owned(),
                    };
                    let qline = format!(
                        "[QUEST] Surface Extraction: {} ({act}){step_suffix}",
                        qm.target_ore_slug.replace('_', " ")
                    );
                    lines.push(Line::from(Span::styled(
                        truncate_str(&qline, inner_w),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                    push_preflight(&mut lines);
                }
                let mut place_at = lines.len();
                lines.extend(self.departure_lines(inner_w));
                // The port that the keys act on keeps its row.
                let free = main_budget.saturating_sub(lines.len() + 1);
                let mut legs = self.filed.leg_lines(inner_w);
                let mut left_out = Vec::new();
                if legs.len() > free {
                    let more = legs.len() - free;
                    left_out.push(format!("Lines about passages with no room here: {more}"));
                    legs.truncate(free);
                }
                place_at += legs.len();
                lines.splice(legs_at..legs_at, legs);
                let ordered = self.sailing_ports();
                // The ports before and after the one that the keys act on keep their rows too.
                let free = main_budget.saturating_sub(lines.len() + ordered.len().min(3));
                let (place, is_whole) = self.place_lines(inner_w, free);
                lines.splice(place_at..place_at, place);
                if !is_whole {
                    left_out.push(format!("{tells_place}: about this port"));
                }
                if !left_out.is_empty() {
                    // On the edge of the drawer, where it takes no row.
                    let edge = Rect::new(inner.x, inner.bottom(), inner.width, 1);
                    let left_out = format!(" {} ", left_out.join(" · "));
                    frame.render_widget(Line::raw(left_out), edge);
                }
                let list_rows = main_budget.saturating_sub(lines.len()).max(1);
                let current = self.sail_to();
                let cur_pos = ordered
                    .iter()
                    .position(|port| Some(port) == current.as_ref());
                let cur_pos = cur_pos.unwrap_or(0);
                let quest_target_code = self.sailing_quest_target_code().map(str::to_string);
                for pos in visible_window(ordered.len(), cur_pos, list_rows) {
                    let Destination {
                        venue: code,
                        name,
                        is_site,
                        about,
                    } = &ordered[pos];
                    let desc = match (self.clears_for(code), about, *is_site) {
                        (false, ..) => "a later leg",
                        (_, Some(place), _) => &place.kind,
                        (_, None, true) => "mining site",
                        _ => "port",
                    };
                    let sel = pos == cur_pos;
                    let q_match = quest_target_code
                        .as_deref()
                        .is_some_and(|t| t.eq_ignore_ascii_case(code));
                    let is_here = self
                        .current_venue
                        .as_deref()
                        .is_some_and(|v| v.eq_ignore_ascii_case(code));
                    let mark = if sel { "> " } else { "  " };
                    let qtag = if q_match { "[Q] " } else { "" };
                    let here_tag = if is_here { " [HERE]" } else { "" };
                    let st = if sel && q_match {
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD)
                    } else if sel {
                        Style::default()
                            .fg(Color::Green)
                            .add_modifier(Modifier::BOLD)
                    } else if q_match {
                        Style::default().fg(Color::Yellow)
                    } else if is_here {
                        Style::default().fg(Color::Cyan)
                    } else {
                        Style::default().fg(Color::Gray)
                    };
                    let row = format!("{mark}{qtag}{name:<19} {desc}{here_tag}");
                    lines.push(Line::from(Span::styled(truncate_str(&row, inner_w), st)));
                }
            }
            PortDrawerKind::Coop => {
                if let Some(ref act) = self.quest_coop_action {
                    let refit_opt = self.quest_refit_hold_readiness();
                    let (banner, banner_col) = if act.command.starts_with("+coop/refit") {
                        match refit_opt {
                            Some(ref r) if !r.ready => (
                                format!(
                                    "[CLEAR HOLD FIRST] Empty cargo/stores before refit (press p: Exchange SELL){step_suffix}"
                                ),
                                Color::LightYellow,
                            ),
                            Some(_) => (
                                format!(
                                    "[READY TO REFIT] Refit Dray-P Prospector (press p: +coop/refit prospector){step_suffix}"
                                ),
                                Color::Green,
                            ),
                            None => (
                                format!(
                                    "[QUEST] Refit Dray-P Prospector (press p: +coop/refit prospector){step_suffix}"
                                ),
                                Color::Yellow,
                            ),
                        }
                    } else {
                        (
                            format!(
                                "[QUEST] Enroll Charter Hull (press Enter twice: +coop/enroll){step_suffix}"
                            ),
                            Color::Yellow,
                        )
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&banner, inner_w),
                        Style::default().fg(banner_col).add_modifier(Modifier::BOLD),
                    )));
                    if let Some(refit) = refit_opt {
                        let (msg, col) = if refit.ready {
                            (
                                format!(
                                    "[READY] Hold empty | Stores {}d OK | Tank {}t OK",
                                    refit.provisions_days, refit.propellant_tonnes
                                ),
                                Color::Green,
                            )
                        } else {
                            let cargo_txt = format!("{}t", (refit.cargo_kg + 999) / 1000);
                            (
                                format!(
                                    "[CLEAR HOLD] Cargo: {cargo_txt} (Stores {}d & Tank {}t OK)",
                                    refit.provisions_days, refit.propellant_tonnes
                                ),
                                Color::LightYellow,
                            )
                        };
                        lines.push(Line::from(Span::styled(
                            truncate_str(&msg, inner_w),
                            Style::default().fg(col).add_modifier(Modifier::BOLD),
                        )));
                    }
                } else if let Some((banner, col)) = self.format_quest_ready_banner(step_suffix) {
                    lines.push(Line::from(Span::styled(
                        truncate_str(&banner, inner_w),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    )));
                }
                lines = self.coop_lines(lines, inner_w, main_budget);
            }
            PortDrawerKind::Sim if self.matches.open => {
                lines.extend(self.matches.lines(self.cursor_row, inner_w, main_budget));
            }
            PortDrawerKind::Sim => {
                let sim_hdr = if let Some(ref sim) = self.simulator {
                    if sim.is_ship_sim {
                        let rig = sim.rig_name.as_deref().unwrap_or("Engineering Sim Rig");
                        let hull = sim.hull_name.as_deref().unwrap_or("Hull");
                        let lag = if sim.relay_delay_s > 0 {
                            format!("~{}s lag · async", sim.relay_delay_s)
                        } else {
                            "0s LAN".to_string()
                        };
                        format!(
                            "{rig} — {hull} ({} pods · {}v{} AI · {lag})",
                            sim.max_pods, sim.max_ai_per_side, sim.max_ai_per_side
                        )
                    } else {
                        let team = sim.my_team.as_deref().unwrap_or("none");
                        let unit = sim.my_unit.as_deref().unwrap_or("-");
                        format!(
                            "Sim [{} / {}] team:{team} unit:{unit} ({} slots)",
                            sim.arena,
                            sim.match_state,
                            sim.slots.len()
                        )
                    }
                } else {
                    "Simulator Pod Bay — select drill or match action and press Enter:".to_string()
                };
                lines.push(Line::from(Span::styled(
                    truncate_str(&sim_hdr, inner_w),
                    Style::default()
                        .fg(Color::Cyan)
                        .add_modifier(Modifier::BOLD),
                )));
                if let Some(ref sim) = self.simulator
                    && sim.is_ship_sim
                    && let Some(ref relay) = sim.relay_summary
                    && !relay.is_empty()
                {
                    lines.push(Line::from(Span::styled(
                        truncate_str(relay, inner_w),
                        Style::default().fg(Color::DarkGray),
                    )));
                }
                if let Some(ref sim) = self.simulator
                    && let Some(ref deb) = sim.last_debrief
                {
                    let total_s = deb.elapsed_ms / 1000;
                    let acc = deb
                        .hits
                        .saturating_mul(100)
                        .checked_div(deb.shots)
                        .map_or(0, |v| v.min(100));
                    let lag = if deb.relay_delay_s > 0 {
                        format!("+{}s", deb.relay_delay_s)
                    } else {
                        "LAN".to_string()
                    };
                    let head = if deb.is_new_pb {
                        let rk = deb.rank.map_or_else(String::new, |r| format!(" #{r}"));
                        let delta = deb
                            .previous_best_score
                            .filter(|&prev| deb.score > prev)
                            .map_or_else(String::new, |prev| format!(" (+{})", deb.score - prev));
                        format!("* NEW PB{rk}{delta} — {}", deb.drill_title)
                    } else {
                        format!(
                            "Last Drill ({}) — {}",
                            deb.outcome.to_ascii_uppercase(),
                            deb.drill_title
                        )
                    };
                    let next_hint = if deb.next_drill_id.is_empty() {
                        "[r:re-fly | s:share]".to_string()
                    } else {
                        format!("[r:re-fly | n:next {} | s:share]", deb.next_drill_id)
                    };
                    let medal_tag = deb
                        .medal
                        .as_deref()
                        .map_or_else(String::new, |m| format!(" [{m}]"));
                    let next_medal_gap = match (deb.next_medal.as_deref(), deb.next_medal_score) {
                        (Some(nm), Some(ns)) if ns > deb.score => {
                            format!(" (+{} to {nm})", ns - deb.score)
                        }
                        _ => String::new(),
                    };
                    let deb_pace = sim
                        .tournaments
                        .iter()
                        .find(|d| d.id.eq_ignore_ascii_case(&deb.drill_id))
                        .map(|d| {
                            format_sim_split_pace_delta(
                                i64::try_from(deb.elapsed_ms).unwrap_or(i64::MAX),
                                d.target_s,
                            )
                        })
                        .filter(|p| !p.is_empty())
                        .map_or_else(String::new, |p| format!(" ({p})"));
                    let deb_line = format!(
                        "{head}{medal_tag}: {} pts{next_medal_gap} · {:02}:{:02}{deb_pace} · {}k {}/{} ({acc}%) {}% hull · {} ({lag}) {next_hint}",
                        deb.score,
                        total_s / 60,
                        total_s % 60,
                        deb.kills,
                        deb.hits,
                        deb.shots,
                        deb.integrity_pct,
                        deb.digest,
                    );
                    let deb_style = if deb.is_new_pb {
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD)
                    } else {
                        Style::default().fg(Color::Green)
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&deb_line, inner_w),
                        deb_style,
                    )));
                }
                if let Some(ref sim) = self.simulator
                    && !sim.tournaments.is_empty()
                {
                    if let Some(career) = summarize_ship_sim_career(&sim.tournaments) {
                        let head = if career.all_ace {
                            "* All Ace Career"
                        } else {
                            "Career"
                        };
                        // A line of its own: at 120 columns the career line has no room for it.
                        if !sim.is_ship_sim {
                            lines.push(Line::from(truncate_str(SIM_DRILLS_ELSEWHERE, inner_w)));
                        }
                        let cta = if !sim.is_ship_sim || career.recommended_action_label.is_empty()
                        {
                            String::new()
                        } else {
                            format!(" · [c] {}", career.recommended_action_label)
                        };
                        let career_line = format!("{head}: {}{cta}", career.plain_summary_text);
                        let career_style = if career.all_ace {
                            Style::default()
                                .fg(Color::Cyan)
                                .add_modifier(Modifier::BOLD)
                        } else {
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD)
                        };
                        lines.push(Line::from(Span::styled(
                            truncate_str(&career_line, inner_w),
                            career_style,
                        )));
                    }
                    let filter = self.sim_tour_filter.min(sim.tournaments.len());
                    let active_hull = sim.hull_name.as_deref().unwrap_or("");
                    let scope = self.sim_tour_scope;
                    let scope_tag = scope.label();
                    if filter == 0 {
                        let mut chips: Vec<String> = Vec::new();
                        for d in &sim.tournaments {
                            let filtered = filter_tournament_rows(
                                &d.leaderboard,
                                scope,
                                active_hull,
                                d.my_best_rank,
                                d.my_best_score,
                            );
                            if scope == SimTournamentScope::MyBest
                                && d.my_best_score.is_none()
                                && filtered.is_empty()
                            {
                                continue;
                            }
                            let tag = d.id.to_ascii_uppercase();
                            let chip = if let Some(top) = filtered.first() {
                                format!("{tag}:{} {}", top.pilot_name, top.score)
                            } else if scope == SimTournamentScope::All {
                                format!("{tag}:open")
                            } else {
                                format!("{tag}:none")
                            };
                            chips.push(chip);
                        }
                        lines.push(Line::from(Span::styled(
                            truncate_str(
                                &format!(
                                    "Async [ALL | {scope_tag} | h/l drill · v scope]: {}",
                                    chips.join(" | ")
                                ),
                                inner_w,
                            ),
                            Style::default().fg(Color::Yellow),
                        )));
                    } else if let Some(drill) = sim.tournaments.get(filter - 1) {
                        let leader_score = drill.leaderboard.first().map(|r| r.score);
                        let gap = format_sim_leader_gap(drill.my_best_score, leader_score);
                        let gap_part = if gap.is_empty() {
                            String::new()
                        } else {
                            format!(" · {gap}")
                        };
                        let pb = match (drill.my_best_rank, drill.my_best_score) {
                            (Some(r), Some(s)) => format!(" · PB #{r} ({s}){gap_part}"),
                            _ => String::new(),
                        };
                        lines.push(Line::from(Span::styled(
                            truncate_str(
                                &format!(
                                    "Async [{} | {scope_tag} | h/l drill · v scope] PAR {:02}:{:02}{pb}",
                                    drill.title,
                                    drill.target_s / 60,
                                    drill.target_s % 60
                                ),
                                inner_w,
                            ),
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD),
                        )));
                        let filtered = filter_tournament_rows(
                            &drill.leaderboard,
                            scope,
                            active_hull,
                            drill.my_best_rank,
                            drill.my_best_score,
                        );
                        if filtered.is_empty() {
                            let msg = if scope == SimTournamentScope::All {
                                let launch = if sim.is_ship_sim {
                                    " — launch drill below!"
                                } else {
                                    "."
                                };
                                format!("  No verified runs yet{launch}")
                            } else {
                                format!(
                                    "  No verified runs matching {scope_tag} — press [v] to switch scope."
                                )
                            };
                            lines.push(Line::from(Span::styled(
                                truncate_str(&msg, inner_w),
                                Style::default().fg(Color::DarkGray),
                            )));
                        } else {
                            for row in filtered.into_iter().take(3) {
                                let secs = (row.elapsed_ms / 1_000).max(0);
                                let pace =
                                    format_sim_split_pace_delta(row.elapsed_ms, drill.target_s);
                                let pace_part = if pace.is_empty() {
                                    String::new()
                                } else {
                                    format!(" ({pace})")
                                };
                                let lag = if row.relay_delay_s > 0 {
                                    format!("+{}s", row.relay_delay_s)
                                } else {
                                    "LAN".to_string()
                                };
                                let medal_tag = match row.medal.as_deref() {
                                    Some(m) if !m.is_empty() && m != "None" => format!(" [{m}]"),
                                    _ => String::new(),
                                };
                                let entry = format!(
                                    "  #{} {} ({}) {}pts{medal_tag} {:02}:{:02}{pace_part} [{} {lag}]",
                                    row.rank,
                                    row.pilot_name,
                                    row.hull_name,
                                    row.score,
                                    secs / 60,
                                    secs % 60,
                                    row.digest
                                );
                                lines.push(Line::from(Span::styled(
                                    truncate_str(&entry, inner_w),
                                    Style::default().fg(Color::Gray),
                                )));
                            }
                        }
                    }
                }
                if let Some(ref sim) = self.simulator
                    && !sim.slots.is_empty()
                {
                    let summary: Vec<String> = sim
                        .slots
                        .iter()
                        .take(6)
                        .map(|s| {
                            let tag = s
                                .team
                                .chars()
                                .next()
                                .map_or('?', |c| c.to_ascii_uppercase());
                            let pilot = if s.pilot_name.is_empty() {
                                "open"
                            } else {
                                s.pilot_name.as_str()
                            };
                            let seated = if s.seated { "*" } else { "" };
                            if s.unit.is_empty() {
                                format!("[{tag}{} {pilot}{seated}]", s.index)
                            } else {
                                format!("[{tag}{} {pilot}/{}{seated}]", s.index, s.unit)
                            }
                        })
                        .collect();
                    lines.push(Line::from(Span::styled(
                        truncate_str(&format!("Roster: {}", summary.join(" ")), inner_w),
                        Style::default().fg(Color::DarkGray),
                    )));
                }
                let dossiers = super::ground_tactics::SIM_CHASSIS_DOSSIERS;
                let chassis = dossiers[self.sim_chassis_idx % dossiers.len()];
                let unit_label = self
                    .simulator
                    .as_ref()
                    .and_then(|s| s.my_unit.as_deref())
                    .filter(|s| !s.is_empty())
                    .unwrap_or(chassis.title);
                let is_ship_sim = self.simulator.as_ref().is_some_and(|s| s.is_ship_sim);
                let mode_str = if self.sim_mode_hold {
                    "Hold"
                } else {
                    "Skirmish"
                };
                let builder_line = if is_ship_sim {
                    format!(
                        "Setup: u:{unit_label} | m:{mode_str} | a:{}v{}",
                        self.sim_ai_count, self.sim_ai_count,
                    )
                } else {
                    let tiers = super::ground_tactics::SIM_AI_CLASS_TIERS;
                    let (_, tier_lbl) = tiers[self.sim_ai_class_idx % tiers.len()];
                    let profiles = super::ground_tactics::SIM_DOCTRINE_PROFILES;
                    let doc_lbl = profiles[self.sim_doctrine_idx % profiles.len()];
                    format!(
                        "Setup: u:{unit_label} | m:{mode_str} | a:{}v{} | d:{tier_lbl} | p:{doc_lbl}",
                        self.sim_ai_count, self.sim_ai_count,
                    )
                };
                lines.push(Line::from(Span::styled(
                    truncate_str(&builder_line, inner_w),
                    Style::default().fg(Color::LightCyan),
                )));
                let list_rows = main_budget.saturating_sub(lines.len()).max(1);
                let rows = self.sim_loadouts();
                let cur = self.cursor_row.min(rows.len() - 1);
                for idx in visible_window(rows.len(), cur, list_rows) {
                    if let Some(&(label, cmd)) = rows.get(idx) {
                        let sel = idx == cur;
                        let mark = if sel { "> " } else { "  " };
                        let st = if sel {
                            Style::default()
                                .fg(Color::Green)
                                .add_modifier(Modifier::BOLD)
                        } else {
                            Style::default().fg(Color::Gray)
                        };
                        let row = format!("{mark}{label:<28} ({cmd})");
                        lines.push(Line::from(Span::styled(truncate_str(&row, inner_w), st)));
                    }
                }
            }
            PortDrawerKind::Npc => {
                let speaker = if self.selected_npc_name.is_empty() {
                    "Room".to_string()
                } else {
                    let thinking_tag = if self.is_npc_thinking(&self.selected_npc_name) {
                        " [thinking…]"
                    } else {
                        ""
                    };
                    format!(
                        "{} (n: next | t: chat){thinking_tag}",
                        self.selected_npc_name
                    )
                };
                lines.push(Line::from(Span::styled(
                    truncate_str(&format!("Speaking with: {speaker}"), inner_w),
                    Style::default()
                        .fg(Color::Cyan)
                        .add_modifier(Modifier::BOLD),
                )));
                let chips = self.room_npc_address_chips();
                if !chips.is_empty() {
                    let chip_str = chips
                        .iter()
                        .map(|(_, short, thinking)| {
                            if *thinking {
                                format!("[{short}…]")
                            } else {
                                format!("[{short}]")
                            }
                        })
                        .collect::<Vec<_>>()
                        .join(" ");
                    lines.push(Line::from(Span::styled(
                        truncate_str(&format!("Quick address: {chip_str}"), inner_w),
                        Style::default().fg(Color::LightCyan),
                    )));
                }
                let npc_brief = self.selected_npc_quest_brief();
                let recover_rig =
                    npc_brief.is_some_and(|b| b.status_line.contains("[RECOVER RIG FIRST]"));
                if let Some(m) = self.selected_npc_quest_marker() {
                    let (prefix, col) = match m.marker.as_str() {
                        "available" => ("[!] Quest Available", Color::Yellow),
                        "turn_in" if recover_rig => ("[!] Recover Rig First", Color::LightRed),
                        "turn_in" => ("[?] Turn In Quest", Color::Green),
                        _ if recover_rig => ("[!] Recover Rig First", Color::LightRed),
                        _ => ("[?] Quest In Progress", Color::Yellow),
                    };
                    let title_part = if m.quest_title.is_empty() {
                        String::new()
                    } else {
                        format!(": {}", m.quest_title)
                    };
                    let extra = self.selected_npc_quest_count().saturating_sub(1);
                    let more_part = if extra > 0 {
                        format!(" (+{extra} more)")
                    } else {
                        String::new()
                    };
                    let npc_step = super::quests::guided_step_badge(&m.quest_key);
                    let quick_part = npc_brief
                        .filter(|b| !b.quick_action_label.is_empty())
                        .map(|b| format!("  [{}]", b.quick_action_label))
                        .unwrap_or_default();
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!(
                                "{prefix}{title_part}{more_part} (q: quest dialog){npc_step}{quick_part}"
                            ),
                            inner_w,
                        ),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    )));
                } else if let Some(b) = npc_brief
                    && !b.quick_action_label.is_empty()
                {
                    let quick_col = if recover_rig {
                        Color::LightRed
                    } else if b.ready {
                        Color::Green
                    } else {
                        Color::Yellow
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&format!("[QUEST] [{}]", b.quick_action_label), inner_w),
                        Style::default().fg(quick_col).add_modifier(Modifier::BOLD),
                    )));
                }
                if let Some(m) = self.selected_npc_service_mark() {
                    let (act, col) = match m.marker.as_str() {
                        "passenger" => ("Ask for a fare", Color::Green),
                        _ => ("Crew terms", Color::Cyan),
                    };
                    // The key comes first: the terms of a hand can be longer than the row.
                    lines.push(Line::from(Span::styled(
                        truncate_str(
                            &format!("[{}] {act} (p): {}", m.symbol, m.quest_title),
                            inner_w,
                        ),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    )));
                }
                if let Some(b) = npc_brief
                    && !b.status_line.is_empty()
                {
                    let status_style = if recover_rig {
                        Style::default()
                            .fg(Color::LightRed)
                            .add_modifier(Modifier::BOLD)
                    } else if b.ready {
                        Style::default().fg(Color::Green)
                    } else {
                        Style::default().fg(Color::LightCyan)
                    };
                    lines.push(Line::from(Span::styled(
                        truncate_str(&b.status_line, inner_w),
                        status_style,
                    )));
                }
                let list_rows = main_budget.saturating_sub(lines.len()).max(1);
                let shops = self.keepers_shops().into_iter();
                let rows: Vec<String> = shops
                    .map(|shop| format!("Open shop: {}", shop.name))
                    .chain(NPC_TOPICS.map(|(topic, q)| format!("{topic:<20} \"{q}\"")))
                    .collect();
                let cur = self.cursor_row.min(rows.len() - 1);
                for idx in visible_window(rows.len(), cur, list_rows) {
                    if let Some(text) = rows.get(idx) {
                        let sel = idx == cur;
                        let mark = if sel { "> " } else { "  " };
                        let st = if sel {
                            Style::default()
                                .fg(Color::Green)
                                .add_modifier(Modifier::BOLD)
                        } else {
                            Style::default().fg(Color::Gray)
                        };
                        let row = format!("{mark}{text}");
                        lines.push(Line::from(Span::styled(truncate_str(&row, inner_w), st)));
                    }
                }
            }
        }

        // Clip main content to `main_budget` so log footer is NEVER pushed off-screen (`SSH-H-05`).
        lines.truncate(main_budget);

        if log_rows > 0 {
            let max_scroll = log_total.saturating_sub(log_rows);
            let scroll = self.drawer_log_scroll.min(max_scroll);
            let end = log_total.saturating_sub(scroll);
            let start = end.saturating_sub(log_rows);
            if log_hdr_rows > 0 {
                let hdr = format!(
                    "--- Output ({}-{} of {}, PgUp/PgDn) ---",
                    start + 1,
                    end,
                    log_total
                );
                lines.push(Line::from(Span::styled(
                    truncate_str(&hdr, inner_w),
                    Style::default().fg(Color::DarkGray),
                )));
            }
            for idx in start..end {
                if let Some(log_ln) = self.drawer_log.get(idx) {
                    lines.push(Line::from(Span::styled(
                        truncate_str(&format!("  {log_ln}"), inner_w),
                        Style::default().fg(Color::Yellow),
                    )));
                }
            }
        }

        frame.render_widget(Paragraph::new(lines), inner);
    }
}

// ---- Geometry, Pack Parsers & Canonical Built-in Layouts --------------------

fn visible_window(total: usize, cursor: usize, max_rows: usize) -> Range<usize> {
    if total == 0 || max_rows == 0 {
        return 0..0;
    }
    let visible = max_rows.min(total);
    let cur = cursor.min(total - 1);
    let half = visible / 2;
    let start = cur.saturating_sub(half).min(total - visible);
    start..(start + visible)
}

/// Compute a landing position inside `room` strictly further than `STAIR_TRIGGER_RADIUS_M`
/// from `(ret_x, ret_y)` whenever the room geometry permits (`SSH-C-02`).
fn safe_stair_landing(room: &RoomGeom, ret_x: f64, ret_y: f64) -> (f64, f64) {
    let (cx, cy) = room.center();
    let dist_center = ((cx - ret_x).powi(2) + (cy - ret_y).powi(2)).sqrt();
    if dist_center >= STAIR_LANDING_CLEARANCE_M {
        return (cx, cy);
    }
    let pad_x = 0.8_f64.min((room.max_x - room.min_x) * 0.25);
    let pad_y = 0.8_f64.min((room.max_y - room.min_y) * 0.25);
    let x0 = room.min_x + pad_x;
    let x1 = room.max_x - pad_x;
    let y0 = room.min_y + pad_y;
    let y1 = room.max_y - pad_y;
    let candidates = [
        (cx, y1),
        (cx, y0),
        (x1, cy),
        (x0, cy),
        (x0, y0),
        (x1, y1),
        (x0, y1),
        (x1, y0),
    ];
    let mut best = (cx, cy);
    let mut best_d = dist_center;
    for (px, py) in candidates {
        let d = ((px - ret_x).powi(2) + (py - ret_y).powi(2)).sqrt();
        if d > best_d {
            best = (px, py);
            best_d = d;
        }
    }
    // Pull slightly toward center if the corner is very far, while keeping >= clearance
    let dx = best.0 - ret_x;
    let dy = best.1 - ret_y;
    let len = (dx * dx + dy * dy).sqrt();
    if len > STAIR_LANDING_CLEARANCE_M + 0.4 {
        let frac = (STAIR_LANDING_CLEARANCE_M + 0.35) / len;
        let nx = (ret_x + dx * frac).clamp(x0, x1);
        let ny = (ret_y + dy * frac).clamp(y0, y1);
        if ((nx - ret_x).powi(2) + (ny - ret_y).powi(2)).sqrt() >= STAIR_LANDING_CLEARANCE_M {
            return (nx, ny);
        }
    }
    best
}

fn normalize_unit_slug(raw: &str) -> String {
    let trimmed = raw.trim();
    let tail = trimmed
        .strip_prefix("tacsim.unit.")
        .or_else(|| trimmed.strip_prefix("unit."))
        .unwrap_or(trimmed);
    tail.to_ascii_lowercase()
}

fn classify_room_kind(entry_id: &str, is_dock: bool, atlas_kind: &str) -> &'static str {
    let low = entry_id.to_ascii_lowercase();
    if is_dock || low.contains("berth") {
        "berth"
    } else if low.contains("sim_red") || low.contains("sim_blue") || low.contains("pod") {
        "pod"
    } else if atlas_kind == "circulation" || low.contains("concourse") {
        "corridor"
    } else if low.contains("freight") || low.contains("hold") {
        "hold"
    } else if low.contains("bridge") {
        "bridge"
    } else if low.contains("eng") {
        "eng"
    } else if low.contains("registry")
        || low.contains("exchange")
        || low.contains("chandlery")
        || low.contains("commissary")
        || low.contains("dockmaster")
        || low.contains("harbourmaster")
        || low.contains("clearing")
        || low.contains("tycho")
        || low.contains("service")
        || low.contains("arrivals")
        || low.contains("customs")
        || low.contains("simulator_lobby")
    {
        "desk"
    } else {
        "room"
    }
}

/// Build a safe `goto <alias>` MUSH movement command from a semicolon-separated
/// exit name string, e.g. `"Pressure Lobby <N>;n;north;lobby"` -> `Some("goto n")`,
/// `"Inner Hatch <I>;inner;in"` -> `Some("goto inner")`. Rejects blank names or
/// names containing C0/DEL/C1 control or Unicode BiDi / line-separator controls
/// (`P2-CLIENT-2` / `EXT-P1-6`).
fn extract_exit_command(raw_name: &str) -> Option<String> {
    if raw_name.chars().any(crate::is_stripped_terminal_char) {
        return None;
    }
    let mut parts = raw_name.split(';').map(str::trim).filter(|s| !s.is_empty());
    let first = parts.next()?;
    let candidate = if let Some(alias) = parts.next() {
        alias.to_ascii_lowercase()
    } else if let (Some(lt), Some(gt)) = (first.find('<'), first.find('>'))
        && gt > lt + 1
    {
        first[lt + 1..gt].trim().to_ascii_lowercase()
    } else {
        first.to_ascii_lowercase()
    };
    super::app::exit_command(&candidate)
}

fn parse_footprint_rect(fp: &Value) -> Option<(f64, f64, f64, f64)> {
    const LIMIT: f64 = 10_000.0;
    let obj = fp.as_object()?;
    if let Some(rect) = obj.get("rect").and_then(Value::as_array)
        && rect.len() == 2
    {
        let p0 = rect.first()?.as_array()?;
        let p1 = rect.get(1)?.as_array()?;
        let x0 = p0.first()?.as_f64()?.clamp(-LIMIT, LIMIT);
        let y0 = p0.get(1)?.as_f64()?.clamp(-LIMIT, LIMIT);
        let x1 = p1.first()?.as_f64()?.clamp(-LIMIT, LIMIT);
        let y1 = p1.get(1)?.as_f64()?.clamp(-LIMIT, LIMIT);
        let (min_x, max_x) = (x0.min(x1), x0.max(x1));
        let (min_y, max_y) = (y0.min(y1), y0.max(y1));
        if max_x > min_x && max_y > min_y {
            return Some((min_x, min_y, max_x, max_y));
        }
    }
    if let Some(poly) = obj.get("polygon").and_then(Value::as_array)
        && !poly.is_empty()
    {
        let mut min_x = f64::INFINITY;
        let mut min_y = f64::INFINITY;
        let mut max_x = f64::NEG_INFINITY;
        let mut max_y = f64::NEG_INFINITY;
        for pt in poly {
            let Some(arr) = pt.as_array() else {
                continue;
            };
            if let (Some(x), Some(y)) = (
                arr.first().and_then(Value::as_f64),
                arr.get(1).and_then(Value::as_f64),
            ) {
                let x = x.clamp(-LIMIT, LIMIT);
                let y = y.clamp(-LIMIT, LIMIT);
                min_x = min_x.min(x);
                min_y = min_y.min(y);
                max_x = max_x.max(x);
                max_y = max_y.max(y);
            }
        }
        if min_x.is_finite() && max_x > min_x && max_y > min_y {
            return Some((min_x, min_y, max_x, max_y));
        }
    }
    if let Some(anchor) = obj.get("anchor").and_then(Value::as_object)
        && let Some(pt) = anchor.get("point").and_then(Value::as_array)
    {
        let x = pt.first()?.as_f64()?.clamp(-LIMIT, LIMIT);
        let y = pt.get(1)?.as_f64()?.clamp(-LIMIT, LIMIT);
        let r = anchor
            .get("radius_m")
            .and_then(Value::as_f64)
            .unwrap_or(5.0)
            .clamp(2.0, 200.0);
        return Some((x - r, y - r, x + r, y + r));
    }
    None
}

fn parse_surface_floor(surface: Option<&Value>) -> i64 {
    match surface {
        // `surface: "ground"` sits at floor 0 (matching `W3D-H6` / OOC Hall floor 0).
        Some(Value::String(_)) | None => 0,
        Some(Value::Object(map)) => map
            .get("floor")
            .and_then(Value::as_array)
            .and_then(|arr| arr.get(1))
            .and_then(Value::as_i64)
            .unwrap_or(0)
            .clamp(-100, 100),
        _ => 0,
    }
}

type PortalEndpoints = (Option<(f64, f64)>, Option<(f64, f64)>);

fn parse_portal_at_endpoints(portal: Option<&Value>) -> PortalEndpoints {
    let Some(at) = portal.and_then(|p| p.get("at")).and_then(Value::as_array) else {
        return (None, None);
    };
    // Form 1: `[[x0, y0, z0], [x1, y1, z1]]`
    if at.len() == 2
        && let (Some(a), Some(b)) = (
            at.first().and_then(Value::as_array),
            at.get(1).and_then(Value::as_array),
        )
        && let (Some(ax), Some(ay), Some(bx), Some(by)) = (
            a.first().and_then(Value::as_f64),
            a.get(1).and_then(Value::as_f64),
            b.first().and_then(Value::as_f64),
            b.get(1).and_then(Value::as_f64),
        )
    {
        return (Some((ax, ay)), Some((bx, by)));
    }
    // Form 2: `[x, y, z]`
    if at.len() >= 2
        && let (Some(x), Some(y)) = (
            at.first().and_then(Value::as_f64),
            at.get(1).and_then(Value::as_f64),
        )
    {
        return (Some((x, y)), Some((x, y)));
    }
    (None, None)
}

fn clamp_point_inside_room(room: &RoomGeom, x: f64, y: f64) -> (f64, f64) {
    let pad_x = 1.0_f64.min((room.max_x - room.min_x) * 0.25);
    let pad_y = 1.0_f64.min((room.max_y - room.min_y) * 0.25);
    (
        x.clamp(room.min_x + pad_x, room.max_x - pad_x),
        y.clamp(room.min_y + pad_y, room.max_y - pad_y),
    )
}

fn shared_edge_midpoint(a: &RoomGeom, b: &RoomGeom) -> Option<(f64, f64)> {
    const TOL: f64 = 1.5;
    // Touch along vertical edge (East/West)
    if (a.max_x - b.min_x).abs() <= TOL || (b.max_x - a.min_x).abs() <= TOL {
        let ov_min = a.min_y.max(b.min_y);
        let ov_max = a.max_y.min(b.max_y);
        if ov_max > ov_min + 0.5 {
            let x = if (a.max_x - b.min_x).abs() <= TOL {
                (a.max_x + b.min_x) * 0.5
            } else {
                (b.max_x + a.min_x) * 0.5
            };
            return Some((x, (ov_min + ov_max) * 0.5));
        }
    }
    // Touch along horizontal edge (North/South)
    if (a.max_y - b.min_y).abs() <= TOL || (b.max_y - a.min_y).abs() <= TOL {
        let ov_min = a.min_x.max(b.min_x);
        let ov_max = a.max_x.min(b.max_x);
        if ov_max > ov_min + 0.5 {
            let y = if (a.max_y - b.min_y).abs() <= TOL {
                (a.max_y + b.min_y) * 0.5
            } else {
                (b.max_y + a.min_y) * 0.5
            };
            return Some(((ov_min + ov_max) * 0.5, y));
        }
    }
    None
}

fn boundary_point_toward(from: &RoomGeom, to: &RoomGeom) -> (f64, f64) {
    let (fcx, fcy) = from.center();
    let (tcx, tcy) = to.center();
    let dx = tcx - fcx;
    let dy = tcy - fcy;
    if dx.abs() >= dy.abs() {
        let x = if dx >= 0.0 {
            from.max_x - 1.0
        } else {
            from.min_x + 1.0
        };
        (x.clamp(from.min_x + 0.8, from.max_x - 0.8), fcy)
    } else {
        let y = if dy >= 0.0 {
            from.max_y - 1.0
        } else {
            from.min_y + 1.0
        };
        (fcx, y.clamp(from.min_y + 0.8, from.max_y - 0.8))
    }
}

/// Parse a real projected `neighborhood.*` pack from `tacsim.content` into walkable rooms & portals (`SSH-C-02`).
fn parse_neighborhood_pack(pack_val: &Value) -> Option<(Vec<RoomGeom>, Vec<PortalGeom>)> {
    let entries = pack_val.get("entries")?.as_object()?;
    let mut rooms: Vec<RoomGeom> = Vec::new();
    let mut by_id: HashMap<String, usize> = HashMap::new();

    for (entry_id, row) in entries {
        if row.get("kind").and_then(Value::as_str) != Some("room") {
            continue;
        }
        let Some(def) = row.get("def").and_then(Value::as_object) else {
            continue;
        };
        let Some((min_x, min_y, max_x, max_y)) =
            def.get("footprint").and_then(parse_footprint_rect)
        else {
            continue;
        };
        let clean_id = sanitize(entry_id);
        let name = def
            .get("name")
            .and_then(Value::as_str)
            .map(sanitize)
            .filter(|s| !s.is_empty())
            .unwrap_or_else(|| clean_id.clone());
        let floor = parse_surface_floor(def.get("surface"));
        let is_dock = def
            .get("markers")
            .and_then(Value::as_array)
            .is_some_and(|arr| arr.iter().any(|m| m.as_str() == Some("port.dock")));
        let atlas_kind = def.get("kind").and_then(Value::as_str).unwrap_or("indoor");
        let kind = classify_room_kind(&clean_id, is_dock, atlas_kind);

        let idx = rooms.len();
        by_id.insert(clean_id.clone(), idx);
        rooms.push(RoomGeom {
            entry_id: clean_id,
            name,
            floor,
            min_x,
            min_y,
            max_x,
            max_y,
            kind,
        });
    }

    if rooms.is_empty() {
        return None;
    }

    let mut portals: Vec<PortalGeom> = Vec::new();
    for row in entries.values() {
        if row.get("kind").and_then(Value::as_str) != Some("exit") {
            continue;
        }
        let Some(def) = row.get("def").and_then(Value::as_object) else {
            continue;
        };
        // Skip hidden / staff-locked exits in player walk geometry.
        if def.get("lock").and_then(Value::as_str) == Some("staff")
            || def.get("visibility").and_then(Value::as_str) == Some("hidden")
            || def
                .get("portal")
                .and_then(|p| p.get("visibility"))
                .and_then(Value::as_str)
                == Some("hidden")
        {
            continue;
        }
        let Some(from_id) = def.get("from").and_then(Value::as_str).map(sanitize) else {
            continue;
        };
        let Some(to_id) = def.get("to").and_then(Value::as_str).map(sanitize) else {
            continue;
        };
        let (Some(&idx_a), Some(&idx_b)) = (by_id.get(&from_id), by_id.get(&to_id)) else {
            continue;
        };
        let ra = &rooms[idx_a];
        let rb = &rooms[idx_b];

        let names = def.get("names").and_then(Value::as_array);
        let cmd_ab = match names.and_then(|arr| arr.first()).and_then(Value::as_str) {
            Some(raw) => extract_exit_command(raw),
            None => super::app::exit_command(&to_id),
        };
        let cmd_ba = names
            .and_then(|arr| arr.get(1))
            .and_then(Value::as_str)
            .and_then(extract_exit_command);

        let portal_def = def.get("portal");
        let (at_a, at_b) = parse_portal_at_endpoints(portal_def);

        if ra.floor != rb.floor {
            let (ax, ay) = match at_a {
                Some((x, y)) => clamp_point_inside_room(ra, x, y),
                None => ra.center(),
            };
            let (bx, by) = match at_b {
                Some((x, y)) => clamp_point_inside_room(rb, x, y),
                None => rb.center(),
            };
            if let Some(fwd) = cmd_ab {
                portals.push(PortalGeom {
                    from_room: from_id.clone(),
                    to_room: to_id.clone(),
                    command: fwd,
                    x_m: ax,
                    y_m: ay,
                    floor: ra.floor,
                    width_m: 2.8,
                    stairs_to: Some(rb.floor),
                    teleport: false,
                });
            }
            if let Some(rev) = cmd_ba {
                portals.push(PortalGeom {
                    from_room: to_id,
                    to_room: from_id,
                    command: rev,
                    x_m: bx,
                    y_m: by,
                    floor: rb.floor,
                    width_m: 2.8,
                    stairs_to: Some(ra.floor),
                    teleport: false,
                });
            }
        } else if let Some((mx, my)) = shared_edge_midpoint(ra, rb) {
            if let Some(fwd) = cmd_ab {
                portals.push(PortalGeom {
                    from_room: from_id.clone(),
                    to_room: to_id.clone(),
                    command: fwd,
                    x_m: mx,
                    y_m: my,
                    floor: ra.floor,
                    width_m: 2.8,
                    stairs_to: None,
                    teleport: false,
                });
            }
            if let Some(rev) = cmd_ba {
                portals.push(PortalGeom {
                    from_room: to_id,
                    to_room: from_id,
                    command: rev,
                    x_m: mx,
                    y_m: my,
                    floor: rb.floor,
                    width_m: 2.8,
                    stairs_to: None,
                    teleport: false,
                });
            }
        } else {
            // Non-adjacent horizontal portal (e.g. OOC `welcome_hall <-> simulator_lobby`)
            let (ax, ay) = boundary_point_toward(ra, rb);
            let (bx, by) = boundary_point_toward(rb, ra);
            if let Some(fwd) = cmd_ab {
                portals.push(PortalGeom {
                    from_room: from_id.clone(),
                    to_room: to_id.clone(),
                    command: fwd,
                    x_m: ax,
                    y_m: ay,
                    floor: ra.floor,
                    width_m: 2.8,
                    stairs_to: None,
                    teleport: true,
                });
            }
            if let Some(rev) = cmd_ba {
                portals.push(PortalGeom {
                    from_room: to_id,
                    to_room: from_id,
                    command: rev,
                    x_m: bx,
                    y_m: by,
                    floor: rb.floor,
                    width_m: 2.8,
                    stairs_to: None,
                    teleport: true,
                });
            }
        }
    }

    Some((rooms, portals))
}

fn has_unit_interior(pack_val: &Value) -> bool {
    pack_val
        .get("entries")
        .and_then(Value::as_object)
        .is_some_and(|entries| {
            entries.values().any(|row| {
                row.get("kind").and_then(Value::as_str) == Some("unit")
                    && row.get("def").and_then(|d| d.get("interior")).is_some()
            })
        })
}

/// Parse a real ship `unit` pack (`entries.*.def.interior`) into walkable rooms & portals (`SSH-C-02`).
fn parse_unit_interior_pack(pack_val: &Value) -> Option<(Vec<RoomGeom>, Vec<PortalGeom>)> {
    let entries = pack_val.get("entries")?.as_object()?;
    let interior = entries.values().find_map(|row| {
        (row.get("kind").and_then(Value::as_str) == Some("unit"))
            .then(|| row.get("def").and_then(|d| d.get("interior")))
            .flatten()
    })?;
    let raw_rooms = interior.get("rooms")?.as_array()?;
    let raw_exits = interior.get("exits")?.as_array()?;

    // Collect walkable compartments with authored names.
    let mut walkable_names: HashMap<String, String> = HashMap::new();
    let mut walkable_order: Vec<String> = Vec::new();
    for r in raw_rooms {
        let kind = r.get("kind").and_then(Value::as_str).unwrap_or("walkable");
        if kind != "walkable" {
            continue;
        }
        let Some(id) = r.get("id").and_then(Value::as_str).map(sanitize) else {
            continue;
        };
        let name = r
            .get("name")
            .and_then(Value::as_str)
            .map(sanitize)
            .filter(|s| !s.is_empty())
            .unwrap_or_else(|| id.clone());
        walkable_order.push(id.clone());
        walkable_names.insert(id, name);
    }
    if walkable_order.is_empty() {
        return None;
    }

    // Assign canonical footprints for standard compartments (`airlock`, `passage`, `crew`, `bridge`,
    // `hold`, `engineering`) and lay out any additional walkable compartments cleanly alongside.
    let mut rooms: Vec<RoomGeom> = Vec::new();
    let mut by_id: HashMap<String, usize> = HashMap::new();
    let mut extra_idx = 0usize;

    for id in &walkable_order {
        let name = walkable_names
            .get(id)
            .cloned()
            .unwrap_or_else(|| id.clone());
        let (floor, min_x, min_y, max_x, max_y, kind) = match id.as_str() {
            "airlock" => (0, -3.5, 5.0, 3.5, 11.0, "room"),
            "passage" => (0, -4.0, -5.0, 4.0, 5.0, "corridor"),
            "crew" => (0, -4.5, -12.0, 4.5, -5.0, "room"),
            "bridge" => (1, -4.5, -1.0, 4.5, 9.0, "bridge"),
            "hold" => (-1, -5.5, -6.0, 5.5, 6.0, "hold"),
            "engineering" => (-2, -4.5, -8.0, 4.5, 2.0, "eng"),
            _ => {
                let col = (extra_idx as f64) + 1.0;
                extra_idx += 1;
                (
                    0,
                    4.0 + (col - 1.0) * 8.0,
                    -4.0,
                    4.0 + col * 8.0,
                    4.0,
                    "room",
                )
            }
        };
        let idx = rooms.len();
        by_id.insert(id.clone(), idx);
        rooms.push(RoomGeom {
            entry_id: id.clone(),
            name,
            floor,
            min_x,
            min_y,
            max_x,
            max_y,
            kind,
        });
    }

    let mut portals: Vec<PortalGeom> = Vec::new();
    for ex in raw_exits {
        let Some(from_id) = ex.get("from").and_then(Value::as_str).map(sanitize) else {
            continue;
        };
        let Some(to_id) = ex.get("to").and_then(Value::as_str).map(sanitize) else {
            continue;
        };
        let (Some(&idx_a), Some(&idx_b)) = (by_id.get(&from_id), by_id.get(&to_id)) else {
            continue;
        };
        let ra = &rooms[idx_a];
        let rb = &rooms[idx_b];
        let names = ex.get("names").and_then(Value::as_array);
        let cmd_ab = match names.and_then(|arr| arr.first()).and_then(Value::as_str) {
            Some(raw) => extract_exit_command(raw),
            None => super::app::exit_command(&to_id),
        };
        let cmd_ba = match names.and_then(|arr| arr.get(1)).and_then(Value::as_str) {
            Some(raw) => extract_exit_command(raw),
            None => super::app::exit_command(&from_id),
        };

        if ra.floor != rb.floor {
            // Place inter-deck ladders well clear (> 2.2 m) of each compartment's center (`SSH-C-02`).
            let (ax, ay, bx, by) = match (from_id.as_str(), to_id.as_str()) {
                ("passage", "bridge") => (0.0, 2.8, 0.0, 0.5),
                ("passage", "hold") => (0.0, -2.8, 0.0, 3.8),
                ("hold", "engineering") => (0.0, -3.8, 0.0, 0.5),
                _ => {
                    let (acx, acy) = ra.center();
                    let (bcx, bcy) = rb.center();
                    (
                        acx,
                        (acy + 2.5).clamp(ra.min_y + 1.0, ra.max_y - 1.0),
                        bcx,
                        (bcy - 2.5).clamp(rb.min_y + 1.0, rb.max_y - 1.0),
                    )
                }
            };
            if let Some(fwd) = cmd_ab {
                portals.push(PortalGeom {
                    from_room: from_id.clone(),
                    to_room: to_id.clone(),
                    command: fwd,
                    x_m: ax,
                    y_m: ay,
                    floor: ra.floor,
                    width_m: 2.0,
                    stairs_to: Some(rb.floor),
                    teleport: false,
                });
            }
            if let Some(rev) = cmd_ba {
                portals.push(PortalGeom {
                    from_room: to_id,
                    to_room: from_id,
                    command: rev,
                    x_m: bx,
                    y_m: by,
                    floor: rb.floor,
                    width_m: 2.0,
                    stairs_to: Some(ra.floor),
                    teleport: false,
                });
            }
        } else if let Some((mx, my)) = shared_edge_midpoint(ra, rb) {
            if let Some(fwd) = cmd_ab {
                portals.push(PortalGeom {
                    from_room: from_id.clone(),
                    to_room: to_id.clone(),
                    command: fwd,
                    x_m: mx,
                    y_m: my,
                    floor: ra.floor,
                    width_m: 2.0,
                    stairs_to: None,
                    teleport: false,
                });
            }
            if let Some(rev) = cmd_ba {
                portals.push(PortalGeom {
                    from_room: to_id,
                    to_room: from_id,
                    command: rev,
                    x_m: mx,
                    y_m: my,
                    floor: rb.floor,
                    width_m: 2.0,
                    stairs_to: None,
                    teleport: false,
                });
            }
        } else {
            let (ax, ay) = boundary_point_toward(ra, rb);
            let (bx, by) = boundary_point_toward(rb, ra);
            if let Some(fwd) = cmd_ab {
                portals.push(PortalGeom {
                    from_room: from_id.clone(),
                    to_room: to_id.clone(),
                    command: fwd,
                    x_m: ax,
                    y_m: ay,
                    floor: ra.floor,
                    width_m: 2.0,
                    stairs_to: None,
                    teleport: true,
                });
            }
            if let Some(rev) = cmd_ba {
                portals.push(PortalGeom {
                    from_room: to_id,
                    to_room: from_id,
                    command: rev,
                    x_m: bx,
                    y_m: by,
                    floor: rb.floor,
                    width_m: 2.0,
                    stairs_to: None,
                    teleport: true,
                });
            }
        }
    }

    Some((rooms, portals))
}

// ---- Formatting & Canonical Built-in Layouts --------------------------------

fn format_credits(minor: i64) -> String {
    let sign = if minor < 0 { "-" } else { "" };
    let abs = minor.unsigned_abs();
    let whole = abs / 100;
    let cents = abs % 100;
    format!("{sign}{whole}.{cents:02} cr")
}

/// A number of the board or a gauge, and "--" when the server did not say.
fn or_dashes(number: Option<i64>, text: impl Fn(i64) -> String) -> String {
    number.map_or_else(|| "--".to_owned(), text)
}

fn gauge_row(label: &str, used: f64, cap: f64, right: String, utf8: bool) -> Line<'static> {
    let ratio = if cap > 0.0 {
        (used / cap).clamp(0.0, 1.0)
    } else {
        0.0
    };
    let width = 8usize;
    let filled = ((ratio * (width as f64)).round() as usize).min(width);
    let (on_ch, off_ch) = if utf8 {
        ('\u{2588}', '\u{2591}')
    } else {
        ('#', '-')
    };
    let mut bar = String::with_capacity(width);
    for i in 0..width {
        bar.push(if i < filled { on_ch } else { off_ch });
    }
    let bar_col = if ratio >= 0.92 {
        Color::Red
    } else if ratio >= 0.75 {
        Color::Yellow
    } else {
        Color::Cyan
    };
    Line::from(vec![
        Span::styled(format!("{label:<10} "), Style::default().fg(Color::Gray)),
        Span::styled(bar, Style::default().fg(bar_col)),
        Span::styled(format!(" {right}"), Style::default().fg(Color::White)),
    ])
}

/// How wide the longest of these labels is, with the mark of a quest before it.
fn label_width(rows: &[(&str, RowDoes)]) -> usize {
    let long = rows.iter().map(|(label, _)| label.chars().count());
    "[Q] ".len() + long.max().unwrap_or(0)
}

fn draw_titled_col(frame: &mut Frame<'_>, area: Rect, title: &str, lines: Vec<Line<'static>>) {
    let block = Block::default()
        .borders(Borders::TOP)
        .border_style(Style::default().fg(Color::DarkGray))
        .title(Span::styled(
            format!(" {title} "),
            Style::default()
                .fg(Color::Cyan)
                .add_modifier(Modifier::BOLD),
        ));
    let inner = block.inner(area);
    frame.render_widget(block, area);
    let (width, height) = (usize::from(inner.width), usize::from(inner.height));
    let lines = lines.into_iter().take(height);
    let lines: Vec<_> = lines.map(|line| cut_line(line, width)).collect();
    frame.render_widget(Paragraph::new(lines), inner);
}

fn draw_comms_col(frame: &mut Frame<'_>, area: Rect, comms: &dyn Fn(Rect)) {
    let block = Block::default()
        .borders(Borders::TOP)
        .border_style(Style::default().fg(Color::DarkGray))
        .title(Span::styled(
            " COMMS ",
            Style::default()
                .fg(Color::Cyan)
                .add_modifier(Modifier::BOLD),
        ));
    let inner = block.inner(area);
    frame.render_widget(block, area);
    comms(inner);
}

/// Canonical goods metadata matching `crates/tacsim/content/market/goods.json` (`SSH-H-02`).
fn default_goods_meta() -> HashMap<String, (String, i64, i64)> {
    let mut m = HashMap::new();
    for &(id, label, mass_kg, vol_l) in &[
        ("metals", "metal concentrate", 1000_i64, 400_i64),
        ("volatiles", "water ice", 1000, 1400),
        ("structural_alloys", "structural alloy stock", 1000, 300),
        ("industrial_parts", "yard fittings, crated", 1000, 2300),
        ("propellant", "reaction mass", 1000, 1000),
        ("provisions", "voyage provisions", 4, 10),
        ("instrument_boards", "instrument boards, crated", 1000, 2550),
        ("carbon_feedstock", "carbon billet, pressed", 1000, 600),
        ("metal_ore", "metal ore, run-of-mine", 1000, 500),
        ("ice_ore", "ice ore, run-of-mine", 1000, 1000),
        ("carbon_ore", "carbon ore, run-of-mine", 1000, 1200),
        ("strategic_ore", "strategic ore, run-of-mine", 1000, 600),
        ("ammo_ap_30", "30 mm AP rounds", 1, 1),
        ("ammo_ball_762", "7.62 mm ball, boxed", 3, 3),
        ("ammo_he_105", "105 mm HE rounds", 21, 30),
        ("ammo_missile", "anti-armor missiles, canistered", 50, 100),
        ("pd_box", "point-defense rounds, boxed", 80, 120),
        ("spinal_round", "spinal gun rounds", 120, 150),
        ("torpedo", "space torpedoes, canistered", 400, 600),
        ("decoy_canister", "decoy canister, crated", 350, 500),
    ] {
        m.insert(id.to_string(), (label.to_string(), mass_kg, vol_l));
    }
    m
}

/// Canonical Ceres Freeport fallback matching `crates/tacsim/content/atlas/neighborhood.ceres_freeport.json` (`SSH-C-02`).
fn builtin_ceres_layout() -> (Vec<RoomGeom>, Vec<PortalGeom>) {
    let rooms = vec![
        RoomGeom {
            entry_id: "room.c01_berth_gallery".into(),
            name: "Visiting Berth Gallery".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 110.0,
            max_x: 210.0,
            max_y: 125.0,
            kind: "berth",
        },
        RoomGeom {
            entry_id: "room.c02_pressure".into(),
            name: "Pressure Lobby".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 125.0,
            max_x: 140.0,
            max_y: 140.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.c03_arrivals".into(),
            name: "Port Watch Arrivals".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 140.0,
            max_x: 140.0,
            max_y: 165.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c04_concourse".into(),
            name: "Freeport Concourse".into(),
            floor: 1,
            min_x: 140.0,
            min_y: 140.0,
            max_x: 175.0,
            max_y: 165.0,
            kind: "corridor",
        },
        RoomGeom {
            entry_id: "room.c05_registry".into(),
            name: "Registry & Co-op Desk".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 165.0,
            max_x: 140.0,
            max_y: 190.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c06_clearing".into(),
            name: "Ceres Clearing Office".into(),
            floor: 1,
            min_x: 140.0,
            min_y: 165.0,
            max_x: 175.0,
            max_y: 190.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c07_exchange".into(),
            name: "Exchange Hall".into(),
            floor: 1,
            min_x: 175.0,
            min_y: 140.0,
            max_x: 210.0,
            max_y: 165.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c08_chandlery".into(),
            name: "Co-op Chandlery".into(),
            floor: 1,
            min_x: 175.0,
            min_y: 125.0,
            max_x: 210.0,
            max_y: 140.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c09_tycho".into(),
            name: "Tycho Mutual Agency".into(),
            floor: 1,
            min_x: 175.0,
            min_y: 165.0,
            max_x: 210.0,
            max_y: 190.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c10_slack_line".into(),
            name: "The Slack Line".into(),
            floor: 1,
            min_x: 140.0,
            min_y: 125.0,
            max_x: 175.0,
            max_y: 140.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.c14_dockmaster".into(),
            name: "Dockmaster's Office".into(),
            floor: 0,
            min_x: 110.0,
            min_y: 140.0,
            max_x: 140.0,
            max_y: 165.0,
            kind: "desk",
        },
    ];

    let mut portals = Vec::new();
    let mut link =
        |a: &str, b: &str, cmd_ab: &str, cmd_ba: &str, x: f64, y: f64, f_a: i64, f_b: i64| {
            let stairs_ab = (f_a != f_b).then_some(f_b);
            let stairs_ba = (f_a != f_b).then_some(f_a);
            if let Some(command) = super::app::exit_command(cmd_ab) {
                portals.push(PortalGeom {
                    from_room: a.into(),
                    to_room: b.into(),
                    command,
                    x_m: x,
                    y_m: y,
                    floor: f_a,
                    width_m: 2.8,
                    stairs_to: stairs_ab,
                    teleport: false,
                });
            }
            if let Some(command) = super::app::exit_command(cmd_ba) {
                portals.push(PortalGeom {
                    from_room: b.into(),
                    to_room: a.into(),
                    command,
                    x_m: x,
                    y_m: y,
                    floor: f_b,
                    width_m: 2.8,
                    stairs_to: stairs_ba,
                    teleport: false,
                });
            }
        };

    link(
        "room.c01_berth_gallery",
        "room.c02_pressure",
        "n",
        "s",
        125.0,
        125.0,
        1,
        1,
    );
    link(
        "room.c02_pressure",
        "room.c03_arrivals",
        "n",
        "s",
        125.0,
        140.0,
        1,
        1,
    );
    link(
        "room.c03_arrivals",
        "room.c04_concourse",
        "e",
        "w",
        140.0,
        152.5,
        1,
        1,
    );
    link(
        "room.c03_arrivals",
        "room.c05_registry",
        "n",
        "s",
        125.0,
        165.0,
        1,
        1,
    );
    link(
        "room.c03_arrivals",
        "room.c14_dockmaster",
        "d",
        "u",
        125.0,
        150.0,
        1,
        0,
    );
    link(
        "room.c04_concourse",
        "room.c06_clearing",
        "n",
        "s",
        157.5,
        165.0,
        1,
        1,
    );
    link(
        "room.c04_concourse",
        "room.c07_exchange",
        "x",
        "w",
        175.0,
        152.5,
        1,
        1,
    );
    link(
        "room.c04_concourse",
        "room.c10_slack_line",
        "s",
        "n",
        157.5,
        140.0,
        1,
        1,
    );
    link(
        "room.c07_exchange",
        "room.c08_chandlery",
        "s",
        "n",
        192.5,
        140.0,
        1,
        1,
    );
    link(
        "room.c07_exchange",
        "room.c09_tycho",
        "n",
        "s",
        192.5,
        165.0,
        1,
        1,
    );

    (rooms, portals)
}

/// Canonical OOC Area fallback matching `crates/mush-atlas/content/neighborhood.ooc_area.json` (`SSH-C-02`).
fn builtin_ooc_layout() -> (Vec<RoomGeom>, Vec<PortalGeom>) {
    let rooms = vec![
        RoomGeom {
            entry_id: "room.welcome_hall".into(),
            name: "Welcome Hall".into(),
            floor: 0,
            min_x: 30.0,
            min_y: 75.0,
            max_x: 60.0,
            max_y: 100.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.tutorial_moving".into(),
            name: "Tutorial: Moving".into(),
            floor: 0,
            min_x: 60.0,
            min_y: 75.0,
            max_x: 85.0,
            max_y: 100.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.tutorial_talking".into(),
            name: "Tutorial: Talking".into(),
            floor: 0,
            min_x: 85.0,
            min_y: 75.0,
            max_x: 110.0,
            max_y: 100.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.tutorial_building".into(),
            name: "Tutorial: Building".into(),
            floor: 0,
            min_x: 85.0,
            min_y: 50.0,
            max_x: 110.0,
            max_y: 75.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.lounge".into(),
            name: "Lounge".into(),
            floor: 0,
            min_x: 30.0,
            min_y: 50.0,
            max_x: 85.0,
            max_y: 75.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.bus_stop".into(),
            name: "Bus Stop (OOC)".into(),
            floor: 0,
            min_x: 40.0,
            min_y: 25.0,
            max_x: 100.0,
            max_y: 45.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.bus".into(),
            name: "Studio Tour Bus".into(),
            floor: 0,
            min_x: 41.0,
            min_y: 22.0,
            max_x: 53.0,
            max_y: 25.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.simulator_lobby".into(),
            name: "Simulator Lobby".into(),
            floor: 0,
            min_x: 118.0,
            min_y: 60.0,
            max_x: 138.0,
            max_y: 90.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.sim_red".into(),
            name: "Red Room".into(),
            floor: 0,
            min_x: 118.0,
            min_y: 90.0,
            max_x: 138.0,
            max_y: 108.0,
            kind: "pod",
        },
        RoomGeom {
            entry_id: "room.sim_blue".into(),
            name: "Blue Room".into(),
            floor: 0,
            min_x: 118.0,
            min_y: 32.0,
            max_x: 138.0,
            max_y: 60.0,
            kind: "pod",
        },
    ];

    let mut portals = Vec::new();
    let mut link = |a: &str, b: &str, cmd_ab: &str, cmd_ba: &str, x: f64, y: f64| {
        if let Some(command) = super::app::exit_command(cmd_ab) {
            portals.push(PortalGeom {
                from_room: a.into(),
                to_room: b.into(),
                command,
                x_m: x,
                y_m: y,
                floor: 0,
                width_m: 2.8,
                stairs_to: None,
                teleport: false,
            });
        }
        if let Some(command) = super::app::exit_command(cmd_ba) {
            portals.push(PortalGeom {
                from_room: b.into(),
                to_room: a.into(),
                command,
                x_m: x,
                y_m: y,
                floor: 0,
                width_m: 2.8,
                stairs_to: None,
                teleport: false,
            });
        }
    };

    link(
        "room.welcome_hall",
        "room.tutorial_moving",
        "m",
        "w",
        60.0,
        87.5,
    );
    link(
        "room.tutorial_moving",
        "room.tutorial_talking",
        "t",
        "m",
        85.0,
        87.5,
    );
    link(
        "room.tutorial_talking",
        "room.tutorial_building",
        "b",
        "t",
        97.5,
        75.0,
    );
    link(
        "room.tutorial_building",
        "room.lounge",
        "lounge",
        "b",
        85.0,
        62.5,
    );
    link(
        "room.welcome_hall",
        "room.lounge",
        "lounge",
        "w",
        45.0,
        75.0,
    );
    link("room.bus_stop", "room.bus", "bus", "ooc", 47.0, 25.0);
    link(
        "room.simulator_lobby",
        "room.sim_red",
        "r",
        "lobby",
        128.0,
        90.0,
    );
    link(
        "room.simulator_lobby",
        "room.sim_blue",
        "b",
        "lobby",
        128.0,
        60.0,
    );

    // Non-adjacent corridor doorways (lounge <-> bus_stop, welcome_hall <-> simulator_lobby)
    for (from_room, to_room, raw_cmd, x_m, y_m) in [
        ("room.lounge", "room.bus_stop", "bs", 70.0, 51.0),
        ("room.bus_stop", "room.lounge", "lounge", 70.0, 44.0),
        (
            "room.welcome_hall",
            "room.simulator_lobby",
            "simulator",
            59.0,
            82.0,
        ),
        (
            "room.simulator_lobby",
            "room.welcome_hall",
            "w",
            119.0,
            75.0,
        ),
    ] {
        if let Some(command) = super::app::exit_command(raw_cmd) {
            portals.push(PortalGeom {
                from_room: from_room.into(),
                to_room: to_room.into(),
                command,
                x_m,
                y_m,
                floor: 0,
                width_m: 2.8,
                stairs_to: None,
                teleport: true,
            });
        }
    }

    (rooms, portals)
}

/// Canonical Dray interior fallback matching `crates/tacsim/content/units/dray.json` (`SSH-C-02`):
/// `airlock <-> passage <-> {bridge(u), crew(aft), hold(d) <-> engineering(d)}`, with all stairs
/// separated > 2.2 m from room centers so zero floor ping-pong can occur.
fn builtin_dray_layout() -> (Vec<RoomGeom>, Vec<PortalGeom>) {
    let rooms = vec![
        RoomGeom {
            entry_id: "engineering".into(),
            name: "Engineering Access".into(),
            floor: -2,
            min_x: -4.5,
            min_y: -8.0,
            max_x: 4.5,
            max_y: 2.0,
            kind: "eng",
        },
        RoomGeom {
            entry_id: "hold".into(),
            name: "Cargo Hold".into(),
            floor: -1,
            min_x: -5.5,
            min_y: -6.0,
            max_x: 5.5,
            max_y: 6.0,
            kind: "hold",
        },
        RoomGeom {
            entry_id: "airlock".into(),
            name: "Airlock".into(),
            floor: 0,
            min_x: -3.5,
            min_y: 5.0,
            max_x: 3.5,
            max_y: 11.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "passage".into(),
            name: "Central Passage".into(),
            floor: 0,
            min_x: -4.0,
            min_y: -5.0,
            max_x: 4.0,
            max_y: 5.0,
            kind: "corridor",
        },
        RoomGeom {
            entry_id: "crew".into(),
            name: "Crew Compartment".into(),
            floor: 0,
            min_x: -4.5,
            min_y: -12.0,
            max_x: 4.5,
            max_y: -5.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "bridge".into(),
            name: "Bridge".into(),
            floor: 1,
            min_x: -4.5,
            min_y: -1.0,
            max_x: 4.5,
            max_y: 9.0,
            kind: "bridge",
        },
    ];

    let mut portals = Vec::new();
    let link_horiz = |portals: &mut Vec<PortalGeom>,
                      a: &str,
                      b: &str,
                      cmd_ab: &str,
                      cmd_ba: &str,
                      x: f64,
                      y: f64,
                      f: i64| {
        if let Some(command) = super::app::exit_command(cmd_ab) {
            portals.push(PortalGeom {
                from_room: a.into(),
                to_room: b.into(),
                command,
                x_m: x,
                y_m: y,
                floor: f,
                width_m: 2.0,
                stairs_to: None,
                teleport: false,
            });
        }
        if let Some(command) = super::app::exit_command(cmd_ba) {
            portals.push(PortalGeom {
                from_room: b.into(),
                to_room: a.into(),
                command,
                x_m: x,
                y_m: y,
                floor: f,
                width_m: 2.0,
                stairs_to: None,
                teleport: false,
            });
        }
    };
    #[allow(clippy::too_many_arguments)]
    let link_stair = |portals: &mut Vec<PortalGeom>,
                      a: &str,
                      b: &str,
                      cmd_ab: &str,
                      cmd_ba: &str,
                      ax: f64,
                      ay: f64,
                      f_a: i64,
                      bx: f64,
                      by: f64,
                      f_b: i64| {
        if let Some(command) = super::app::exit_command(cmd_ab) {
            portals.push(PortalGeom {
                from_room: a.into(),
                to_room: b.into(),
                command,
                x_m: ax,
                y_m: ay,
                floor: f_a,
                width_m: 2.0,
                stairs_to: Some(f_b),
                teleport: false,
            });
        }
        if let Some(command) = super::app::exit_command(cmd_ba) {
            portals.push(PortalGeom {
                from_room: b.into(),
                to_room: a.into(),
                command,
                x_m: bx,
                y_m: by,
                floor: f_b,
                width_m: 2.0,
                stairs_to: Some(f_a),
                teleport: false,
            });
        }
    };

    link_horiz(
        &mut portals,
        "airlock",
        "passage",
        "inner",
        "airlock",
        0.0,
        5.0,
        0,
    );
    link_horiz(
        &mut portals,
        "passage",
        "crew",
        "crew",
        "passage",
        0.0,
        -5.0,
        0,
    );
    link_stair(
        &mut portals,
        "passage",
        "bridge",
        "bridge",
        "passage",
        0.0,
        2.8,
        0,
        0.0,
        0.5,
        1,
    );
    link_stair(
        &mut portals,
        "passage",
        "hold",
        "hold",
        "passage",
        0.0,
        -2.8,
        0,
        0.0,
        3.8,
        -1,
    );
    link_stair(
        &mut portals,
        "hold",
        "engineering",
        "engineering",
        "hold",
        0.0,
        -3.8,
        -1,
        0.0,
        0.5,
        -2,
    );

    (rooms, portals)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample_room(name: &str, entry: &str, tacsim: Option<Value>) -> RoomView {
        let mut amb = std::collections::BTreeMap::new();
        if !entry.is_empty() {
            amb.insert(
                "atlas".into(),
                json!({ "pack": "neighborhood.ceres_freeport", "entry": entry }),
            );
        }
        if let Some(t) = tacsim {
            amb.insert("tacsim".into(), t);
        }
        RoomView {
            id: "#100".into(),
            name: name.to_string(),
            zone: None,
            desc: "A busy deck.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: amb,
        }
    }

    /// Real `build_port_trade_frame` fixture matching `crates/tacsim/src/client_sync.rs:1280-1347`
    /// and `crates/tacsim/src/port/ship.rs:1593-1773`.
    fn live_port_trade_fixture() -> Value {
        json!({
            "schema": { "id": "port.trade", "version": 1 },
            "enabled": true,
            "venue": "ceres",
            "port_name": "Ceres Freeport",
            "aboard_docked_port": null,
            "balance_minor": 150_000,
            "balance_text": "1,500.00cr",
            "listings": [
                {
                    "id": 42,
                    "side": "ask",
                    "good": "volatiles",
                    "good_label": "water ice",
                    "vendor_name": "Occator W&P",
                    "is_personal": false,
                    "funded": true,
                    "unit_price_minor": 10_000,
                    "price_text": "100.00cr",
                    "available_qty": 50
                },
                {
                    "id": 43,
                    "side": "bid",
                    "good": "metals",
                    "good_label": "metal concentrate",
                    "vendor_name": "Freeport Exchange",
                    "is_personal": false,
                    "funded": true,
                    "unit_price_minor": 21_000,
                    "price_text": "210.00cr",
                    "available_qty": 30
                }
            ],
            "next_after": 99,
            "open_quotes": [],
            "ship": {
                "hull_id": "#401",
                "hull_name": "Salt Moth",
                "mark": "FPC-D-0401",
                "unit": "tacsim.unit.dray",
                "class": "hauler",
                "docked": true,
                "port": "ceres_freeport",
                "standing": "charter",
                "sales": 1,
                "buyout_minor": 12_000_000,
                "buyout_text": "120,000.00cr",
                "stowage": {
                    "cargo_kg": 4_000,
                    "cargo_limit_kg": 100_000,
                    "cargo_l": 1_600,
                    "cargo_limit_l": 120_000,
                    "tank_kg": 40_000,
                    "tank_limit_kg": 80_000,
                    "stores_days": 20,
                    "stores_limit_days": 120,
                    "items": [
                        { "good": "metals", "qty": 4 }
                    ]
                }
            },
            "berth": {
                "port_entry": "ceres_freeport",
                "docked_count": 2,
                "docked_hulls": [
                    { "id": "#401", "name": "Salt Moth", "mark": "FPC-D-0401", "unit": "tacsim.unit.dray" },
                    { "id": "#402", "name": "Copperfinch", "mark": "FPC-D-0402", "unit": "tacsim.unit.corvette" }
                ],
                "own_hull": "#401",
                "own_hull_name": "Salt Moth",
                "own_hull_docked_here": true
            },
            "simulator": null
        })
    }

    #[test]
    fn walking_across_threshold_emits_canonical_exit_command() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_room(
            &sample_room("Port Watch Arrivals", "room.c03_arrivals", None),
            Some("Pilot"),
        );

        // Walk North (heading 0) from c03_arrivals center (125, 152.5) through the north doorway (y = 165) into c05_registry!
        let mut emitted = Vec::new();
        for i in 0..16 {
            let t = now + Duration::from_millis(250 * i);
            let out = st.handle_key(Key::Char('w'), false, false, &[], t);
            emitted.extend(out.commands);
        }
        assert_eq!(emitted, vec!["goto n".to_string()]);
    }

    /// A real `port.trade` frame (48e L8, clients:G3): tacsim's
    /// `port_trade_frame_matches_the_clients_shared_fixture` holds it to the
    /// live shape; the web decodes the same file.
    const PORT_TRADE_FIXTURE: &str =
        include_str!("../../../../web/src/lib/fixtures/port/port_trade.json");
    /// The real `goods` pack (48e L8, clients:G1).
    const GOODS_PACK: &str = include_str!("../../../tacsim/content/market/goods.json");

    fn trade_fixture() -> Value {
        serde_json::from_str(PORT_TRADE_FIXTURE).expect("the port.trade fixture parses")
    }

    fn first_listing<'a>(frame: &'a Value, side: &str) -> &'a Value {
        frame["listings"]
            .as_array()
            .and_then(|rows| rows.iter().find(|r| r["side"] == side))
            .expect("the fixture carries a listing on that side")
    }

    #[test]
    fn port_trade_fixture_fills_the_board_wallet_hold_and_quotes() {
        let frame = trade_fixture();
        let mut st = PortWalkState::new();
        let _ = st.observe_port_trade(&frame, Instant::now());
        let listings = frame["listings"].as_array().expect("listings");
        let asks = listings.iter().filter(|r| r["side"] == "ask").count();
        let bids = listings.iter().filter(|r| r["side"] == "bid").count();
        assert!(asks > 0 && bids > 0, "the fixture has both sides");
        assert_eq!(st.asks.len(), asks);
        assert_eq!(st.bids.len(), bids);
        let ask = first_listing(&frame, "ask");
        assert_eq!(Some(st.asks[0].listing_id), ask["id"].as_i64());
        assert_eq!(st.asks[0].quantity, ask["available_qty"].as_i64());
        assert_eq!(
            st.asks[0].good_name,
            ask["good_label"].as_str().expect("good_label")
        );
        assert_eq!(st.credits_minor(), frame["balance_minor"].as_i64());
        let stow = &frame["ship"]["stowage"];
        assert_eq!(
            Some(st.stowage().max_cargo_kg),
            stow["cargo_limit_kg"].as_i64()
        );
        assert_eq!(
            Some(st.stowage().max_reaction_kg),
            stow["tank_limit_kg"].as_i64()
        );
        assert_eq!(
            Some(st.stowage().max_stores_days),
            stow["stores_limit_days"].as_i64()
        );
        assert_eq!(
            st.cargo_lots.len(),
            stow["items"].as_array().map_or(0, Vec::len)
        );
        assert!(
            !st.cargo_lots.is_empty(),
            "the fixture's hold carries a line"
        );
        assert_eq!(
            st.own_quotes.len(),
            frame["open_quotes"].as_array().map_or(0, Vec::len)
        );
        assert!(
            !st.own_quotes.is_empty(),
            "the fixture carries an open quote"
        );
    }

    #[test]
    fn one_click_quote_and_sell_use_live_client_sync_schema_and_equals_syntax() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let _ = st.observe_port_trade(&live_port_trade_fixture(), now);

        assert_eq!(st.credits_minor(), Some(150_000));
        assert_eq!(st.stowage().cargo_kg, 4_000);
        assert_eq!(st.stowage().max_cargo_kg, 100_000);
        assert!((st.stowage().cargo_m3 - 1.6).abs() < 1e-6);
        assert!((st.stowage().max_cargo_m3 - 120.0).abs() < 1e-6);
        assert_eq!(st.stowage().reaction_kg, 40_000);
        assert_eq!(st.stowage().max_reaction_kg, 80_000);
        assert_eq!(st.asks.len(), 1);
        assert_eq!(st.bids.len(), 1);
        assert_eq!(st.cargo_lots.len(), 1);
        assert_eq!(st.trade_next_after, Some(99));

        st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
        // Pressing `s` on Buy tab does NOT buy (`SSH-M-05`)
        assert!(
            st.handle_key(Key::Char('s'), false, false, &[], now)
                .commands
                .is_empty()
        );
        // Pressing `b` or `Enter` twice emits `+market/quote <id>=<qty>` (`C-20`)
        let _ = st.handle_key(Key::Char('b'), false, false, &[], now);
        let buy_out = st.handle_key(Key::Char('b'), false, false, &[], now);
        assert_eq!(buy_out.commands, vec!["+market/quote 42=5"]);

        // Matching live `open_quotes` arrives -> auto-emits `+market/accept 77` ONCE in `pending_orders`!
        let _ = st.observe_port_trade(
            &json!({
                "open_quotes": [
                    {
                        "quote_id": 77,
                        "listing_id": 42,
                        "good": "volatiles",
                        "market": "ceres",
                        "quantity": 5,
                        "unit_price_minor": 10_000
                    }
                ]
            }),
            now + Duration::from_millis(200),
        );
        assert_eq!(st.take_orders(), vec!["+market/accept 77"]);
        assert!(st.take_orders().is_empty());

        // Switch to Sell Bids tab: pressing `b` does NOT sell (`SSH-M-05`), pressing `s` emits `+market/sell <id>=<qty>` (`C-20`)
        let _ = st.handle_key(Key::Right, false, false, &[], now);
        assert!(
            st.handle_key(Key::Char('b'), false, false, &[], now)
                .commands
                .is_empty()
        );
        // Set qty preset to Max Fit (index 4): held is 4 -> sells 4!
        st.qty_preset_idx = 4;
        let sell_out = st.handle_key(Key::Char('s'), false, false, &[], now);
        assert_eq!(sell_out.commands, vec!["+market/sell 43=4"]);

        // With 0 cargo held, Max Fit refuses locally instead of sending qty 1 (`SSH-M-05`)
        st.cargo_lots.clear();
        let zero_sell = st.handle_key(Key::Char('s'), false, false, &[], now);
        assert!(zero_sell.commands.is_empty());
    }

    /// B-493: a bid whose buyer has no money comes with nothing to sell into it. It is not filled.
    #[test]
    fn a_bid_with_no_money_behind_it_is_marked_and_says_why_nothing_sells() {
        let mut frame = live_port_trade_fixture();
        frame["listings"][1]["available_qty"] = json!(0);
        frame["listings"][1]["funded"] = json!(false);
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let _ = st.observe_port_trade(&frame, now);
        st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
        let _ = st.handle_key(Key::Right, false, false, &[], now);
        let sell = st.handle_key(Key::Char('s'), false, false, &[], now);
        assert!(sell.commands.is_empty(), "{:?}", sell.commands);
        assert_eq!(
            st.drawer_log.back().map(String::as_str),
            Some("[SELL] Bid #43 is not buying right now: the buyer cannot pay, or takes no more.")
        );
        let backend = ratatui::backend::TestBackend::new(96, 24);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw trade drawer");
        let cells = term.backend().buffer().content.iter();
        let drawn = cells.map(|c| c.symbol()).collect::<String>();
        assert!(drawn.contains("(unfunded)"), "{drawn}");
    }

    #[test]
    fn tacsim_content_sends_op_pack_without_manifest_storm_and_loads_real_packs() {
        let mut st = PortWalkState::new();
        // 1. Manifest arrives with 20+ packs (including goods, ceres, dray, stickney)
        let manifest = json!({
            "op": "manifest",
            "packs": [
                { "id": "arena.proving_ground", "category": "arena" },
                { "id": "goods", "category": "market" },
                { "id": "neighborhood.ceres_freeport", "category": "neighborhood" },
                { "id": "neighborhood.stickney_yards", "category": "neighborhood" },
                { "id": "dray", "category": "unit" }
            ]
        });
        let q1 = st.observe_tacsim_content(&manifest);
        assert!(!q1.is_empty());
        for (feed, params) in &q1 {
            assert_eq!(feed, TACSIM_CONTENT_FEED);
            assert_eq!(params.get("op").and_then(Value::as_str), Some("pack"));
            assert!(params.get("id").and_then(Value::as_str).is_some());
        }
        // Receiving the manifest a second time MUST NOT storm duplicate requests (`C-18`)
        let q2 = st.observe_tacsim_content(&manifest);
        assert!(
            q2.is_empty(),
            "duplicate manifest must not re-request packs: {q2:?}"
        );

        // 2. Real `goods.json` pack decodes `goods[]` and `measures["si.mass_kg"]` (`C-18`)
        let _ = st.observe_tacsim_content(&json!({
            "op": "pack",
            "found": true,
            "id": "goods",
            "category": "market",
            "json": serde_json::to_string(&json!({
                "goods": [{
                    "id": "rare_alloy",
                    "label": "Rare Alloy Ingot",
                    "measures": { "si.mass_kg": 1500, "si.volume_l": 500 }
                }]
            })).unwrap()
        }));
        assert_eq!(
            st.lookup_goods_meta("rare_alloy"),
            ("Rare Alloy Ingot".to_string(), 1500, 500)
        );

        // 3. Entering non-Ceres port (`neighborhood.stickney_yards`) + receiving its pack switches geometry (`SSH-C-02`)
        st.observe_room(
            &RoomView {
                id: "#500".into(),
                name: "Republic Customs Hall".into(),
                zone: None,
                desc: "Stickney customs.".into(),
                contents: Vec::new(),
                exits: Vec::new(),
                ambient: std::collections::BTreeMap::from([(
                    "atlas".into(),
                    json!({ "pack": "neighborhood.stickney_yards", "entry": "room.p03_customs" }),
                )]),
            },
            Some("Pilot"),
        );
        let stickney_q = st.drain_pack_queries(&[TACSIM_CONTENT_FEED.to_string()]);
        assert_eq!(
            stickney_q,
            vec![(
                TACSIM_CONTENT_FEED.to_string(),
                json!({ "op": "pack", "id": "neighborhood.stickney_yards" })
            )]
        );
        let _ = st.observe_tacsim_content(&json!({
            "op": "pack",
            "found": true,
            "id": "neighborhood.stickney_yards",
            "category": "neighborhood",
            "json": serde_json::to_string(&json!({
                "entries": {
                    "room.p03_customs": {
                        "kind": "room",
                        "def": {
                            "name": "Republic Customs Hall",
                            "footprint": { "rect": [[100, 140], [130, 165]] },
                            "surface": { "floor": ["structure.yard_rim", 1] }
                        }
                    },
                    "room.p04_concourse": {
                        "kind": "room",
                        "def": {
                            "name": "Yard Concourse",
                            "footprint": { "rect": [[130, 140], [170, 165]] },
                            "surface": { "floor": ["structure.yard_rim", 1] }
                        }
                    },
                    "exit.p03_p04": {
                        "kind": "exit",
                        "def": {
                            "from": "room.p03_customs",
                            "to": "room.p04_concourse",
                            "names": ["Concourse <C>;c;concourse", "Customs <CH>;ch;customs"],
                            "portal": { "mode": "door" }
                        }
                    }
                }
            })).unwrap()
        }));
        assert_eq!(st.rooms.len(), 2);
        assert_eq!(st.active_location_key, "room.p03_customs");
        assert_eq!(
            st.first_bfs_step("room.p03_customs", "room.p04_concourse"),
            Some(("goto c".to_string(), "room.p04_concourse".to_string()))
        );
    }

    #[test]
    fn one_click_quote_verifies_price_and_emits_accept() {
        let mut frame = trade_fixture();
        frame["open_quotes"] = json!([]);
        let ask = first_listing(&frame, "ask").clone();
        let ask_id = ask["id"].as_i64().expect("ask id");
        let price = ask["unit_price_minor"].as_i64().expect("ask price");
        let want = 5.min(ask["available_qty"].as_i64().expect("qty").max(1));
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let _ = st.observe_port_trade(&frame, now);
        st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
        let _ = st.handle_key(Key::Enter, false, false, &[], now);
        let buy_out = st.handle_key(Key::Enter, false, false, &[], now);
        // The quantity rides right of `=`: `+market/quote 42 5` quotes one unit.
        assert_eq!(
            buy_out.commands,
            vec![format!("+market/quote {ask_id}={want}")]
        );

        // The live quote arrives in `open_quotes` at the shown price: accept it.
        frame["open_quotes"] = json!([{
            "quote_id": 77, "listing_id": ask_id, "good": ask["good"], "market": "m",
            "quantity": want, "unit_price_minor": price, "total_minor": price * want,
            "price_text": "", "total_text": "", "expires_at": 0
        }]);
        let _ = st.observe_port_trade(&frame, now + Duration::from_millis(200));
        assert_eq!(st.take_orders(), vec!["+market/accept 77"]);
    }

    #[test]
    fn selling_into_a_bid_puts_the_quantity_right_of_equals() {
        let mut frame = trade_fixture();
        let bid = first_listing(&frame, "bid").clone();
        let bid_id = bid["id"].as_i64().expect("bid id");
        let bid_good = bid["good"].as_str().expect("bid good").to_string();
        // Stock the ship's hold with the bid's good so the local zero-held guard (`SSH-M-05`) permits selling.
        frame["ship"]["stowage"]["items"] = json!([{ "good": bid_good, "qty": 5 }]);
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let _ = st.observe_port_trade(&frame, now);
        st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
        let _ = st.handle_key(Key::Right, false, false, &[], now);
        let out = st.handle_key(Key::Enter, false, false, &[], now);
        assert_eq!(out.commands.len(), 1);
        let line = &out.commands[0];
        let qty = line
            .strip_prefix(&format!("+market/sell {bid_id}="))
            .unwrap_or_else(|| panic!("`+market/sell <id>=<qty>`, got {line}"));
        assert!(qty.parse::<u64>().is_ok(), "a bare quantity: {line}");
    }

    #[test]
    fn content_manifest_asks_each_pack_once_with_op_pack_and_reads_goods() {
        let mut st = PortWalkState::new();
        // The goods pack sits well past the first sixteen manifest rows.
        let mut packs: Vec<Value> = (0..40)
            .map(|i| json!({ "id": format!("cast.c{i}"), "category": "cast", "sha256": "x" }))
            .collect();
        packs.push(json!({ "id": "goods", "category": "market", "sha256": "x" }));
        packs.push(json!({ "id": "neighborhood.ceres_freeport", "category": "neighborhood", "sha256": "x" }));
        let manifest = json!({ "op": "manifest", "packs": packs });
        let asked = st.observe_tacsim_content(&manifest);
        assert_eq!(
            asked,
            vec![
                (
                    TACSIM_CONTENT_FEED.to_string(),
                    json!({ "op": "pack", "id": "goods" })
                ),
                (
                    TACSIM_CONTENT_FEED.to_string(),
                    json!({ "op": "pack", "id": "neighborhood.ceres_freeport" })
                ),
            ]
        );
        assert!(
            st.observe_tacsim_content(&manifest).is_empty(),
            "a second manifest asks for nothing already asked for"
        );
        assert!(
            st.observe_tacsim_content(&json!({ "op": "pack", "found": false, "id": "goods" }))
                .is_empty()
        );
        let reply = json!({ "op": "pack", "found": true, "id": "goods", "json": GOODS_PACK });
        assert!(st.observe_tacsim_content(&reply).is_empty());
        assert_eq!(
            st.goods_meta.get("metals"),
            Some(&("metal concentrate".to_string(), 1000, 400))
        );
    }

    #[test]
    fn ship_stairs_do_not_ping_pong_between_floors() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_room(
            &sample_room(
                "Salt Moth - Central Passage",
                "",
                Some(json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "passage",
                    "hull_name": "Salt Moth",
                    "docked": true
                })),
            ),
            Some("Pilot"),
        );
        assert_eq!(st.active_location_key, "passage");
        assert_eq!(st.you_floor, 0);

        // Walk North toward the bridge ladder at (0, 2.8)
        for i in 0..3 {
            let _ = st.handle_key(
                Key::Char('w'),
                false,
                false,
                &[],
                now + Duration::from_millis(250 * i),
            );
        }
        assert_eq!(st.active_location_key, "bridge");
        assert_eq!(st.you_floor, 1);

        // Stepping zero / idling or continuing forward MUST NOT ping-pong back to floor 0 (`SSH-C-02`)!
        let cmds = st.tick(Duration::from_millis(50), now + Duration::from_millis(800));
        assert!(cmds.is_empty());
        assert_eq!(st.active_location_key, "bridge");
        assert_eq!(st.you_floor, 1);
    }

    #[test]
    fn occupants_and_escape_sanitization_and_speech_bubble_bound() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let mut amb = std::collections::BTreeMap::new();
        amb.insert(
            "atlas".into(),
            json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c01_berth_gallery" }),
        );
        amb.insert(
            "occupants".into(),
            json!({
                "npcs": ["#11"],
                "dormant": ["#12"],
                "players": ["#13"],
                "things": ["#14"]
            }),
        );
        st.observe_room(
            &RoomView {
                id: "#201".into(),
                name: "Visiting \x1b]52;c;ZGF0YQ==\x07Berth Gallery".into(),
                zone: None,
                desc: "Glass gallery.".into(),
                contents: vec![
                    ObjRef {
                        id: "#11".into(),
                        name: "Henrik\x1b[31m".into(),
                    },
                    ObjRef {
                        id: "#12".into(),
                        name: "Dormant Clerk".into(),
                    },
                    ObjRef {
                        id: "#13".into(),
                        name: "Kira\x1b_Ga=t;AAAA\x1b\\".into(),
                    },
                    ObjRef {
                        id: "#14".into(),
                        name: "Berth Board".into(),
                    },
                ],
                exits: Vec::new(),
                ambient: amb,
            },
            Some("Pilot"),
        );
        assert_eq!(st.room_title, "Visiting Berth Gallery");
        assert_eq!(
            st.actors.len(),
            2,
            "dormant NPC and inanimate thing excluded"
        );
        assert_eq!(st.actors[0].name, "Henrik");
        assert!(st.actors[0].npc);
        assert_eq!(st.actors[1].name, "Kira");
        assert!(!st.actors[1].npc);

        // Speech bubbles stay bounded <= 64 even when StationWalk tick() never runs (`SSH-H-03`).
        for i in 0..120 {
            let act = ObjRef {
                id: format!("#{i}"),
                name: format!("Speaker{i}"),
            };
            st.observe_narrative(
                NarrativeKind::Say,
                Some(&act),
                &format!("\x1b[31mMessage {i} {}", "x".repeat(200)),
                now + Duration::from_millis(i as u64),
            );
        }
        assert!(st.speech_bubbles.len() <= MAX_SPEECH_BUBBLES);
        for (txt, _) in st.speech_bubbles.values() {
            assert!(!txt.contains('\x1b'));
            assert!(txt.chars().count() <= MAX_SPEECH_CHARS);
        }
    }

    #[test]
    fn drawer_log_retains_long_answers_and_sailing_uses_canonical_ports() {
        let mut st = PortWalkState::new();
        st.open_drawer(PortDrawerKind::Industry, &[], &mut Vec::new());
        let history_25 = (0..25)
            .map(|w| format!("Week {w:02}: volatiles 100.00cr"))
            .collect::<Vec<_>>()
            .join("\n");
        st.show_in_drawer(&history_25);
        assert_eq!(st.drawer_log.len(), 25, "all 25 lines kept");

        // Canonical ports (`H-40`) plus lane extraction venues (`clients:G7`) — no invalid legacy slugs.
        let ports = st.sailing_ports();
        let ids: Vec<&str> = ports.iter().map(|port| port.venue.as_str()).collect();
        for major in ["ceres", "stickney", "luna", "deimos", "titan"] {
            assert!(ids.contains(&major), "missing canonical port {major}");
        }
        for invalid in ["vesta", "pallas", "hygiea", "juno"] {
            assert!(!ids.contains(&invalid), "unexpected legacy slug {invalid}");
        }
    }

    /// The ports and their names are in the file that the server's own test writes for
    /// the clients (doc 53 unit CL.6). The terminal types them, so they are compared with it here.
    #[test]
    fn the_ports_are_the_servers() {
        let reference: Value = serde_json::from_str(include_str!(
            "../../../../web/src/lib/tacsim/reference.json"
        ))
        .expect("the clients' reference data parses");
        let served: Vec<(&str, &str)> = reference["ports"]
            .as_object()
            .expect("ports")
            .iter()
            .map(|(id, port)| (id.as_str(), port["name"].as_str().expect("a name")))
            .collect();
        let mut destinations: Vec<(&str, &str)> = super::super::quests::KNOWN_DESTINATIONS
            .iter()
            .map(|(id, name, _)| (*id, *name))
            .collect();
        destinations.sort_unstable();
        assert_eq!(destinations, served);
    }

    #[test]
    fn bridge_helm_interaction_triggers_cockpit_handoff() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_room(
            &sample_room(
                "Salt Moth - Bridge",
                "",
                Some(json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": false
                })),
            ),
            Some("Pilot"),
        );
        // Walk forward toward helm couch at y = 7.8 and press `e`
        for i in 0..4 {
            let _ = st.handle_key(
                Key::Char('w'),
                false,
                false,
                &[],
                now + Duration::from_millis(50 * i),
            );
        }
        let out = st.handle_key(
            Key::Char('e'),
            false,
            false,
            &[],
            now + Duration::from_millis(300),
        );
        assert!(out.enter_helm_cockpit);
        assert_eq!(out.commands, vec!["+helm/station command"]);
        assert!(st.seated_at_helm());
    }

    #[test]
    fn doc48_jobs_and_industry_drawers_cycle_and_emit_registered_verbs() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.open_drawer(PortDrawerKind::Jobs, &[], &mut Vec::new());
        let jobs_out = st.handle_key(Key::Enter, false, false, &[], now);
        assert_eq!(jobs_out.commands, [""; 0]);
        assert_eq!(jobs_out.open_jobs, Some((JobsTab::Board, None)));

        let locker_out = st.handle_key(Key::Char('o'), false, false, &[], now);
        assert_eq!(locker_out.commands, vec!["+locker/open"]);

        let _ = st.handle_key(Key::Tab, false, false, &[], now);
        assert_eq!(st.drawer, Some(PortDrawerKind::Industry));
        let _ = st.handle_key(Key::Down, false, false, &[], now);
        let _ = st.handle_key(Key::Down, false, false, &[], now);
        let hist_out = st.handle_key(Key::Enter, false, false, &[], now);
        let list = Some((ExchangeTab::History, Some("volatiles".to_string())));
        assert_eq!((hist_out.commands.len(), hist_out.open_list), (0, list));
    }

    #[test]
    fn kitty_arrow_repeat_and_strafe_and_server_location_sync_behave_cleanly() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_room(
            &sample_room("Port Watch Arrivals", "room.c03_arrivals", None),
            Some("Pilot"),
        );
        let y0 = st.you_y;

        // `SSH-M-01`: Under `arrows_held = true`, pressing `Key::Up` starts continuous hold
        // without double discrete jumping, and `Key::Repeat(Arrow::Up)` is suppressed.
        let _ = st.handle_key(Key::Up, true, true, &[], now);
        assert_eq!(st.held_fwd, 1);
        assert!(
            (st.you_y - y0).abs() < 1e-6,
            "hold start must not double-step before tick"
        );
        let _ = st.handle_key(
            Key::Repeat(Arrow::Up),
            true,
            true,
            &[],
            now + Duration::from_millis(50),
        );
        assert!(
            (st.you_y - y0).abs() < 1e-6,
            "Key::Repeat(Arrow::Up) must not double-step under Kitty hold mode"
        );
        let _ = st.handle_key(
            Key::Release(Arrow::Up),
            true,
            true,
            &[],
            now + Duration::from_millis(100),
        );
        assert_eq!(st.held_fwd, 0);

        // `SSH-M-01`: `q`/`x` wire cleanly to `held_strafe` when `letters_held = true`
        let _ = st.handle_key(
            Key::Char('q'),
            true,
            true,
            &[],
            now + Duration::from_millis(120),
        );
        assert_eq!(st.held_strafe, -1);
        let _ = st.handle_key(
            Key::CharRelease('q'),
            true,
            true,
            &[],
            now + Duration::from_millis(160),
        );
        assert_eq!(st.held_strafe, 0);

        // `SSH-M-02`: crossing a portal emits the exit command while leaving
        // `server_location_key` at the unconfirmed room until `observe_room` confirms!
        let mut emitted = Vec::new();
        for i in 0..16 {
            let out = st.handle_key(
                Key::Char('w'),
                false,
                false,
                &[],
                now + Duration::from_millis(250 * (i + 1)),
            );
            emitted.extend(out.commands);
        }
        assert_eq!(emitted, vec!["goto n".to_string()]);
        assert_eq!(st.active_location_key, "room.c05_registry");
        assert_eq!(
            st.server_location_key, "room.c03_arrivals",
            "server_location_key must wait for authoritative OutputEvent::Room"
        );
    }

    #[test]
    fn sailing_dock_clears_stale_venue_manifest_uses_explicit_op_and_uncached_move_preserves_entry()
    {
        let mut st = PortWalkState::new();
        let now = Instant::now();

        // 1. `ensure_queries` sends explicit `{"op": "manifest"}` to `tacsim.content`
        let mut init_q = Vec::new();
        st.ensure_queries(&[TACSIM_CONTENT_FEED.to_string()], &mut init_q);
        assert_eq!(
            init_q,
            vec![(TACSIM_CONTENT_FEED.to_string(), json!({ "op": "manifest" }))]
        );

        // 2. Docked at Ceres (`venue: "ceres"`), then undock into space (`venue: null`),
        // select `stickney` in Sailing drawer, and press `d` -> emits `+helm/dock stickney` (`H-40`)
        let _ = st.observe_port_trade(&live_port_trade_fixture(), now);
        assert_eq!(st.current_venue.as_deref(), Some("ceres"));
        st.observe_room(
            &sample_room(
                "Salt Moth - Bridge",
                "",
                Some(json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": false
                })),
            ),
            Some("Pilot"),
        );
        let _ = st.observe_port_trade(
            &json!({ "venue": null, "port_name": null }),
            now + Duration::from_secs(1),
        );
        assert_eq!(st.current_venue, None);
        st.open_drawer(PortDrawerKind::Sailing, &[], &mut Vec::new());
        let _ = st.handle_key(Key::Down, false, false, &[], now);
        let _ = st.handle_key(Key::Up, false, false, &[], now);
        let dock_out = st.handle_key(Key::Char('d'), false, false, &[], now);
        assert_eq!(dock_out.commands, vec!["+helm/dock stickney"]);

        // 3. Moving between two rooms of an uncached non-Ceres port BEFORE its pack arrives
        // preserves the latest `atlas_entry` and snaps to it once the pack loads.
        st.observe_room(
            &RoomView {
                id: "#500".into(),
                name: "Republic Customs Hall".into(),
                zone: None,
                desc: "Customs.".into(),
                contents: Vec::new(),
                exits: Vec::new(),
                ambient: std::collections::BTreeMap::from([(
                    "atlas".into(),
                    json!({ "pack": "neighborhood.stickney_yards", "entry": "room.p03_customs" }),
                )]),
            },
            Some("Pilot"),
        );
        assert_eq!(st.server_location_key, "room.p03_customs");
        st.observe_room(
            &RoomView {
                id: "#501".into(),
                name: "Yard Concourse".into(),
                zone: None,
                desc: "Concourse.".into(),
                contents: Vec::new(),
                exits: Vec::new(),
                ambient: std::collections::BTreeMap::from([(
                    "atlas".into(),
                    json!({ "pack": "neighborhood.stickney_yards", "entry": "room.p04_concourse" }),
                )]),
            },
            Some("Pilot"),
        );
        assert_eq!(st.server_location_key, "room.p04_concourse");
        let _ = st.observe_tacsim_content(&json!({
            "op": "pack",
            "found": true,
            "id": "neighborhood.stickney_yards",
            "category": "neighborhood",
            "json": serde_json::to_string(&json!({
                "entries": {
                    "room.p03_customs": {
                        "kind": "room",
                        "def": {
                            "name": "Republic Customs Hall",
                            "footprint": { "rect": [[100, 140], [130, 165]] },
                            "surface": { "floor": ["structure.yard_rim", 1] }
                        }
                    },
                    "room.p04_concourse": {
                        "kind": "room",
                        "def": {
                            "name": "Yard Concourse",
                            "footprint": { "rect": [[130, 140], [170, 165]] },
                            "surface": { "floor": ["structure.yard_rim", 1] }
                        }
                    }
                }
            })).unwrap()
        }));
        assert_eq!(st.server_location_key, "room.p04_concourse");
        assert_eq!(st.active_location_key, "room.p04_concourse");
    }

    #[test]
    fn pending_quote_requires_fresh_exact_listing_quantity_and_authorized_total() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let mut initial = live_port_trade_fixture();
        // Seed a pre-existing quote on the exact same listing & qty BEFORE `+market/quote` is sent.
        initial["open_quotes"] = json!([
            {
                "quote_id": 70,
                "listing_id": 42,
                "good": "volatiles",
                "market": "ceres",
                "quantity": 5,
                "unit_price_minor": 10_000,
                "total_minor": 50_000
            }
        ]);
        let _ = st.observe_port_trade(&initial, now);
        st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
        let _ = st.handle_key(Key::Char('b'), false, false, &[], now);
        let buy = st.handle_key(Key::Char('b'), false, false, &[], now);
        assert_eq!(buy.commands, vec!["+market/quote 42=5"]);
        assert!(st.pending_quote.is_some());

        // Pre-existing quote (#70), missing listing_id (#71), and wrong quantity (#72) must ALL be ignored.
        let _ = st.observe_port_trade(
            &json!({
                "open_quotes": [
                    {
                        "quote_id": 70,
                        "listing_id": 42,
                        "good": "volatiles",
                        "quantity": 5,
                        "unit_price_minor": 10_000,
                        "total_minor": 50_000
                    },
                    {
                        "quote_id": 71,
                        "good": "volatiles",
                        "quantity": 5,
                        "unit_price_minor": 10_000,
                        "total_minor": 50_000
                    },
                    {
                        "quote_id": 72,
                        "listing_id": 42,
                        "good": "volatiles",
                        "quantity": 2,
                        "unit_price_minor": 10_000,
                        "total_minor": 20_000
                    }
                ]
            }),
            now + Duration::from_millis(100),
        );
        assert!(
            st.take_orders().is_empty(),
            "stale, wildcard-listing, and mismatched-qty quotes must never be accepted"
        );
        assert!(st.pending_quote.is_some());

        // A fresh quote matching exact listing_id, exact quantity, and total <= authorized IS accepted.
        let _ = st.observe_port_trade(
            &json!({
                "open_quotes": [
                    {
                        "quote_id": 70,
                        "listing_id": 42,
                        "good": "volatiles",
                        "quantity": 5,
                        "unit_price_minor": 10_000,
                        "total_minor": 50_000
                    },
                    {
                        "quote_id": 74,
                        "listing_id": 42,
                        "good": "volatiles",
                        "quantity": 5,
                        "unit_price_minor": 10_000,
                        "total_minor": 50_000
                    }
                ]
            }),
            now + Duration::from_millis(200),
        );
        assert_eq!(st.take_orders(), vec!["+market/accept 74"]);
        assert!(st.pending_quote.is_none());

        // A fresh exact-listing/qty quote whose total_minor exceeds authorized_total MUST halt without accepting.
        // The board was read again, and the key let go.
        st.spending = spending::Spending::default();
        let again = now + Duration::from_millis(300);
        let _ = st.handle_key(Key::Char('b'), false, false, &[], again);
        let buy2 = st.handle_key(Key::Char('b'), false, false, &[], again);
        assert_eq!(buy2.commands, vec!["+market/quote 42=5"]);
        let _ = st.observe_port_trade(
            &json!({
                "open_quotes": [
                    {
                        "quote_id": 75,
                        "listing_id": 42,
                        "good": "volatiles",
                        "quantity": 5,
                        "unit_price_minor": 10_000,
                        "total_minor": 55_000
                    }
                ]
            }),
            now + Duration::from_millis(400),
        );
        assert!(st.take_orders().is_empty());
        assert!(
            st.pending_quote.is_none(),
            "total exceeding authorized_total must clear pending_quote instead of accepting"
        );
    }

    #[test]
    fn installing_neighborhood_pack_rebuilds_desks_and_occupants_on_real_floor() {
        let mut st = PortWalkState::new();
        let mut amb = std::collections::BTreeMap::new();
        amb.insert(
            "atlas".into(),
            json!({ "pack": "neighborhood.stickney_yards", "entry": "room.p03_customs" }),
        );
        amb.insert(
            "occupants".into(),
            json!({ "npcs": ["#91"], "dormant": [], "players": [], "things": [] }),
        );
        st.observe_room(
            &RoomView {
                id: "#500".into(),
                name: "Republic Customs Hall".into(),
                zone: None,
                desc: "Stickney customs.".into(),
                contents: vec![ObjRef {
                    id: "#91".into(),
                    name: "Inspector Vance".into(),
                }],
                exits: Vec::new(),
                ambient: amb,
            },
            Some("Pilot"),
        );

        // Before real pack lands, placeholder geometry puts everything on floor 0 near (0, 0).
        assert_eq!(st.you_floor, 0);
        assert!(!st.interactables.is_empty());
        assert!(st.interactables.iter().all(|it| it.floor == 0));
        assert_eq!(st.actors.len(), 1);
        assert_eq!(st.actors[0].floor, 0);

        // Installing the real neighborhood pack (floor 1, rect [100..130, 140..165]) must
        // IMMEDIATELY rebuild desks AND occupants onto floor 1 inside the real bounds.
        let _ = st.observe_tacsim_content(&json!({
            "op": "pack",
            "found": true,
            "id": "neighborhood.stickney_yards",
            "category": "neighborhood",
            "json": serde_json::to_string(&json!({
                "entries": {
                    "room.p03_customs": {
                        "kind": "room",
                        "def": {
                            "name": "Republic Customs Hall",
                            "footprint": { "rect": [[100, 140], [130, 165]] },
                            "surface": { "floor": ["structure.yard_rim", 1] }
                        }
                    }
                }
            })).unwrap()
        }));

        assert_eq!(st.you_floor, 1);
        assert!((100.0..=130.0).contains(&st.you_x));
        assert!((140.0..=165.0).contains(&st.you_y));
        assert!(
            st.interactables.len() >= 2,
            "expected customs Jobs desk + Inspector Vance NPC interactable"
        );
        for it in &st.interactables {
            assert_eq!(it.floor, 1, "stale placeholder floor on {:?}", it.label);
            assert!(
                (100.0..=130.0).contains(&it.x_m) && (140.0..=165.0).contains(&it.y_m),
                "stale placeholder coords ({}, {}) on {:?}",
                it.x_m,
                it.y_m,
                it.label
            );
        }
        assert_eq!(st.actors.len(), 1);
        assert_eq!(st.actors[0].name, "Inspector Vance");
        assert_eq!(st.actors[0].floor, 1);
        assert!((100.0..=130.0).contains(&st.actors[0].x_m));
        assert!((140.0..=165.0).contains(&st.actors[0].y_m));
    }

    #[test]
    fn interacting_during_unacknowledged_move_keeps_single_flight_and_resumes_on_room_ack() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_room(
            &sample_room("Port Watch Arrivals", "room.c03_arrivals", None),
            Some("Pilot"),
        );

        // Walk North across doorway into `room.c05_registry` -> sends `"goto n"` once.
        let mut emitted = Vec::new();
        for i in 0..16 {
            let out = st.handle_key(
                Key::Char('w'),
                false,
                false,
                &[],
                now + Duration::from_millis(250 * i),
            );
            emitted.extend(out.commands);
        }
        assert_eq!(emitted, vec!["goto n"]);
        assert_eq!(st.active_location_key, "room.c05_registry");
        assert_eq!(st.server_location_key, "room.c03_arrivals");
        assert!(st.pending_move_target.is_some());

        // Pressing `e` while `room.c05_registry` ack is still pending MUST NOT resend `"n"`.
        let panels = vec![PORT_TRADE_FEED.to_string()];
        let press_e = st.handle_key(
            Key::Char('e'),
            false,
            false,
            &panels,
            now + Duration::from_secs(5),
        );
        assert!(
            press_e.commands.is_empty(),
            "must never duplicate an in-flight exit command: {:?}",
            press_e.commands
        );
        assert!(
            st.drawer.is_none(),
            "interaction must wait for authoritative Room acknowledgement"
        );
        assert!(st.pending_interaction.is_some());

        // Once authoritative Room ack for `room.c05_registry` arrives, queued interaction resumes.
        st.observe_room(
            &sample_room("Charter Registry", "room.c05_registry", None),
            Some("Pilot"),
        );
        assert!(st.pending_move_target.is_none());
        assert!(st.pending_interaction.is_none());
        assert!(st.drawer.is_some());
        st.close_drawer();

        // Multi-hop single-flight test: server at `c03_arrivals`, predicted 2 hops away at `c07_exchange`.
        st.observe_room(
            &sample_room("Port Watch Arrivals", "room.c03_arrivals", None),
            Some("Pilot"),
        );
        st.active_location_key = "room.c07_exchange".to_string();
        assert!(st.pending_move_target.is_none());

        let first_hop = st.handle_key(
            Key::Char('e'),
            false,
            false,
            &panels,
            now + Duration::from_secs(6),
        );
        assert_eq!(
            first_hop.commands.len(),
            1,
            "multi-hop interact must send at most ONE movement command in flight"
        );
        let (hop1_cmd, hop1_room) = st
            .first_bfs_step("room.c03_arrivals", "room.c07_exchange")
            .unwrap();
        assert_eq!(first_hop.commands, vec![hop1_cmd]);
        assert!(st.drawer.is_none());

        // Intermediate hop ack dispatches the second hop (still 1 in flight, drawer not yet open).
        st.observe_room(
            &sample_room("Intermediate Concourse", &hop1_room, None),
            Some("Pilot"),
        );
        let (hop2_cmd, hop2_room) = st.first_bfs_step(&hop1_room, "room.c07_exchange").unwrap();
        assert_eq!(hop2_room, "room.c07_exchange");
        assert_eq!(st.take_orders(), vec![hop2_cmd]);
        assert!(st.drawer.is_none());

        // Final Room ack completes the walk and resumes the queued interaction.
        st.observe_room(
            &sample_room("Port Commodity Exchange", "room.c07_exchange", None),
            Some("Pilot"),
        );
        assert!(st.pending_move_target.is_none());
        assert!(st.pending_interaction.is_none());
        assert!(st.drawer.is_some());
    }

    #[test]
    fn missing_pack_found_false_does_not_permanently_mark_loaded_and_retries_on_new_manifest() {
        let mut st = PortWalkState::new();
        let manifest_v1 = json!({
            "op": "manifest",
            "packs": [
                { "id": "goods", "category": "market", "sha256": "aaa111" },
                { "id": "neighborhood.stickney_yards", "category": "neighborhood", "sha256": "bbb111" }
            ]
        });
        let q1 = st.observe_tacsim_content(&manifest_v1);
        assert_eq!(
            q1,
            vec![(
                TACSIM_CONTENT_FEED.to_string(),
                json!({ "op": "pack", "id": "goods" })
            )]
        );

        // Server answers `found: false` (e.g. pack temporarily absent or raced).
        let _ = st.observe_tacsim_content(&json!({
            "op": "pack",
            "found": false,
            "id": "goods"
        }));
        assert!(
            !st.loaded_packs.contains_key("goods"),
            "found:false must NEVER permanently mark a pack as loaded"
        );
        assert!(!st.in_flight_packs.contains("goods"));

        // Repeating the exact same manifest must NOT storm duplicate retries.
        let q_dup = st.observe_tacsim_content(&manifest_v1);
        assert!(q_dup.is_empty(), "same manifest must not storm: {q_dup:?}");

        // A new manifest revision (updated sha256) MUST retry `goods` and load it cleanly!
        let manifest_v2 = json!({
            "op": "manifest",
            "packs": [
                { "id": "goods", "category": "market", "sha256": "aaa222" },
                { "id": "neighborhood.stickney_yards", "category": "neighborhood", "sha256": "bbb111" }
            ]
        });
        let q2 = st.observe_tacsim_content(&manifest_v2);
        assert_eq!(
            q2,
            vec![(
                TACSIM_CONTENT_FEED.to_string(),
                json!({ "op": "pack", "id": "goods" })
            )]
        );
        let _ = st.observe_tacsim_content(&json!({
            "op": "pack",
            "found": true,
            "id": "goods",
            "sha256": "aaa222",
            "category": "market",
            "json": serde_json::to_string(&json!({
                "goods": [{
                    "id": "volatiles",
                    "label": "Water Ice",
                    "measures": { "si.mass_kg": 1000, "si.volume_l": 1000 }
                }]
            })).unwrap()
        }));
        assert_eq!(
            st.loaded_packs.get("goods").map(String::as_str),
            Some("aaa222")
        );
    }

    #[test]
    fn ship_change_or_null_stowage_resets_hold_and_blocks_trade_until_fresh_snapshot() {
        let mut st = PortWalkState::new();
        let now = Instant::now();

        // Fresh state starts unloaded (no fake 100,000 kg defaults).
        assert!(!st.stowage_loaded);

        // Load Ship A (#401, Salt Moth) with 4t metals & 100t hold.
        let _ = st.observe_port_trade(&live_port_trade_fixture(), now);
        assert!(st.stowage_loaded);
        assert_eq!(st.stowage.max_cargo_kg, 100_000);
        assert_eq!(st.cargo_lots.len(), 1);
        assert!(st.max_fit_for_ask(&st.asks[0]) > Some(0));

        // Switch to Ship B (#402, Copperfinch) with `stowage: null` -> MUST wipe Ship A's hold!
        let _ = st.observe_port_trade(
            &json!({
                "ship": {
                    "hull_id": "#402",
                    "hull_name": "Copperfinch",
                    "unit": "tacsim.unit.corvette",
                    "docked": true,
                    "stowage": null
                }
            }),
            now + Duration::from_secs(1),
        );
        assert!(!st.stowage_loaded);
        assert_eq!(st.stowage.cargo_kg, 0);
        assert_eq!(st.stowage.max_cargo_kg, 0);
        assert!(st.cargo_lots.is_empty());
        assert_eq!(st.max_fit_for_ask(&st.asks[0]), None);

        // Max Fit buy and Sell MUST both refuse while stowage is unloaded.
        st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
        st.qty_preset_idx = 4; // Max Fit
        let blocked_buy = st.handle_key(
            Key::Char('b'),
            false,
            false,
            &[],
            now + Duration::from_secs(2),
        );
        assert!(blocked_buy.commands.is_empty());

        let _ = st.handle_key(Key::Right, false, false, &[], now + Duration::from_secs(2));
        let blocked_sell = st.handle_key(
            Key::Char('s'),
            false,
            false,
            &[],
            now + Duration::from_secs(2),
        );
        assert!(blocked_sell.commands.is_empty());

        // Fresh stowage for Ship B (10t hold, 2t metals) re-enables Max Fit and Sell accurately.
        let _ = st.observe_port_trade(
            &json!({
                "ship": {
                    "hull_id": "#402",
                    "hull_name": "Copperfinch",
                    "stowage": {
                        "cargo_kg": 2_000,
                        "cargo_limit_kg": 10_000,
                        "cargo_l": 2_000,
                        "cargo_limit_l": 10_000,
                        "items": [{ "good": "metals", "qty": 2 }]
                    }
                }
            }),
            now + Duration::from_secs(3),
        );
        assert!(st.stowage_loaded);
        let sell_b = st.handle_key(
            Key::Char('s'),
            false,
            false,
            &[],
            now + Duration::from_secs(3),
        );
        assert_eq!(sell_b.commands, vec!["+market/sell 43=2"]);

        // `ship: null` clears active hull and resets stowage.
        let _ = st.observe_port_trade(&json!({ "ship": null }), now + Duration::from_secs(4));
        assert!(!st.stowage_loaded);
        assert!(st.cargo_lots.is_empty());
    }

    #[test]
    fn max_fit_uses_live_goods_catalogue_weights_after_goods_pack_arrives() {
        let mut st = PortWalkState::new();
        let now = Instant::now();

        // Trade frame arrives BEFORE `goods` pack: heavy 30t hauler power plant initially falls back to 1,000 kg.
        let _ = st.observe_port_trade(
            &json!({
                "enabled": true,
                "venue": "ceres",
                "balance_minor": 100_000_000,
                "listings": [
                    {
                        "id": 99,
                        "side": "ask",
                        "good": "tacsim.part.plant.hauler_mk1",
                        "good_label": "hauler power plant",
                        "vendor_name": "Freeport Yard",
                        "unit_price_minor": 100_000,
                        "available_qty": 100
                    }
                ],
                "ship": {
                    "hull_id": "#401",
                    "hull_name": "Salt Moth",
                    "stowage": {
                        "cargo_kg": 4_000,
                        "cargo_limit_kg": 100_000,
                        "cargo_l": 4_000,
                        "cargo_limit_l": 120_000,
                        "items": []
                    }
                }
            }),
            now,
        );
        assert_eq!(st.asks.len(), 1);
        assert_eq!(st.max_fit_for_ask(&st.asks[0]), Some(96));

        // Real `goods` pack lands with 30,000 kg / 30,000 L for `tacsim.part.plant.hauler_mk1`.
        let _ = st.observe_tacsim_content(&json!({
            "op": "pack",
            "found": true,
            "id": "goods",
            "category": "market",
            "json": serde_json::to_string(&json!({
                "goods": [{
                    "id": "tacsim.part.plant.hauler_mk1",
                    "label": "hauler power plant",
                    "measures": { "si.mass_kg": 30_000, "si.volume_l": 30_000 }
                }]
            })).unwrap()
        }));

        // Free hold is 96,000 kg / 116,000 L -> 96,000 / 30,000 = 3 units (NOT 96!).
        assert_eq!(st.asks[0].unit_mass_kg, 30_000);
        assert_eq!(st.asks[0].unit_vol_dm3, 30_000);
        assert_eq!(st.max_fit_for_ask(&st.asks[0]), Some(3));

        // Executing Max Fit buy immediately quotes 3 units, not 96.
        st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
        st.qty_preset_idx = 4; // Max Fit
        let _ = press(&mut st, Key::Char('b'));
        let buy = press(&mut st, Key::Char('b'));
        assert_eq!(buy.commands, vec!["+market/quote 99=3"]);
    }

    #[test]
    fn station_walk_prefixes_goto_and_drops_control_or_bidi_exits() {
        // Direct extract_exit_command checks (`P2-CLIENT-2`).
        assert_eq!(
            extract_exit_command("Pressure Lobby <N>;n;north").as_deref(),
            Some("goto n")
        );
        assert_eq!(
            extract_exit_command("Concourse <C>").as_deref(),
            Some("goto c")
        );
        assert_eq!(
            extract_exit_command("@destroy me").as_deref(),
            Some("goto @destroy me")
        );
        assert_eq!(
            extract_exit_command("Innocent;QUIT").as_deref(),
            Some("goto quit")
        );
        assert_eq!(
            extract_exit_command("Innocent;\"spoofed").as_deref(),
            Some("goto \"spoofed")
        );
        assert_eq!(extract_exit_command("North\nQUIT"), None);
        assert_eq!(extract_exit_command("North\r\n@boot all"), None);
        assert_eq!(extract_exit_command("North;bad\x1b[31m"), None);
        assert_eq!(extract_exit_command("North\u{202E}evil"), None);
        assert_eq!(extract_exit_command("North\u{2028}QUIT"), None);
        assert_eq!(extract_exit_command("   "), None);

        // Built-in layouts must prefix every single portal with `goto `.
        for (_, portals) in [
            builtin_ceres_layout(),
            builtin_ooc_layout(),
            builtin_dray_layout(),
        ] {
            assert!(!portals.is_empty());
            for p in &portals {
                assert!(
                    p.command.starts_with("goto "),
                    "unprefixed built-in portal command: {:?}",
                    p.command
                );
            }
        }

        // Reconciled neighborhood pack with hostile exit names:
        // - raw commands (`@destroy me`, `QUIT`) are prefixed with `goto `
        // - control/BiDi exit names are dropped entirely (never falling back to raw `to_id`)
        let pack = json!({
            "entries": {
                "room.a": {
                    "kind": "room",
                    "def": {
                        "name": "Room A",
                        "footprint": { "rect": [[0, 0], [20, 20]] },
                        "surface": { "floor": ["deck", 0] }
                    }
                },
                "room.b": {
                    "kind": "room",
                    "def": {
                        "name": "Room B",
                        "footprint": { "rect": [[20, 0], [40, 20]] },
                        "surface": { "floor": ["deck", 0] }
                    }
                },
                "room.c": {
                    "kind": "room",
                    "def": {
                        "name": "Room C",
                        "footprint": { "rect": [[0, 20], [20, 40]] },
                        "surface": { "floor": ["deck", 0] }
                    }
                },
                "exit.ab": {
                    "kind": "exit",
                    "def": {
                        "from": "room.a",
                        "to": "room.b",
                        "names": ["Trap;@destroy me", "Back;QUIT"]
                    }
                },
                "exit.ac": {
                    "kind": "exit",
                    "def": {
                        "from": "room.a",
                        "to": "room.c",
                        "names": ["Bad\nQUIT", "Bad\u{202E}Back"]
                    }
                }
            }
        });
        let (_, portals) = parse_neighborhood_pack(&pack).expect("neighborhood parses");
        assert_eq!(portals.len(), 2, "control/BiDi exits must be dropped");
        assert_eq!(portals[0].command, "goto @destroy me");
        assert_eq!(portals[1].command, "goto quit");

        // Unit interior pack with hostile names & control chars behaves identically.
        let unit_pack = json!({
            "entries": {
                "unit.test": {
                    "kind": "unit",
                    "def": {
                        "interior": {
                            "rooms": [
                                { "id": "airlock", "name": "Airlock", "kind": "walkable" },
                                { "id": "passage", "name": "Passage", "kind": "walkable" },
                                { "id": "crew", "name": "Crew", "kind": "walkable" }
                            ],
                            "exits": [
                                {
                                    "from": "airlock",
                                    "to": "passage",
                                    "names": ["Hatch;\"say owned", "Out;\\emit boom"]
                                },
                                {
                                    "from": "passage",
                                    "to": "crew",
                                    "names": ["Broken\r\nQUIT", "Broken\u{2029}back"]
                                }
                            ]
                        }
                    }
                }
            }
        });
        let (_, ship_portals) = parse_unit_interior_pack(&unit_pack).expect("unit pack parses");
        assert_eq!(
            ship_portals.len(),
            2,
            "unit control/separator exits must be dropped"
        );
        assert_eq!(ship_portals[0].command, "goto \"say owned");
        assert_eq!(ship_portals[1].command, "goto \\emit boom");
    }

    #[test]
    fn quest_markers_decorate_walk_actors_and_hand_off_interact_to_quest_dialog() {
        let mut st = PortWalkState::new();
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "atlas".into(),
            json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c03_arrivals" }),
        );
        ambient.insert(
            "npcs".into(),
            json!([
                { "id": "#42", "name": "Maren Halvorsen" }
            ]),
        );
        let rv = RoomView {
            id: "#10".into(),
            name: "Port Watch Arrivals".into(),
            desc: mush_proto::RichText::plain("Arrivals desk."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient,
        };
        st.observe_quest_markers(
            &super::super::quests::parse_marks_frame(&json!({ "marks": [
                {
                    "npc_id": "#42",
                    "npc_name": "Maren Halvorsen",
                    "marker": "available",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Papers at the Registry",
                    "category": "guided"
                }
            ] }))
            .1,
        );
        st.observe_room(&rv, Some("Pilot"));

        // 1. Kitty scene JSON carries gold '!' quest marker on Maren
        let scene = st.to_feed_value();
        let actors = scene["actors"].as_array().expect("actors array");
        let maren = actors
            .iter()
            .find(|a| a["name"] == "Maren Halvorsen")
            .expect("Maren spawned in arrivals");
        assert_eq!(maren["quest_marker"], "!");
        assert_eq!(maren["quest_gold"], true);

        // 2. Focus Maren and verify [E] focus prompt & direct quest dialog handoff
        let maren_idx = st
            .interactables
            .iter()
            .position(|i| i.label.contains("Maren Halvorsen"))
            .expect("Maren interactable");
        st.focus_idx = maren_idx;
        assert_eq!(
            st.focused_label(),
            Some("[!] Maren Halvorsen — Quest Available [Step 1/8]")
        );

        let now = Instant::now();
        let out = st.handle_key(Key::Char('e'), false, false, &[], now);
        assert_eq!(
            out.open_quest_for_npc,
            Some(("#42".to_string(), "Maren Halvorsen".to_string())),
            "pressing [E] on available-quest NPC must hand off directly to Quest Dialog"
        );
        assert!(
            !st.drawer_open(),
            "generic Talk drawer must not open when handing off to Quest Dialog"
        );

        // 3. Updating marker to in_progress switches badge to silver '?' and [E] opens Talk drawer
        st.observe_quest_markers(&[QuestMarker {
            npc_id: "#42".into(),
            npc_name: "Maren Halvorsen".into(),
            marker: "in_progress".into(),
            symbol: "?".into(),
            quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll".into(),
            quest_title: "First Papers at the Registry".into(),
            category: "guided".into(),
            command: String::new(),
        }]);
        let scene2 = st.to_feed_value();
        let maren2 = scene2["actors"]
            .as_array()
            .expect("actors")
            .iter()
            .find(|a| a["name"] == "Maren Halvorsen")
            .expect("Maren");
        assert_eq!(maren2["quest_marker"], "?");
        assert_eq!(maren2["quest_gold"], false);
        assert_eq!(
            st.focused_label(),
            Some("[?] Talk to Maren Halvorsen [Step 1/8]")
        );

        let out2 = st.handle_key(Key::Char('e'), false, false, &[], now);
        assert!(out2.open_quest_for_npc.is_none());
        assert!(st.drawer_open());
    }

    #[test]
    fn quest_guidance_highlights_trade_and_sailing_drawers_and_jumps_to_exact_qty() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let mut trade_fixture = live_port_trade_fixture();
        trade_fixture["listings"]
            .as_array_mut()
            .expect("listings array")
            .push(json!({
                "id": 55,
                "side": "ask",
                "good": "industrial_parts",
                "good_label": "industrial parts",
                "vendor_name": "Freeport Yard",
                "is_personal": false,
                "funded": true,
                "unit_price_minor": 12_000,
                "price_text": "120.00cr",
                "available_qty": 10
            }));
        st.observe_port_trade(&trade_fixture, now);
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Refit the Dray".into(),
                checkpoint_title: "Buy 2 industrial parts".into(),
                commodity_slug: "industrial_parts".into(),
                target_quantity: 2,
                wants_buy: true,
                wants_sell: false,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Deliver Metals to Stickney".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );

        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Trade, &[], &mut queries);

        // Render Trade drawer and confirm [QUEST] banner & [Q] row highlight
        let backend = ratatui::backend::TestBackend::new(84, 24);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw trade drawer");
        let rendered_trade = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect::<String>();
        assert!(
            rendered_trade.contains("[QUEST] BUY 2 x industrial parts (g:jump+qty)"),
            "expected quest trade banner in Trade drawer: {rendered_trade}"
        );
        assert!(
            rendered_trade.contains("[Q] #55"),
            "expected [Q] tag on matching industrial_parts listing: {rendered_trade}"
        );

        // Press 'g' to jump to listing #55 and arm exact non-preset qty = 2
        let jump_out = st.handle_key(Key::Char('g'), false, false, &[], now);
        assert!(jump_out.consumed);
        assert_eq!(st.trade_subtab, 0);
        assert_eq!(st.asks[st.cursor_row].listing_id, 55);
        assert_eq!(st.active_trade_qty_setting(), 2);

        // Press Enter twice to submit +market/quote 55=2
        let _ = st.handle_key(Key::Enter, false, false, &[], now);
        let buy_out = st.handle_key(Key::Enter, false, false, &[], now);
        assert!(
            buy_out.commands.iter().any(|c| c == "+market/quote 55=2"),
            "expected exact quest qty quote '+market/quote 55=2', got {:?}",
            buy_out.commands
        );

        // Switch to Sailing drawer and verify [QUEST] destination banner + 'g' corridor select
        st.open_drawer(PortDrawerKind::Sailing, &[], &mut queries);
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw sailing drawer");
        let rendered_sail = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect::<String>();
        assert!(
            rendered_sail.contains("[QUEST] Dest: Stickney Yards (g:select)"),
            "expected quest destination banner in Sailing drawer: {rendered_sail}"
        );
        assert!(
            rendered_sail.contains("[Q] Stickney Yards"),
            "expected [Q] tag on Stickney Yards corridor row: {rendered_sail}"
        );

        let dest_jump = st.handle_key(Key::Char('g'), false, false, &[], now);
        assert!(dest_jump.consumed);
        assert_eq!(
            st.sail_to().map(|port| port.venue).as_deref(),
            Some("stickney")
        );
    }

    #[test]
    fn quest_objective_room_propagates_to_kitty_feed() {
        let mut st = PortWalkState::new();
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "atlas".into(),
            json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c03_arrivals" }),
        );
        let rv = RoomView {
            id: "#10".into(),
            name: "Port Watch Arrivals".into(),
            desc: mush_proto::RichText::plain("Arrivals desk."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient,
        };
        st.observe_room(&rv, Some("Pilot"));
        st.observe_quest_objective_room(Some(("room.c03_arrivals".into(), true)));

        let feed = st.to_feed_value();
        let rooms = feed["rooms"].as_array().expect("rooms array");
        let target = rooms
            .iter()
            .find(|r| r["id"] == "room.c03_arrivals")
            .expect("arrivals room present");
        assert_eq!(target["quest_target"], true);
        assert_eq!(target["quest_turn_in"], true);

        st.observe_quest_objective_room(None);
        let feed_cleared = st.to_feed_value();
        let cleared = feed_cleared["rooms"]
            .as_array()
            .expect("rooms array")
            .iter()
            .find(|r| r["id"] == "room.c03_arrivals")
            .expect("arrivals room present");
        assert_eq!(cleared["quest_target"], false);
        assert_eq!(cleared["quest_turn_in"], false);
    }

    #[test]
    fn coop_drawer_shows_quest_refit_banner_and_dispatches_refit_on_p() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_quest_coop_action(Some(QuestSuggestedAction {
            label: "Refit Dray-P".into(),
            command: "+coop/refit prospector".into(),
        }));
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Coop, &[], &mut queries);

        let backend = ratatui::backend::TestBackend::new(84, 16);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw coop drawer");
        let rendered = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect::<String>();
        assert!(
            rendered.contains("[QUEST] Refit Dray-P Prospector"),
            "expected quest refit banner in Co-op drawer: {rendered}"
        );

        let out = st.handle_key(Key::Char('p'), false, false, &[], now);
        assert!(out.consumed);
        assert!(
            out.commands.iter().any(|c| c == "+coop/refit prospector"),
            "pressing p in Co-op drawer must submit '+coop/refit prospector', got {:?}",
            out.commands
        );
    }

    #[test]
    fn coop_drawer_shows_refit_empty_hold_readiness_with_propellant_allowed() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.stowage_loaded = true;
        st.stowage.cargo_kg = 2_000;
        st.stowage.stores_days = 4;
        st.stowage.reaction_kg = 12_000;
        st.observe_quest_coop_action(Some(QuestSuggestedAction {
            label: "Refit Dray-P".into(),
            command: "+coop/refit prospector".into(),
        }));
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Coop, &[], &mut queries);

        let blocked = st.quest_refit_hold_readiness().expect("refit readiness");
        assert!(!blocked.ready);
        assert!(!blocked.cargo_empty);
        assert!(!blocked.provisions_empty);
        assert_eq!(blocked.propellant_tonnes, 12);

        let draw_text = |s: &PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(88, 16);
            let mut term = ratatui::Terminal::new(backend).expect("test terminal");
            term.draw(|f| s.draw_drawer_box(f, f.area(), true))
                .expect("draw coop drawer");
            term.backend()
                .buffer()
                .content
                .iter()
                .map(|c| c.symbol())
                .collect()
        };

        let blocked_txt = draw_text(&st);
        assert!(
            blocked_txt.contains("[CLEAR HOLD FIRST]"),
            "expected [CLEAR HOLD FIRST] banner in Co-op drawer: {blocked_txt}"
        );
        assert!(
            blocked_txt.contains("[CLEAR HOLD] Cargo: 2t (Stores 4d & Tank 12t OK)"),
            "expected blocked refit hold line: {blocked_txt}"
        );

        // Pressing 'p' in Co-op drawer while hold is blocked switches to Exchange SELL instead of refit
        let p_coop_blocked = st.handle_key(Key::Char('p'), false, false, &[], now);
        assert!(p_coop_blocked.consumed);
        assert_eq!(st.drawer, Some(PortDrawerKind::Trade));
        assert_eq!(st.trade_subtab, 1);
        assert!(
            p_coop_blocked.commands.is_empty(),
            "no refit while the hold has cargo, and no printed board: {:?}",
            p_coop_blocked.commands
        );

        // Industry drawer mirrors the same [CLEAR HOLD FIRST] guard & 'p' -> Exchange SELL handoff
        st.open_drawer(PortDrawerKind::Industry, &[], &mut queries);
        let ind_blocked_txt = draw_text(&st);
        assert!(
            ind_blocked_txt.contains("[CLEAR HOLD FIRST]"),
            "expected [CLEAR HOLD FIRST] banner in Industry drawer: {ind_blocked_txt}"
        );
        let p_ind_blocked = st.handle_key(Key::Char('p'), false, false, &[], now);
        assert!(p_ind_blocked.consumed);
        assert_eq!(st.drawer, Some(PortDrawerKind::Trade));
        assert_eq!(st.trade_subtab, 1);
        assert!(p_ind_blocked.commands.is_empty());

        // Clearing cargo makes refit READY even with 4d provisions and 12t propellant aboard
        st.stowage.cargo_kg = 0;
        st.open_drawer(PortDrawerKind::Coop, &[], &mut queries);
        let ready = st.quest_refit_hold_readiness().expect("refit ready");
        assert!(ready.ready);
        let ready_txt = draw_text(&st);
        assert!(
            ready_txt.contains("[READY TO REFIT]"),
            "expected [READY TO REFIT] banner in Co-op drawer: {ready_txt}"
        );
        assert!(
            ready_txt.contains("[READY] Hold empty | Stores 4d OK | Tank 12t OK"),
            "expected ready refit hold line: {ready_txt}"
        );
        let p_coop_ready = st.handle_key(Key::Char('p'), false, false, &[], now);
        assert!(
            p_coop_ready
                .commands
                .iter()
                .any(|c| c == "+coop/refit prospector"),
            "expected +coop/refit prospector once hold empty, got {:?}",
            p_coop_ready.commands
        );

        st.open_drawer(PortDrawerKind::Industry, &[], &mut queries);
        let ind_ready_txt = draw_text(&st);
        assert!(
            ind_ready_txt.contains("[READY TO REFIT]"),
            "expected [READY TO REFIT] banner in Industry drawer: {ind_ready_txt}"
        );
        let p_ind_ready = st.handle_key(Key::Char('p'), false, false, &[], now);
        assert!(
            p_ind_ready
                .commands
                .iter()
                .any(|c| c == "+coop/refit prospector"),
            "expected +coop/refit prospector from Industry once hold empty, got {:?}",
            p_ind_ready.commands
        );
    }

    #[test]
    fn cross_port_quest_routes_to_berth_boarding_and_docked_airlock_disembark() {
        let mut st = PortWalkState::new();
        let make_station_room = |entry: &str, name: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "atlas".into(),
                json!({ "pack": "neighborhood.ceres_freeport", "entry": entry }),
            );
            RoomView {
                id: "#10".into(),
                name: name.into(),
                desc: mush_proto::RichText::plain("Station room."),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient,
            }
        };

        // 1. Standing at Ceres Registry with a Stickney objective -> walks toward Berth Gallery
        st.observe_room(
            &make_station_room("room.c05_registry", "Registry & Co-op Desk"),
            Some("Pilot"),
        );
        st.observe_quest_objective_room(Some(("room.p07_receiving".into(), false)));
        let hop_to_berth = st
            .next_quest_hop()
            .expect("expected cross-port hop toward berth gallery");
        assert!(hop_to_berth.next_exit_command.starts_with("goto "));
        assert!(
            hop_to_berth.target_room_name.contains("Board Ship"),
            "{:?}",
            hop_to_berth
        );
        assert!(hop_to_berth.hops >= 2);

        // 2. Arriving at Ceres Berth Gallery -> 1-hop +ship/board
        st.observe_room(
            &make_station_room("room.c01_berth_gallery", "Visiting Berth Gallery"),
            Some("Pilot"),
        );
        let board_hop = st
            .next_quest_hop()
            .expect("expected Board Ship hop at berth gallery");
        assert_eq!(board_hop.next_room_name, "Board Ship");
        assert_eq!(board_hop.next_exit_command, "+ship/board");
        assert_eq!(board_hop.hops, 1);

        // 3. Aboard ship docked at Stickney on Bridge -> routes toward Airlock
        let make_ship_room = |comp: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "tacsim".into(),
                json!({
                    "mode": "interior",
                    "room": comp,
                    "hull_name": "Salt Moth",
                    "docked": true,
                    "port": "stickney"
                }),
            );
            RoomView {
                id: "#50".into(),
                name: format!("Salt Moth - {comp}"),
                desc: mush_proto::RichText::plain("Ship deck."),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient,
            }
        };
        st.observe_room(&make_ship_room("bridge"), Some("Pilot"));
        assert_eq!(st.docked_port_slug(), Some("stickney"));
        let to_airlock = st
            .next_quest_hop()
            .expect("expected bridge -> airlock hop when docked at Stickney");
        assert_eq!(to_airlock.next_room_entry, "passage");
        assert!(to_airlock.target_room_name.contains("Cycle Ashore"));
        assert!(to_airlock.hops >= 2);

        // 4. In Airlock while docked at Stickney -> 1-hop +ship/leave
        st.observe_room(&make_ship_room("airlock"), Some("Pilot"));
        let leave_hop = st
            .next_quest_hop()
            .expect("expected Cycle Ashore hop in airlock");
        assert_eq!(leave_hop.next_room_name, "Cycle Ashore");
        assert_eq!(leave_hop.next_exit_command, "+ship/leave");
        assert_eq!(leave_hop.hops, 1);
    }

    #[test]
    fn vehicle_bay_hud_shows_quest_mining_checklist_and_works_drawer_handles_refit_hotkey() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.aboard_ship = true;
        st.active_location_key = "bay".into();
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: false,
            mine_done: false,
            recover_rig: false,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        let (bay_top, _) = st.hud_lines("kitty");
        assert!(
            bay_top.contains(
                "[QUEST] Rig Bay: [x] Scan [ ] Sound [ ] Mine carbon_ore (+tv/1 launch go)"
            ),
            "expected vehicle bay rig quest strip in HUD: {bay_top}"
        );

        // Once mine_done is true, HUD flips command cue to +tv/1 recover go
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        let (bay_done_top, _) = st.hud_lines("kitty");
        assert!(
            bay_done_top.contains("(+tv/1 recover go)"),
            "expected recover cue once mine_done: {bay_done_top}"
        );

        // Works & Yard drawer renders Step 2 refit banner + empty-hold readiness and dispatches on 'p'
        st.stowage_loaded = true;
        st.stowage.cargo_kg = 0;
        st.stowage.stores_days = 0;
        st.stowage.reaction_kg = 10_000;
        st.observe_quest_coop_action(Some(QuestSuggestedAction {
            label: "Refit Dray-P".into(),
            command: "+coop/refit prospector".into(),
        }));
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Industry, &[], &mut queries);
        let backend = ratatui::backend::TestBackend::new(88, 16);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw works drawer");
        let rendered: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered.contains("[READY TO REFIT] Refit Dray-P Prospector"),
            "expected refit banner in Works drawer: {rendered}"
        );
        assert!(
            rendered.contains("[READY] Hold empty | Stores 0d OK | Tank 10t OK"),
            "expected ready refit hold line in Works drawer: {rendered}"
        );

        let out = st.handle_key(Key::Char('p'), false, false, &[], now);
        assert!(out.consumed);
        assert!(
            out.commands.iter().any(|c| c == "+coop/refit prospector"),
            "pressing p in Works drawer must submit '+coop/refit prospector', got {:?}",
            out.commands
        );
    }

    #[test]
    fn quest_exit_breadcrumb_computes_shortest_hop_and_updates_hud_lines() {
        let mut st = PortWalkState::new();
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "atlas".into(),
            json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c01_berth_gallery" }),
        );
        let rv = RoomView {
            id: "#10".into(),
            name: "Visiting Berth Gallery".into(),
            desc: mush_proto::RichText::plain("Berth gallery."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient,
        };
        st.observe_room(&rv, Some("Pilot"));
        st.observe_quest_objective_room(Some(("room.c05_registry".into(), false)));

        let hop = st
            .next_quest_hop()
            .expect("expected BFS breadcrumb from berth gallery to registry");
        assert_eq!(hop.next_room_entry, "room.c02_pressure");
        assert_eq!(hop.next_room_name, "Pressure Lobby");
        assert_eq!(hop.hops, 3);
        assert!(hop.matches_exit("Pressure Lobby", &[]));
        assert!(!hop.matches_exit("Cargo Airlock", &[]));

        let (top, _) = st.hud_lines("kitty");
        assert!(
            top.contains("[QUEST -> Pressure Lobby (3 hops)]"),
            "expected station quest hop breadcrumb in HUD top line: {top}"
        );

        // Arriving at target clears breadcrumb cleanly
        st.observe_quest_objective_room(Some(("room.c01_berth_gallery".into(), false)));
        assert!(st.next_quest_hop().is_none());

        // Aboard ship HUD surfaces active destination port
        st.aboard_ship = true;
        st.observe_quest_guidance(
            None,
            Some(QuestDestinationHint {
                quest_title: "Run Metals to Stickney Yards".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        let (ship_top, _) = st.hud_lines("kitty");
        assert!(
            ship_top.contains("[QUEST] Dest: Stickney Yards"),
            "expected ship HUD quest destination: {ship_top}"
        );
    }

    #[test]
    fn quest_stowage_readiness_tracks_propellant_provisions_and_hold_cargo_in_gauges() {
        let mut st = PortWalkState::new();
        st.stowage_loaded = true;
        st.stowage.reaction_kg = 5_200;
        st.stowage.max_reaction_kg = 20_000;
        st.stowage.stores_days = 8;
        st.stowage.max_stores_days = 30;
        st.cargo_lots = vec![CargoLotRow {
            good_id: "tacsim:metals".into(),
            good_name: "Metals".into(),
            quantity: 5,
        }];

        let lines_text = |lines: Vec<Line<'static>>| -> String {
            lines
                .iter()
                .map(|l| {
                    l.spans
                        .iter()
                        .map(|s| s.content.as_ref())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. Propellant readiness (5t >= 5t -> READY + *Reaction)
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Fuel".into(),
                checkpoint_title: "Buy 5 propellant".into(),
                commodity_slug: "propellant".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: false,
                ..QuestTradeNeed::default()
            }),
            None,
        );
        let prop_r = st.quest_stowage_readiness().expect("propellant readiness");
        assert!(prop_r.ready);
        assert_eq!(prop_r.current_qty, 5);
        assert_eq!(prop_r.gauge_kind, "propellant");
        let prop_txt = lines_text(st.stowage_gauge_lines(true));
        assert!(prop_txt.contains("*Reaction"), "{prop_txt}");
        assert!(prop_txt.contains("[READY] PROPELLANT: 5/5 t"), "{prop_txt}");

        // 2. Provisions loading (8d < 10d -> QUEST + *Stores)
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Stores".into(),
                checkpoint_title: "Buy 10 provisions".into(),
                commodity_slug: "provisions".into(),
                target_quantity: 10,
                wants_buy: true,
                wants_sell: false,
                ..QuestTradeNeed::default()
            }),
            None,
        );
        let prov_r = st.quest_stowage_readiness().expect("provisions readiness");
        assert!(!prov_r.ready);
        assert_eq!(prov_r.current_qty, 8);
        let prov_txt = lines_text(st.stowage_gauge_lines(true));
        assert!(prov_txt.contains("*Stores"), "{prov_txt}");
        assert!(
            prov_txt.contains("[QUEST] PROVISIONS: 8/10 d"),
            "{prov_txt}"
        );

        // 3. Cargo hold metals (5/5 -> READY + *Hold Mass)
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Metals".into(),
                checkpoint_title: "Deliver 5 metals".into(),
                commodity_slug: "metals".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: true,
                ..QuestTradeNeed::default()
            }),
            None,
        );
        let cargo_r = st.quest_stowage_readiness().expect("cargo readiness");
        assert!(cargo_r.ready);
        assert_eq!(cargo_r.gauge_kind, "cargo");
        let cargo_txt = lines_text(st.stowage_gauge_lines(true));
        assert!(cargo_txt.contains("*Hold Mass"), "{cargo_txt}");
        assert!(cargo_txt.contains("[READY] METALS: 5/5 u"), "{cargo_txt}");
    }

    #[test]
    fn aboard_ship_quest_breadcrumb_guides_to_bridge_and_clears_at_helm() {
        let mut st = PortWalkState::new();
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "tacsim".into(),
            json!({
                "mode": "interior",
                "unit": "tacsim.unit.dray",
                "room": "airlock",
                "hull_name": "M/V Starling",
                "docked": true
            }),
        );
        let rv = RoomView {
            id: "#50".into(),
            name: "M/V Starling - Airlock".into(),
            desc: mush_proto::RichText::plain("Airlock."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient,
        };
        st.observe_room(&rv, Some("Pilot"));
        assert!(st.aboard_ship);
        st.observe_quest_ship_target(Some("bridge"));
        st.observe_quest_guidance(
            None,
            Some(QuestDestinationHint {
                quest_title: "Run Metals to Stickney Yards".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );

        let hop = st
            .next_quest_hop()
            .expect("expected aboard-ship BFS hop from airlock to bridge");
        assert_eq!(hop.next_room_entry, "passage");
        assert_eq!(hop.next_room_name, "Central Passage");
        assert_eq!(hop.hops, 2);

        let (top, _) = st.hud_lines("kitty");
        assert!(top.contains("[QUEST -> Central Passage (2 hops)]"), "{top}");
        assert!(top.contains("[QUEST] Dest: Stickney Yards"), "{top}");

        // Seating at helm clears interior walk breadcrumb
        st.seated_at_helm = true;
        assert!(st.next_quest_hop().is_none());
    }

    #[test]
    fn sailing_preflight_readiness_checks_fuel_stores_and_quest_cargo_and_jumps_to_exchange() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.stowage_loaded = true;
        st.stowage.reaction_kg = 0;
        st.stowage.stores_days = 0;
        st.cargo_lots = vec![CargoLotRow {
            good_id: "tacsim:metals".into(),
            good_name: "Metals".into(),
            quantity: 2,
        }];
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Metals Down the Corridor".into(),
                checkpoint_title: "Deliver 5t metals to Stickney Yards".into(),
                commodity_slug: "metals".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: true,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Metals Down the Corridor".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );

        let blocked = st.quest_departure().expect("expected preflight readiness");
        assert!(!blocked.stocked);
        assert!(!blocked.propellant_ok);
        assert!(!blocked.provisions_ok);
        assert_eq!(blocked.cargo_gap, "metals 2/5");
        assert!(!blocked.cargo_ok);

        // Sailing drawer renders [CARGO MISSING] pre-flight line and 'b' jumps to Port Exchange (Trade)
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Sailing, &[], &mut queries);
        let backend = ratatui::backend::TestBackend::new(96, 16);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw sailing drawer");
        let rendered_blocked: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered_blocked.contains(
                "[CARGO MISSING] ✗ metals 2/5 · Fuel 0/1 t (1 t short) · Provisions 0/1 d"
            ),
            "expected blocked pre-flight strip in Sailing drawer: {rendered_blocked}"
        );

        let out = st.handle_key(Key::Char('b'), false, false, &[], now);
        assert!(out.consumed);
        assert_eq!(st.drawer, Some(PortDrawerKind::Trade));

        // Top up fuel, stores, and full 5t metals -> nothing is known to be missing
        st.stowage.reaction_kg = 14_000;
        st.stowage.stores_days = 12;
        st.cargo_lots[0].quantity = 5;
        let ready = st.quest_departure().expect("expected ready preflight");
        assert!(ready.stocked);
        assert!(ready.propellant_ok);
        assert!(ready.provisions_ok);
        assert!(ready.cargo_ok);

        st.open_drawer(PortDrawerKind::Sailing, &[], &mut queries);
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw ready sailing drawer");
        super::super::quests::assert_ready_to_leave(term.backend().buffer());
        let rendered_ready: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered_ready.contains("[READY TO LEAVE] Fuel 14/1 t · Provisions 12/1 d"),
            "expected ready pre-flight strip in Sailing drawer: {rendered_ready}"
        );
    }

    #[test]
    fn cross_port_trade_quest_routes_to_local_exchange_before_berth_until_cargo_loaded() {
        let mut st = PortWalkState::new();
        let make_room = |entry: &str, name: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "atlas".into(),
                json!({ "pack": "neighborhood.ceres_freeport", "entry": entry }),
            );
            RoomView {
                id: "#10".into(),
                name: name.into(),
                desc: mush_proto::RichText::plain("Station deck."),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient,
            }
        };
        st.observe_room(
            &make_room("room.c05_registry", "Registry & Co-op Desk"),
            Some("Pilot"),
        );
        st.observe_quest_objective_room(Some(("room.p07_receiving".into(), false)));
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Metals Down the Corridor".into(),
                checkpoint_title: "Buy 5t metals and deliver to Stickney Yards".into(),
                commodity_slug: "metals".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: true,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Metals Down the Corridor".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );

        // Live stowage loaded with only 2/5 metals -> routes to Exchange Hall first
        st.stowage_loaded = true;
        st.cargo_lots = vec![CargoLotRow {
            good_id: "tacsim:metals".into(),
            good_name: "Metals".into(),
            quantity: 2,
        }];
        assert!(st.needs_origin_port_procurement());
        let to_exchange = st
            .next_quest_hop()
            .expect("expected hop toward Exchange Hall while cargo incomplete");
        assert_eq!(to_exchange.target_room_name, "Exchange Hall");

        // Standing in Exchange Hall while still procuring -> None (buy here!)
        st.observe_room(
            &make_room("room.c07_exchange", "Exchange Hall"),
            Some("Pilot"),
        );
        assert!(st.next_quest_hop().is_none());

        // Once 5/5 metals are loaded -> automatically flips to Berth Gallery (Board Ship)!
        st.cargo_lots[0].quantity = 5;
        assert!(!st.needs_origin_port_procurement());
        let to_berth = st
            .next_quest_hop()
            .expect("expected hop toward Berth Gallery once metals loaded");
        assert!(
            to_berth.target_room_name.contains("Board Ship"),
            "expected Berth Gallery (Board Ship) route: {:?}",
            to_berth
        );
    }

    #[test]
    fn step6_surface_expedition_routes_berth_bridge_bay_bridge_airlock() {
        let mut st = PortWalkState::new();
        let make_station_room = |entry: &str, name: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "atlas".into(),
                json!({ "pack": "neighborhood.ceres_freeport", "entry": entry }),
            );
            RoomView {
                id: "#17".into(),
                name: name.into(),
                desc: mush_proto::RichText::plain("Station deck."),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient,
            }
        };
        let make_ship_room = |comp: &str, docked: bool, settled_pad: bool, port: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "tacsim".into(),
                json!({
                    "mode": "interior",
                    "unit": "tacsim.unit.dray_p",
                    "room": comp,
                    "hull_name": "M/V Starling",
                    "docked": docked,
                    "settled_pad": settled_pad,
                    "port": port
                }),
            );
            RoomView {
                id: "#50".into(),
                name: format!("M/V Starling - {comp}"),
                desc: mush_proto::RichText::plain("Ship deck."),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient,
            }
        };

        st.observe_quest_objective_room(Some(("room.c07_exchange".into(), false)));
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: false,
            sound_done: false,
            mine_done: false,
            recover_rig: false,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));

        // 1. Standing right in Rosalind's Exchange Hall ashore -> routes to Berth Gallery (Board Ship)
        st.observe_room(
            &make_station_room("room.c07_exchange", "Exchange Hall"),
            Some("Pilot"),
        );
        assert!(st.needs_surface_expedition_boarding());
        let to_berth = st.next_quest_hop().expect("expected Berth Gallery route");
        assert!(to_berth.target_room_name.contains("Board Ship"));

        // 2. Aboard Dray-P still docked at Ceres station -> routes to Bridge (fly down to surface site)
        st.observe_room(
            &make_ship_room("passage", true, false, "ceres"),
            Some("Pilot"),
        );
        let to_bridge = st
            .next_quest_hop()
            .expect("expected Bridge route while docked");
        assert_eq!(to_bridge.next_room_entry, "bridge");

        // 3. Settled on a surface landing pad -> routes to Vehicle Bay / Hold
        st.observe_room(
            &make_ship_room("passage", false, true, "commons"),
            Some("Pilot"),
        );
        assert!(st.settled_pad());
        let to_bay = st
            .next_quest_hop()
            .expect("expected Bay route on settled pad");
        assert_eq!(to_bay.next_room_entry, "hold");

        // 4. Mining complete while still on surface pad -> routes to Bridge (lift off & return to Ceres)
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        let lift_off = st.next_quest_hop().expect("expected Bridge lift-off route");
        assert_eq!(lift_off.next_room_entry, "bridge");

        // 5. Docked back at Ceres Freeport -> routes to Airlock (+ship/leave to turn in to Rosalind)
        st.observe_room(
            &make_ship_room("airlock", true, false, "ceres"),
            Some("Pilot"),
        );
        let ashore = st
            .next_quest_hop()
            .expect("expected Cycle Ashore at Ceres airlock");
        assert_eq!(ashore.next_exit_command, "+ship/leave");
    }

    #[test]
    fn trade_drawer_advances_step2_past_loaded_provisions_and_auto_opens_sell_tab_for_loaded_delivery()
     {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_port_trade(
            &json!({
                "enabled": true,
                "venue": "ceres",
                "port_name": "Ceres Freeport",
                "stowage": {
                    "cargo_kg": 0,
                    "max_cargo_kg": 100000,
                    "reaction_kg": 2000,
                    "max_reaction_kg": 80000,
                    "stores_days": 10,
                    "stores_limit_days": 120
                },
                "asks": [
                    { "listing_id": 11, "good_id": "tacsim:provisions", "good_name": "Provisions", "vendor_name": "Chandlery", "quantity": 25, "unit_price_minor": 1000 },
                    { "listing_id": 12, "good_id": "tacsim:propellant", "good_name": "Propellant", "vendor_name": "Exchange", "quantity": 40, "unit_price_minor": 1800 }
                ],
                "bids": []
            }),
            now,
        );
        st.observe_quest_trade_needs(vec![
            QuestTradeNeed {
                quest_title: "Stock the Locker and Tanks".into(),
                checkpoint_title: "Buy 10 provisions".into(),
                commodity_slug: "provisions".into(),
                target_quantity: 10,
                wants_buy: true,
                wants_sell: false,
                ..QuestTradeNeed::default()
            },
            QuestTradeNeed {
                quest_title: "Stock the Locker and Tanks".into(),
                checkpoint_title: "Buy 5 propellant".into(),
                commodity_slug: "propellant".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: false,
                ..QuestTradeNeed::default()
            },
        ]);

        let eff = st
            .effective_quest_trade_need()
            .expect("should advance to propellant");
        assert_eq!(eff.commodity_slug, "propellant");
        assert_eq!(eff.target_quantity, 5);

        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Trade, &[], &mut queries);
        let jump = st.handle_key(Key::Char('g'), false, false, &[], now);
        assert!(jump.consumed);
        assert_eq!(st.trade_subtab, 0);
        assert_eq!(st.asks[st.cursor_row].listing_id, 12);
        // Two tonnes are in the tank.
        assert_eq!(st.active_trade_qty_setting(), 3);

        // Step 6 metals loaded in hold -> narrows to SELL and auto-opens Sell Bids tab (#22)
        st.observe_port_trade(
            &json!({
                "enabled": true,
                "venue": "stickney",
                "port_name": "Stickney Yards",
                "stowage": {
                    "cargo_kg": 5000,
                    "max_cargo_kg": 100000,
                    "reaction_kg": 10000,
                    "max_reaction_kg": 80000,
                    "stores_days": 10,
                    "stores_limit_days": 120
                },
                "cargo": [
                    { "good": "tacsim:metals", "label": "Metals", "quantity": 5 }
                ],
                "asks": [
                    { "listing_id": 21, "good_id": "tacsim:metals", "good_name": "Metals", "vendor_name": "Vendor", "quantity": 10, "unit_price_minor": 10000 }
                ],
                "bids": [
                    { "listing_id": 22, "good_id": "tacsim:metals", "good_name": "Metals", "vendor_name": "Kasei", "quantity_wanted": 20, "unit_price_minor": 14500, "funded": true }
                ]
            }),
            now,
        );
        st.observe_quest_trade_needs(vec![QuestTradeNeed {
            quest_title: "Metals Down the Corridor".into(),
            checkpoint_title: "Deliver 5t metals".into(),
            commodity_slug: "metals".into(),
            target_quantity: 5,
            wants_buy: true,
            wants_sell: true,
            ..QuestTradeNeed::default()
        }]);
        let eff3 = st
            .effective_quest_trade_need()
            .expect("should narrow to SELL");
        assert!(!eff3.wants_buy);
        assert!(eff3.wants_sell);

        st.open_drawer(PortDrawerKind::Trade, &[], &mut queries);
        assert_eq!(st.trade_subtab, 1, "expected Sell Bids tab auto-selected");
        assert_eq!(st.bids[st.cursor_row].listing_id, 22);

        let backend = ratatui::backend::TestBackend::new(96, 24);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw sell trade drawer");
        let rendered: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered.contains("[QUEST] SELL 5 x metals (g:jump+qty)"),
            "{rendered}"
        );
        assert!(rendered.contains("[Q] #22"), "{rendered}");
    }

    #[test]
    fn to_feed_value_highlights_ship_compartment_and_cross_port_berth_as_quest_target() {
        let mut st = PortWalkState::new();
        let make_room = |id: &str, name: &str, mode: Option<&str>, port: Option<&str>| {
            let mut ambient = std::collections::BTreeMap::new();
            if mode == Some("interior") {
                ambient.insert(
                    "tacsim".into(),
                    json!({
                        "mode": "interior",
                        "compartment": id,
                        "docked": port.is_some(),
                        "settled_pad": false,
                        "port": port.unwrap_or("")
                    }),
                );
            } else {
                ambient.insert(
                    "atlas".into(),
                    json!({
                        "pack": "neighborhood.ceres_freeport",
                        "entry": id,
                        "surface": "station"
                    }),
                );
            }
            RoomView {
                id: id.into(),
                name: name.into(),
                desc: mush_proto::RichText::plain("Deck."),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient,
            }
        };

        let find_quest_target_id = |feed: &Value| -> Option<String> {
            feed.get("rooms")?
                .as_array()?
                .iter()
                .find(|r| r.get("quest_target").and_then(Value::as_bool) == Some(true))
                .and_then(|r| r.get("id").and_then(Value::as_str))
                .map(str::to_string)
        };

        // 1. Ashore at Ceres with off-station Stickney target -> highlights Ceres Berth Gallery in 2.5D feed
        st.observe_room(
            &make_room("room.c03_arrivals", "Port Watch Arrivals", None, None),
            Some("Pilot"),
        );
        st.observe_quest_objective_room(Some(("room.p07_receiving".into(), false)));
        let ashore_feed = st.to_feed_value();
        assert_eq!(
            find_quest_target_id(&ashore_feed).as_deref(),
            Some("room.c01_berth_gallery")
        );

        // 2. Aboard ship docked at Ceres with destination Stickney -> highlights Bridge compartment in 2.5D feed
        st.observe_room(
            &make_room("airlock", "Airlock", Some("interior"), Some("ceres")),
            Some("Pilot"),
        );
        st.observe_quest_ship_target(Some("bridge"));
        let bridge_feed = st.to_feed_value();
        assert_eq!(
            find_quest_target_id(&bridge_feed).as_deref(),
            Some("bridge")
        );

        // 3. Docked at Stickney (objective room's port) -> highlights Airlock compartment to cycle ashore
        st.observe_room(
            &make_room("passage", "Passage", Some("interior"), Some("stickney")),
            Some("Pilot"),
        );
        st.observe_quest_ship_target(Some("airlock"));
        let airlock_feed = st.to_feed_value();
        assert_eq!(
            find_quest_target_id(&airlock_feed).as_deref(),
            Some("airlock")
        );
    }

    #[test]
    fn industry_drawer_shows_quest_history_banner_highlights_row_and_h_hotkey_opens_trend() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_quest_trade_needs(vec![QuestTradeNeed {
            quest_title: "Metals Down the Corridor".into(),
            checkpoint_title: "Deliver 5t metals".into(),
            commodity_slug: "metals".into(),
            target_quantity: 5,
            wants_buy: true,
            wants_sell: true,
            ..QuestTradeNeed::default()
        }]);
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Industry, &[], &mut queries);

        let backend = ratatui::backend::TestBackend::new(96, 18);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw industry drawer");
        let rendered: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered.contains("[QUEST] 24w Trend: METALS (h: Prices)"),
            "{rendered}"
        );
        assert!(rendered.contains("[Q] 24-Week Metals Trend"), "{rendered}");

        let out = st.handle_key(Key::Char('h'), false, false, &[], now);
        let list = |good: &str| Some((ExchangeTab::History, Some(good.to_string())));
        assert_eq!((out.commands.len(), out.open_list), (0, list("metals")));

        // Step 4 opens the history of the mined carbon ore
        st.observe_quest_trade_needs(vec![QuestTradeNeed {
            quest_title: "Deliver Your Mined Ore to Market".into(),
            checkpoint_title: "Sell 1t carbon ore".into(),
            commodity_slug: "carbon_ore".into(),
            target_quantity: 1,
            wants_buy: false,
            wants_sell: true,
            ..QuestTradeNeed::default()
        }]);
        let out7 = st.handle_key(Key::Char('h'), false, false, &[], now);
        assert_eq!(out7.open_list, list("carbon_ore"));
    }

    #[test]
    fn jobs_drawer_shows_quest_haul_and_survey_cross_links_with_f_hotkey() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.observe_quest_guidance(
            None,
            Some(QuestDestinationHint {
                quest_title: "Metals Down the Corridor".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Jobs, &[], &mut queries);

        let backend = ratatui::backend::TestBackend::new(96, 18);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw jobs drawer");
        let rendered: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered.contains("[QUEST] Corridor Haul -> Stickney Yards (f: Haulage Contracts)"),
            "{rendered}"
        );
        assert!(rendered.contains("[Q] Haulage Contracts"), "{rendered}");

        let out_haul = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(
            out_haul.open_jobs,
            Some((JobsTab::Board, Some("haul".to_owned())))
        );

        // Step 3 surface mining switches cross-link to Survey Commissions
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: false,
            sound_done: false,
            mine_done: false,
            recover_rig: false,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw jobs drawer mining");
        let rendered2: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered2.contains("[QUEST] Surface Surveys (f: Survey Commissions)"),
            "{rendered2}"
        );
        assert!(rendered2.contains("[Q] Survey Commissions"), "{rendered2}");

        let out_survey = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(
            out_survey.open_jobs,
            Some((JobsTab::Board, Some("survey".to_owned())))
        );
    }

    #[test]
    fn port_walk_prioritizes_turn_in_over_available_marker_for_multi_quest_npc() {
        let mut st = PortWalkState::new();
        st.observe_quest_markers(&[
            QuestMarker {
                npc_id: "#18".into(),
                npc_name: "Ilse Oduya-Brandt".into(),
                marker: "in_progress".into(),
                symbol: "?".into(),
                quest_key: "side.in_progress".into(),
                quest_title: "In-Progress Favor".into(),
                category: "optional".into(),
                command: String::new(),
            },
            QuestMarker {
                npc_id: "#18".into(),
                npc_name: "Ilse Oduya-Brandt".into(),
                marker: "available".into(),
                symbol: "!".into(),
                quest_key: "side.offer".into(),
                quest_title: "One-Shot Audit".into(),
                category: "optional".into(),
                command: String::new(),
            },
            QuestMarker {
                npc_id: "#18".into(),
                npc_name: "Ilse Oduya-Brandt".into(),
                marker: "turn_in".into(),
                symbol: "?".into(),
                quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll".into(),
                quest_title: "First Papers at the Registry".into(),
                category: "guided".into(),
                command: String::new(),
            },
        ]);

        // Both find_quest_marker and selected_npc_quest_marker select turn_in '?' over available '!' and in_progress '?'
        let best = st
            .find_quest_marker("#18", "Ilse Oduya-Brandt")
            .expect("best marker");
        assert_eq!(best.marker, "turn_in");
        assert_eq!(
            st.format_npc_interact_label("#18", "Ilse Oduya-Brandt", true),
            "[?] Ilse Oduya-Brandt — Turn In Quest [Step 1/8] (+2 more)"
        );

        st.selected_npc_name = "Ilse Oduya-Brandt".into();
        assert_eq!(
            st.selected_npc_quest_marker().map(|m| m.marker.as_str()),
            Some("turn_in")
        );
        assert_eq!(st.selected_npc_quest_count(), 3);

        st.drawer = Some(PortDrawerKind::Npc);
        let backend = ratatui::backend::TestBackend::new(100, 20);
        let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
        terminal
            .draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("render npc drawer");
        let rendered: String = terminal
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered.contains("[?] Turn In Quest: First Papers at the Registry (+2 more)"),
            "{rendered}"
        );
    }

    #[test]
    fn a_traveler_and_a_hand_for_hire_have_their_own_act_and_no_quest() {
        let mut st = PortWalkState::new();
        let marked =
            |npc_id: &str, npc_name: &str, marker: &str, quest_title: &str, command: &str| {
                QuestMarker {
                    npc_id: npc_id.into(),
                    npc_name: npc_name.into(),
                    marker: marker.into(),
                    symbol: if marker == "passenger" { "$" } else { "#" }.into(),
                    quest_key: String::new(),
                    quest_title: quest_title.into(),
                    category: "service".into(),
                    command: command.into(),
                }
            };
        st.observe_quest_markers(&[
            marked(
                "#805",
                "Nadia Okafor-Sato",
                "passenger",
                "Seeks passage",
                "+passage/offer #805",
            ),
            marked(
                "#806",
                "Tomas Lindholm",
                "crew_hire",
                "Available for crew",
                "+sortie/crew",
            ),
        ]);
        for (id, person, label, line, command) in [
            (
                "#805",
                "Nadia Okafor-Sato",
                "[$] Nadia Okafor-Sato — Seeking Passage",
                "[$] Ask for a fare (p): Seeks passage",
                "+passage/offer #805",
            ),
            (
                "#806",
                "Tomas Lindholm",
                "[#] Tomas Lindholm — Crew for Hire",
                "[#] Crew terms (p): Available for crew",
                "+sortie/crew",
            ),
            ("", "", "Talk to ", "(p): ", ""),
        ] {
            assert_eq!(st.format_npc_interact_label(id, person, true), label);
            st.selected_npc_name = person.into();
            st.drawer = Some(PortDrawerKind::Npc);
            let backend = ratatui::backend::TestBackend::new(120, 20);
            let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
            terminal
                .draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("render npc drawer");
            let cells = &terminal.backend().buffer().content;
            let drawn: String = cells.iter().map(ratatui::buffer::Cell::symbol).collect();
            assert_eq!(drawn.contains(line), !id.is_empty(), "{person}: {drawn}");
            assert!(!drawn.contains("quest dialog"), "{person}: {drawn}");
            let sent = st.handle_drawer_key(Key::Char('p'), &[], Instant::now());
            assert_eq!(
                sent.commands,
                Vec::from_iter((!id.is_empty()).then_some(command)),
                "{person}"
            );
        }
    }

    #[test]
    fn port_trade_drawer_sorts_quest_matching_asks_and_bids_first() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let trade_frame = json!({
            "enabled": true,
            "venue": "ceres",
            "listings": [
                { "id": 10, "side": "ask", "good": "tacsim:silicates", "good_label": "Silicates", "available_qty": 20, "unit_price_minor": 500, "funded": true },
                { "id": 11, "side": "ask", "good": "tacsim:metals", "good_label": "Metals", "available_qty": 15, "unit_price_minor": 1500, "funded": true },
                { "id": 20, "side": "bid", "good": "tacsim:water_ice", "good_label": "Water Ice", "available_qty": 30, "unit_price_minor": 800, "funded": true },
                { "id": 21, "side": "bid", "good": "tacsim:metals", "good_label": "Metals", "available_qty": 12, "unit_price_minor": 2200, "funded": true }
            ]
        });

        // 1. No active quest -> raw server order preserved
        let _ = st.observe_port_trade(&trade_frame, now);
        assert_eq!(st.asks[0].listing_id, 10);
        assert_eq!(st.bids[0].listing_id, 20);

        // 2. Sync Step 6 metals buy/sell need -> matching metals ask (#11) and bid (#21) sort first
        st.observe_quest_trade_needs(vec![QuestTradeNeed {
            quest_title: "Metals Down the Corridor".into(),
            checkpoint_title: "Deliver 5t metals".into(),
            commodity_slug: "metals".into(),
            target_quantity: 5,
            wants_buy: true,
            wants_sell: true,
            ..QuestTradeNeed::default()
        }]);
        assert_eq!(st.asks[0].listing_id, 11);
        assert_eq!(st.bids[0].listing_id, 21);

        // 3. Re-observing port.trade keeps metals sorted first automatically
        let _ = st.observe_port_trade(&trade_frame, now);
        assert_eq!(st.asks[0].listing_id, 11);
        assert_eq!(st.bids[0].listing_id, 21);
    }

    #[test]
    fn sailing_drawer_sorts_quest_dest_first_marks_here_and_supports_step6_mining() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let _ = st.observe_port_trade(&json!({ "enabled": true, "venue": "ceres" }), now);

        // 1. Active Stickney quest destination floats Stickney Yards to visual row 0 and marks Ceres [HERE]
        st.observe_quest_guidance(
            None,
            Some(QuestDestinationHint {
                quest_title: "Metals Down the Corridor".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Sailing, &[], &mut queries);
        assert_eq!(
            st.sail_to().map(|port| port.venue).as_deref(),
            Some("stickney")
        );
        assert_eq!(st.sailing_ports()[0].venue, "stickney");

        let render_sailing = |state: &PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(100, 22);
            let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
            terminal
                .draw(|f| state.draw_drawer_box(f, f.area(), true))
                .expect("render sailing drawer");
            let buf = terminal.backend().buffer();
            let mut out = String::new();
            for y in 0..buf.area.height {
                for x in 0..buf.area.width {
                    out.push_str(buf[(x, y)].symbol());
                }
                out.push('\n');
            }
            out
        };

        let rendered_step3 = render_sailing(&st);
        let pos_stickney = rendered_step3
            .find("[Q] Stickney Yards")
            .expect("expected [Q] Stickney Yards");
        let pos_ceres_here = rendered_step3
            .find("Ceres Freeport")
            .expect("expected Ceres Freeport");
        assert!(
            pos_stickney < pos_ceres_here,
            "expected [Q] Stickney Yards ahead of Ceres Freeport:\n{rendered_step3}"
        );
        assert!(
            rendered_step3.contains("[HERE]"),
            "expected [HERE] tag on current port:\n{rendered_step3}"
        );

        // 2. Step 3 surface extraction (no port dest) floats Freeport Commons first, shows Step 3 banner, and binds 'c' -> +chart/ground
        st.observe_quest_guidance(None, None);
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: false,
            sound_done: false,
            mine_done: false,
            recover_rig: false,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        st.open_drawer(PortDrawerKind::Sailing, &[], &mut queries);
        assert_eq!(
            st.sail_to().map(|port| port.venue).as_deref(),
            Some("commons")
        );
        assert_eq!(st.sailing_ports()[0].venue, "commons");
        let rendered_step6 = render_sailing(&st);
        assert!(
            rendered_step6.contains("[QUEST] Surface Extraction: carbon ore"),
            "expected Step 3 surface extraction banner:\n{rendered_step6}"
        );
        assert!(
            rendered_step6.contains("[Q] Freeport Commons"),
            "expected [Q] Freeport Commons row:\n{rendered_step6}"
        );

        let key_out = st.handle_drawer_key(Key::Char('c'), &[], now);
        assert!(
            key_out.commands.iter().any(|c| c == "+chart/ground"),
            "expected 'c' in Sailing drawer to emit +chart/ground, got {:?}",
            key_out.commands
        );
    }

    #[test]
    fn ship_top_bar_shows_quest_target_deck_when_in_different_compartment() {
        let mut st = PortWalkState::new();
        st.aboard_ship = true;
        st.active_location_key = "airlock".into();
        st.room_title = "Airlock".into();

        // Target Bridge while in Airlock -> shows [QUEST -> Deck: Bridge]
        st.observe_quest_ship_target(Some("bridge"));
        let (top_bridge, _) = st.hud_lines("kitty");
        assert!(
            top_bridge.contains("[QUEST -> Deck: Bridge]"),
            "expected Bridge deck cue in ship top bar:\n{top_bridge}"
        );

        // Target Vehicle Bay while in Airlock -> shows [QUEST -> Deck: Vehicle Bay (+tv/bay in)]
        st.observe_quest_ship_target(Some("bay"));
        let (top_bay, _) = st.hud_lines("kitty");
        assert!(
            top_bay.contains("[QUEST -> Deck: Vehicle Bay (+tv/bay in)]"),
            "expected Vehicle Bay deck cue in ship top bar:\n{top_bay}"
        );

        // Once inside target compartment -> suppresses redundant Go to Deck cue
        st.active_location_key = "bay".into();
        let (top_in_bay, _) = st.hud_lines("kitty");
        assert!(
            !top_in_bay.contains("[QUEST -> Deck:"),
            "expected no redundant Deck cue once inside bay:\n{top_in_bay}"
        );
    }

    #[test]
    fn nearby_interactables_sort_quest_markers_first_and_surface_vehicle_bay_actions() {
        let mut st = PortWalkState::new();
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "atlas".into(),
            json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c03_arrivals" }),
        );
        ambient.insert("occupants".into(), json!({ "npcs": ["#99", "#11", "#18"] }));
        let arrivals = RoomView {
            id: "#10".into(),
            name: "Port Watch Arrivals".into(),
            desc: mush_proto::RichText::plain("Arrivals."),
            exits: Vec::new(),
            contents: vec![
                mush_proto::ObjRef {
                    id: "#99".into(),
                    name: "Unmarked Clerk".into(),
                },
                mush_proto::ObjRef {
                    id: "#11".into(),
                    name: "Maren Halvorsen".into(),
                },
                mush_proto::ObjRef {
                    id: "#18".into(),
                    name: "Ilse Oduya-Brandt".into(),
                },
            ],
            zone: None,
            ambient,
        };
        st.observe_room(&arrivals, Some("Pilot"));
        st.observe_quest_markers(&[
            QuestMarker {
                npc_id: "#11".into(),
                npc_name: "Maren Halvorsen".into(),
                marker: "available".into(),
                symbol: "!".into(),
                quest_key: "q.avail".into(),
                quest_title: "First Papers".into(),
                category: "guided".into(),
                command: String::new(),
            },
            QuestMarker {
                npc_id: "#18".into(),
                npc_name: "Ilse Oduya-Brandt".into(),
                marker: "turn_in".into(),
                symbol: "?".into(),
                quest_key: "q.turnin".into(),
                quest_title: "Ready Turn-In".into(),
                category: "guided".into(),
                command: String::new(),
            },
        ]);
        assert!(
            st.interactables[0]
                .label
                .starts_with("[?] Ilse Oduya-Brandt"),
            "expected turn_in NPC at row 0, got {:?}",
            st.interactables
                .iter()
                .map(|i| &i.label)
                .collect::<Vec<_>>()
        );
        assert!(
            st.interactables[1].label.starts_with("[!] Maren Halvorsen"),
            "expected available NPC at row 1, got {:?}",
            st.interactables
                .iter()
                .map(|i| &i.label)
                .collect::<Vec<_>>()
        );

        // Aboard Dray-P in Cargo Hold with Step 3 mining active -> [Q] Enter Vehicle Bay floats to row 0
        let mut hold_amb = std::collections::BTreeMap::new();
        hold_amb.insert(
            "tacsim".into(),
            json!({
                "mode": "interior",
                "room": "hold",
                "hull_name": "Starling",
                "unit_type": "tacsim.unit.dray_p"
            }),
        );
        let hold_view = RoomView {
            id: "#54".into(),
            name: "M/V Starling - Cargo Hold".into(),
            desc: mush_proto::RichText::plain("Hold."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: hold_amb,
        };
        st.observe_room(&hold_view, Some("Pilot"));
        if !st.ship_rooms.iter().any(|r| r.entry_id == "bay") {
            st.ship_rooms.push(RoomGeom {
                entry_id: "bay".into(),
                name: "Vehicle Bay".into(),
                kind: "bay",
                floor: 0,
                min_x: -4.0,
                max_x: 4.0,
                min_y: -4.0,
                max_y: 4.0,
            });
            st.observe_room(&hold_view, Some("Pilot"));
        }
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: false,
            sound_done: false,
            mine_done: false,
            recover_rig: false,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        assert_eq!(
            st.interactables[0].label,
            "[Q] Enter Vehicle Bay (+tv/bay in)"
        );
        assert_eq!(
            st.interactables[0].action,
            InteractAction::Command("+tv/bay in")
        );

        // Inside Vehicle Bay -> surfaces +tv and +tv/bay out interactables
        let mut bay_amb = std::collections::BTreeMap::new();
        bay_amb.insert(
            "tacsim".into(),
            json!({
                "mode": "interior",
                "room": "bay",
                "hull_name": "Starling",
                "unit_type": "tacsim.unit.dray_p"
            }),
        );
        let bay_view = RoomView {
            id: "#55".into(),
            name: "M/V Starling - Vehicle Bay".into(),
            desc: mush_proto::RichText::plain("Bay."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: bay_amb,
        };
        if !st.ship_rooms.iter().any(|r| r.entry_id == "bay") {
            st.ship_rooms.push(RoomGeom {
                entry_id: "bay".into(),
                name: "Vehicle Bay".into(),
                kind: "bay",
                floor: 0,
                min_x: -4.0,
                max_x: 4.0,
                min_y: -4.0,
                max_y: 4.0,
            });
        }
        st.observe_room(&bay_view, Some("Pilot"));
        assert_eq!(st.active_location_key, "bay");
        assert!(
            st.interactables
                .iter()
                .any(|t| t.action == InteractAction::Command("+tv")),
            "expected +tv interactable in bay"
        );
        assert!(
            st.interactables
                .iter()
                .any(|t| t.action == InteractAction::Command("+tv/bay out")),
            "expected +tv/bay out interactable in bay"
        );
    }

    #[test]
    fn vehicle_bay_hud_and_interactables_surface_live_ore_hold_and_post_mine_return_cue() {
        let mut st = PortWalkState::new();
        st.stowage_loaded = true;
        st.cargo_lots.push(CargoLotRow {
            good_id: "tacsim:carbon_ore".into(),
            good_name: "Carbon Ore".into(),
            quantity: 2,
        });
        st.observe_quest_objective_room(Some(("room.c07_exchange".into(), true)));
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));

        let mut bay_amb = std::collections::BTreeMap::new();
        bay_amb.insert(
            "tacsim".into(),
            json!({
                "mode": "interior",
                "room": "bay",
                "hull_name": "Starling",
                "unit_type": "tacsim.unit.dray_p"
            }),
        );
        let bay_view = RoomView {
            id: "#55".into(),
            name: "M/V Starling - Vehicle Bay".into(),
            desc: mush_proto::RichText::plain("Bay."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: bay_amb,
        };
        if !st.ship_rooms.iter().any(|r| r.entry_id == "bay") {
            st.ship_rooms.push(RoomGeom {
                entry_id: "bay".into(),
                name: "Vehicle Bay".into(),
                kind: "bay",
                floor: 0,
                min_x: -4.0,
                max_x: 4.0,
                min_y: -4.0,
                max_y: 4.0,
            });
        }
        st.observe_room(&bay_view, Some("Pilot"));
        assert_eq!(st.active_location_key, "bay");
        // Re-apply stowage after observe_room since empty tacsim stowage keeps cargo_lots
        st.stowage_loaded = true;
        if st.cargo_lots.is_empty() {
            st.cargo_lots.push(CargoLotRow {
                good_id: "tacsim:carbon_ore".into(),
                good_name: "Carbon Ore".into(),
                quantity: 2,
            });
        }

        let (top, _) = st.hud_lines("kitty");
        assert!(
            top.contains("Hold: 2t carbon ore"),
            "expected live ore hold in Vehicle Bay HUD:\n{top}"
        );
        assert!(
            top.contains("Return: Ceres Freeport (+ship/plan ceres)"),
            "expected post-mine return cue in Vehicle Bay HUD:\n{top}"
        );
        assert_eq!(
            st.interactables[0].label,
            "[Q] Return to Cargo Hold (+tv/bay out)"
        );
        assert_eq!(
            st.interactables[0].action,
            InteractAction::Command("+tv/bay out")
        );
    }

    #[test]
    fn port_service_and_npc_drawers_display_guided_step_badges() {
        use ratatui::Terminal;
        use ratatui::backend::TestBackend;

        let mut st = PortWalkState::new();
        st.observe_quest_step_badge(" [Step 7/8]".to_string());
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Metals Down the Corridor".into(),
                checkpoint_title: "Buy 5t metals".into(),
                commodity_slug: "metals".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: false,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Metals Down the Corridor".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        st.observe_quest_coop_action(Some(QuestSuggestedAction {
            label: "Enroll in Co-op".into(),
            command: "+coop/enroll Starling".into(),
        }));
        st.observe_quest_markers(&[QuestMarker {
            npc_id: "#11".into(),
            npc_name: "Maren Halvorsen".into(),
            marker: "available".into(),
            symbol: "!".into(),
            category: "guided".into(),
            command: String::new(),
            quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll".into(),
            quest_title: "First Papers at the Registry".into(),
        }]);
        st.selected_npc_name = "Maren Halvorsen".into();

        let render_drawer_text = |st: &mut PortWalkState, kind: PortDrawerKind| -> String {
            st.drawer = Some(kind);
            let backend = TestBackend::new(120, 24);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("draw");
            let buf = term.backend().buffer();
            let mut out = String::new();
            for y in 0..buf.area.height {
                for x in 0..buf.area.width {
                    out.push_str(buf[(x, y)].symbol());
                }
                out.push('\n');
            }
            out
        };

        let trade_txt = render_drawer_text(&mut st, PortDrawerKind::Trade);
        assert!(
            trade_txt.contains("[Step 7/8]"),
            "trade drawer missing step badge:\n{trade_txt}"
        );

        let sail_txt = render_drawer_text(&mut st, PortDrawerKind::Sailing);
        assert!(
            sail_txt.contains("[Step 7/8]"),
            "sailing drawer missing step badge:\n{sail_txt}"
        );

        let jobs_txt = render_drawer_text(&mut st, PortDrawerKind::Jobs);
        assert!(
            jobs_txt.contains("[Step 7/8]"),
            "jobs drawer missing step badge:\n{jobs_txt}"
        );

        let ind_txt = render_drawer_text(&mut st, PortDrawerKind::Industry);
        assert!(
            ind_txt.contains("[Step 7/8]"),
            "industry drawer missing step badge:\n{ind_txt}"
        );

        let coop_txt = render_drawer_text(&mut st, PortDrawerKind::Coop);
        assert!(
            coop_txt.contains("[Step 7/8]"),
            "coop drawer missing step badge:\n{coop_txt}"
        );

        let npc_txt = render_drawer_text(&mut st, PortDrawerKind::Npc);
        assert!(
            npc_txt.contains("[Step 1/8]"),
            "npc drawer missing step badge:\n{npc_txt}"
        );
    }

    #[test]
    fn trade_drawer_shows_cross_port_haul_guard_and_d_jumps_to_sailing() {
        use ratatui::Terminal;
        use ratatui::backend::TestBackend;

        let mut st = PortWalkState::new();
        st.current_venue = Some("ceres".into());
        st.stowage_loaded = true;
        st.stowage.reaction_kg = 12_000;
        st.stowage.stores_days = 0;
        st.cargo_lots.push(CargoLotRow {
            good_id: "tacsim:carbon_ore".into(),
            good_name: "Carbon Ore".into(),
            quantity: 2,
        });
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                checkpoint_title: "Sell 1t carbon_ore at Stickney Yards".into(),
                commodity_slug: "carbon_ore".into(),
                target_quantity: 1,
                wants_buy: false,
                wants_sell: true,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );

        let draw_trade = |st: &mut PortWalkState| {
            st.drawer = Some(PortDrawerKind::Trade);
            let backend = TestBackend::new(120, 24);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("draw");
            term.backend().buffer().clone()
        };
        let text = |buf: &ratatui::buffer::Buffer| -> String {
            (0..buf.area.height)
                .map(|y| {
                    (0..buf.area.width)
                        .map(|x| buf[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        let ceres_txt = text(&draw_trade(&mut st));
        assert!(
            ceres_txt.contains(
                "[HAUL] -> Stickney Yards [PROVISIONS SHORT] (d:Sail | Top up first | do not sell here)"
            ),
            "expected cross-port haul guard with missing stores reminder:\n{ceres_txt}"
        );

        // Any stores above zero send the captain to the plan, and never in green
        st.stowage.stores_days = 1;
        let stocked = draw_trade(&mut st);
        super::super::quests::assert_ready_to_leave(&stocked);
        let stocked_txt = text(&stocked);
        assert!(
            stocked_txt
                .contains("[HAUL] -> Stickney Yards [READY TO LEAVE] (d:Sail | do not sell here)"),
            "expected the haul guard to send a stocked ship to its plan:\n{stocked_txt}"
        );

        // Pressing `d` switches to Sailing drawer with Stickney Yards selected
        let _ = st.handle_drawer_key(Key::Char('d'), &[], Instant::now());
        assert_eq!(st.drawer, Some(PortDrawerKind::Sailing));
        assert_eq!(
            st.sail_to().map(|port| port.venue).as_deref(),
            Some("stickney")
        );

        // Once docked at Stickney Yards, haul guard clears
        st.current_venue = Some("stickney".into());
        let stickney_txt = text(&draw_trade(&mut st));
        assert!(
            !stickney_txt.contains("do not sell here"),
            "haul guard should clear at destination port:\n{stickney_txt}"
        );
    }

    #[test]
    fn trade_drawer_guides_step5_refit_hold_clearing_and_coop_handoff() {
        use ratatui::Terminal;
        use ratatui::backend::TestBackend;

        let mut st = PortWalkState::new();
        st.current_venue = Some("ceres".into());
        st.stowage_loaded = true;
        st.stowage.cargo_kg = 2000;
        st.stowage.reaction_kg = 15_000;
        st.stowage.stores_days = 8;
        st.cargo_lots.push(CargoLotRow {
            good_id: "tacsim:metals".into(),
            good_name: "Metals".into(),
            quantity: 2,
        });
        st.bids.push(BidRow {
            listing_id: 901,
            good_id: "tacsim:silicates".into(),
            good_name: "Silicates".into(),
            vendor_name: "Ceres Works".into(),
            shop: None,
            quantity_wanted: Some(20),
            unit_price_minor: Some(1200),
            funded: Some(true),
        });
        st.bids.push(BidRow {
            listing_id: 902,
            good_id: "tacsim:provisions".into(),
            good_name: "Provisions".into(),
            vendor_name: "Co-op Chandlery".into(),
            shop: None,
            quantity_wanted: Some(30),
            unit_price_minor: Some(400),
            funded: Some(true),
        });
        st.bids.push(BidRow {
            listing_id: 903,
            good_id: "tacsim:metals".into(),
            good_name: "Metals".into(),
            vendor_name: "Ceres Exchange".into(),
            shop: None,
            quantity_wanted: Some(25),
            unit_price_minor: Some(900),
            funded: Some(true),
        });
        st.observe_quest_coop_action(Some(QuestSuggestedAction {
            label: "Refit Dray-P".into(),
            command: "+coop/refit prospector".into(),
        }));
        st.observe_quest_step_badge(" [Step 2/8]".into());

        let render_trade = |st: &mut PortWalkState| -> String {
            st.drawer = Some(PortDrawerKind::Trade);
            let backend = TestBackend::new(120, 24);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("draw");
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

        let blocked_txt = render_trade(&mut st);
        assert!(
            blocked_txt.contains(
                "[REFIT PREP] Empty hold: Cargo 2.0t (g:Bids | tank & stores OK) [Step 2/8]"
            ),
            "expected Step 2 refit prep banner:\n{blocked_txt}"
        );

        // `g` switches to Bids subtab and jumps cursor onto the first refit-clearing cargo bid (#903 Metals; provisions stay aboard)
        let _ = st.handle_drawer_key(Key::Char('g'), &[], Instant::now());
        assert_eq!(st.trade_subtab, 1);
        assert_eq!(st.cursor_row, 2);
        let bids_txt = render_trade(&mut st);
        assert!(
            !bids_txt.contains("[CLEAR] #902"),
            "Provisions bid must not get [CLEAR] tag (stores stay aboard):\n{bids_txt}"
        );
        assert!(
            bids_txt.contains("[CLEAR] #903"),
            "expected [CLEAR] tag on stowed Metals bid:\n{bids_txt}"
        );
        assert!(
            !bids_txt.contains("[CLEAR] #901"),
            "unrelated Silicates bid must not get [CLEAR] tag:\n{bids_txt}"
        );

        // Clear cargo (provisions & propellant remain) -> banner flips to [REFIT HOLD CLEAR] and `c` jumps to Co-op Desk
        st.stowage.cargo_kg = 0;
        st.cargo_lots.clear();
        let clear_txt = render_trade(&mut st);
        assert!(
            clear_txt.contains(
                "[REFIT HOLD CLEAR] Ready -> c:Co-op Desk (+coop/refit prospector) [Step 2/8]"
            ),
            "expected clear hold banner:\n{clear_txt}"
        );
        let _ = st.handle_drawer_key(Key::Char('c'), &[], Instant::now());
        assert_eq!(st.drawer, Some(PortDrawerKind::Coop));
    }

    /// B-432: at a port, `locker: null` says that the goods do not read, not that there is no locker.
    #[test]
    fn a_locker_that_the_server_cannot_read_is_not_shown_as_none() {
        use crate::tui::trade_desk::LOCKER_UNREAD;
        use ratatui::{Terminal, backend::TestBackend};
        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Trade);
        st.trade_subtab = 2;
        st.locker_pane_right = true;
        let mut drawn = |venue: Value| -> String {
            let _ = st.observe_port_trade(
                &json!({ "enabled": true, "venue": venue, "locker": null }),
                Instant::now(),
            );
            // The drawer has three fifths of the 120-column floor.
            let mut term = Terminal::new(TestBackend::new(120, 20)).expect("terminal");
            term.draw(|f| st.draw_bottom_panel(f, f.area(), true, &|_| {}))
                .expect("draw");
            let cells = term.backend().buffer().content();
            cells.iter().map(ratatui::buffer::Cell::symbol).collect()
        };
        assert!(drawn(Value::Null).contains("Port locker is empty or closed"));
        let at_ceres = drawn(json!("ceres"));
        assert!(at_ceres.contains(LOCKER_UNREAD), "{at_ceres}");
        assert!(!at_ceres.contains("+locker/open"), "{at_ceres}");
        let _ = st.handle_drawer_key(Key::Enter, &[], Instant::now());
        let last = st.drawer_log.back().expect("an answer to Enter");
        assert!(last.contains(LOCKER_UNREAD), "{last}");
    }

    #[test]
    fn locker_transfer_allows_supplies_on_owned_hull_and_refuses_chartered_hold() {
        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Trade);
        st.trade_subtab = 2;
        st.hold_vault_id = Some(41);
        st.hold_charter_locked = false;
        st.supply_details
            .push(crate::tui::trade_desk::StowageItemDetail {
                good: "tacsim:provisions".into(),
                label: "Voyage Provisions".into(),
                category: "ship_supply".into(),
                unit: "d".into(),
                stowage: "stow.provisions".into(),
                qty: 12,
                movable_qty: 9,
                ..Default::default()
            });
        st.locker = Some(crate::tui::trade_desk::LockerState {
            open: true,
            venue: "ceres".into(),
            vault_id: Some(77),
            ..Default::default()
        });
        st.cursor_row = 0;

        // Owned hull: moving provisions from Ship Hold -> Port Locker emits @inv/move.
        let out = st.handle_drawer_key(Key::Enter, &[], Instant::now());
        assert_eq!(out.commands, vec!["@inv/move 41/provisions:5=77"]);

        // Review 53a B-223: a move takes the loose units only, and none of a part or a sealed lot.
        st.supply_details[0].movable_qty = 3;
        let some = st.handle_drawer_key(Key::Enter, &[], Instant::now());
        assert_eq!(some.commands, vec!["@inv/move 41/provisions:3=77"]);
        st.supply_details[0].movable_qty = 0;
        let none = st.handle_drawer_key(Key::Enter, &[], Instant::now());
        assert!(none.commands.is_empty());
        assert!(st.drawer_log.iter().any(|l| l.contains("sealed lots")));

        // Chartered hull: hold-to-locker transfer refuses cleanly.
        st.hold_charter_locked = true;
        let blocked = st.handle_drawer_key(Key::Enter, &[], Instant::now());
        assert!(blocked.commands.is_empty());
        assert!(
            st.drawer_log
                .iter()
                .any(|l| l.contains("Charter-locked hold cargo cannot be transferred")),
            "expected charter-lock refusal in log: {:?}",
            st.drawer_log
        );
    }

    #[test]
    fn resolved_station_quest_target_matches_same_station_role_suffix_without_cross_port_leak() {
        let mut st = PortWalkState::new();
        // Rename the loaded chandlery room to a different slot number on Ceres (`room.c06_chandlery`)
        for r in &mut st.rooms {
            if r.entry_id == "room.c08_chandlery" {
                r.entry_id = "room.c06_chandlery".into();
            }
        }
        st.observe_quest_objective_room(Some(("room.c08_chandlery".into(), false)));
        assert_eq!(
            st.resolved_station_quest_target(),
            Some(("room.c06_chandlery".into(), false))
        );

        // Cross-port target (`room.p08_chandlery`) must NOT match Ceres chandlery; routes to Berth Gallery.
        st.observe_quest_objective_room(Some(("room.p08_chandlery".into(), false)));
        assert_eq!(
            st.resolved_station_quest_target(),
            Some(("room.c01_berth_gallery".into(), true))
        );
    }

    #[test]
    fn trade_drawer_shows_quest_ready_turnin_banner_and_f_hotkey_when_trade_done() {
        use ratatui::{Terminal, backend::TestBackend};
        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Trade);
        st.observe_quest_step_badge(" [Step 7/8]".into());
        st.observe_quest_ready_turn_in(Some(QuestReadyTurnIn {
            quest_title: "Metals to Stickney".into(),
            turn_in_name: "Jonas Achterberg-Nkemelu".into(),
            next_room_name: "Receiving Counter".into(),
            can_finish_now: true,
            finish_cmd: "+quest/finish #77=tok-step3".into(),
        }));

        let render_trade = |st: &mut PortWalkState| -> String {
            let backend = TestBackend::new(120, 20);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("draw");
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

        let here_txt = render_trade(&mut st);
        assert!(
            here_txt.contains(
                "[QUEST READY] Metals to Stickney -> f:Turn In to Jonas Achterberg-Nkemelu"
            ),
            "expected same-room turn-in banner:\n{here_txt}"
        );
        let out = st.handle_drawer_key(Key::Char('f'), &[], Instant::now());
        assert_eq!(out.commands, vec!["+quest/finish #77=tok-step3"]);
        assert_eq!(st.drawer, None);

        // Remote turn-in (Step 5 return to Ilse at Co-op Registry): shows Return banner and `f` does not submit
        st.drawer = Some(PortDrawerKind::Trade);
        st.observe_quest_step_badge(" [Step 6/8]".into());
        st.observe_quest_ready_turn_in(Some(QuestReadyTurnIn {
            quest_title: "Stock the Dray".into(),
            turn_in_name: "Ilse Oduya-Brandt".into(),
            next_room_name: "Co-op Registry".into(),
            can_finish_now: false,
            finish_cmd: String::new(),
        }));
        let remote_txt = render_trade(&mut st);
        assert!(
            remote_txt.contains(
                "[QUEST READY] Stock the Dray -> Return to Ilse Oduya-Brandt (Co-op Registry)"
            ),
            "expected remote turn-in banner:\n{remote_txt}"
        );
        let out2 = st.handle_drawer_key(Key::Char('f'), &[], Instant::now());
        assert!(out2.commands.is_empty());
        assert_eq!(st.drawer, Some(PortDrawerKind::Trade));
    }

    #[test]
    fn coop_and_industry_drawers_show_quest_ready_turnin_banner_and_f_hotkey() {
        use ratatui::{Terminal, backend::TestBackend};
        let render_drawer = |st: &mut PortWalkState| -> String {
            let backend = TestBackend::new(120, 20);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("draw");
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

        // 1. Step 1 enrolled in Co-op Desk -> Ilse here -> f submits +quest/finish & closes drawer
        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Coop);
        st.observe_quest_step_badge(" [Step 1/8]".into());
        st.observe_quest_ready_turn_in(Some(QuestReadyTurnIn {
            quest_title: "First Papers at the Registry".into(),
            turn_in_name: "Ilse Oduya-Brandt".into(),
            next_room_name: "Co-op Registry".into(),
            can_finish_now: true,
            finish_cmd: "+quest/finish #55=tok-step1".into(),
        }));
        let coop_txt = render_drawer(&mut st);
        assert!(
            coop_txt.contains(
                "[QUEST READY] First Papers at the Registry -> f:Turn In to Ilse Oduya-Brandt"
            ),
            "expected Step 1 Co-op ready banner:\n{coop_txt}"
        );
        let out = st.handle_drawer_key(Key::Char('f'), &[], Instant::now());
        assert_eq!(out.commands, vec!["+quest/finish #55=tok-step1"]);
        assert_eq!(st.drawer, None);

        // 2. Step 2 refitted in Works & Yard -> return to Rosalind in Exchange Hall
        st.drawer = Some(PortDrawerKind::Industry);
        st.observe_quest_step_badge(" [Step 2/8]".into());
        st.observe_quest_ready_turn_in(Some(QuestReadyTurnIn {
            quest_title: "Refit the Dray".into(),
            turn_in_name: "Rosalind Qureshi-Mbeki".into(),
            next_room_name: "Exchange Hall".into(),
            can_finish_now: false,
            finish_cmd: String::new(),
        }));
        let ind_txt = render_drawer(&mut st);
        assert!(
            ind_txt.contains(
                "[QUEST READY] Refit the Dray -> Return to Rosalind Qureshi-Mbeki (Exchange Hall)"
            ),
            "expected Step 2 Industry ready banner:\n{ind_txt}"
        );
        let out2 = st.handle_drawer_key(Key::Char('f'), &[], Instant::now());
        assert!(out2.commands.is_empty());
        assert_eq!(st.drawer, Some(PortDrawerKind::Industry));
    }

    #[test]
    fn trade_drawer_shows_missing_listing_desk_hint_when_step2_item_at_other_desk() {
        use ratatui::{Terminal, backend::TestBackend};
        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Trade);
        st.stowage_loaded = true;
        st.stowage.stores_days = 10;
        st.stowage.reaction_kg = 0;
        st.observe_quest_step_badge(" [Step 6/8]".into());
        st.observe_quest_trade_needs(vec![
            QuestTradeNeed {
                quest_title: "Stock the Locker and Tanks".into(),
                checkpoint_title: "Buy 10 provisions".into(),
                commodity_slug: "provisions".into(),
                target_quantity: 10,
                wants_buy: true,
                wants_sell: false,
                buy_step_missing: false,
                room_entry: "room.c08_chandlery".into(),
                room_name: "Co-op Chandlery".into(),
            },
            QuestTradeNeed {
                quest_title: "Stock the Locker and Tanks".into(),
                checkpoint_title: "Buy 5t propellant".into(),
                commodity_slug: "propellant".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: false,
                buy_step_missing: false,
                room_entry: "room.c07_exchange".into(),
                room_name: "Exchange Hall".into(),
            },
        ]);
        // At Co-op Chandlery: only Provisions Ask on board (no Propellant) -> shows Exchange Hall desk hint
        st.asks = vec![AskRow {
            listing_id: 301,
            good_id: "tacsim:provisions".into(),
            good_name: "Provisions".into(),
            vendor_name: "Co-op Chandlery".into(),
            shop: None,
            quantity: Some(40),
            sold_whole: false,
            unit_price_minor: Some(500),
            unit_mass_kg: 10,
            unit_vol_dm3: 10,
        }];
        let render_trade = |st: &mut PortWalkState| -> String {
            let backend = TestBackend::new(120, 20);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("draw");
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

        let chand_txt = render_trade(&mut st);
        assert!(
            chand_txt.contains("[DESK] Not listed here -> Try Exchange Hall (Esc:walk)"),
            "expected missing-listing desk hint:\n{chand_txt}"
        );

        // Once Propellant Ask is loaded (at Exchange Hall) -> desk hint disappears cleanly
        st.asks = vec![AskRow {
            listing_id: 302,
            good_id: "tacsim:propellant".into(),
            good_name: "Propellant".into(),
            vendor_name: "Exchange Hall".into(),
            shop: None,
            quantity: Some(50),
            sold_whole: false,
            unit_price_minor: Some(800),
            unit_mass_kg: 1000,
            unit_vol_dm3: 1000,
        }];
        let exch_txt = render_trade(&mut st);
        assert!(
            !exch_txt.contains("[DESK] Not listed here"),
            "desk hint should clear when matching ask is listed:\n{exch_txt}"
        );
    }

    #[test]
    fn sailing_drawer_shows_quest_arrived_step_ashore_and_exchange_handoff() {
        use ratatui::{Terminal, backend::TestBackend};
        let render_sailing = |st: &mut PortWalkState| -> String {
            let backend = TestBackend::new(120, 22);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("draw");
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

        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Sailing);
        st.aboard_ship = true;
        st.docked = true;
        st.docked_port = Some("stickney".into());
        st.stowage_loaded = true;
        st.stowage.reaction_kg = 0; // would normally trigger [PROVISIONS SHORT] Fuel if not arrived
        st.observe_quest_step_badge(" [Step 7/8]".into());
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Metals Down the Corridor".into(),
                checkpoint_title: "Deliver 5t metals".into(),
                commodity_slug: "metals".into(),
                target_quantity: 5,
                wants_buy: false,
                wants_sell: true,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Metals Down the Corridor".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );

        let aboard_txt = render_sailing(&mut st);
        assert!(
            aboard_txt.contains(
                "[QUEST ARRIVED] Docked at Stickney Yards -> l:Step Ashore (+ship/leave)"
            ),
            "expected docked arrived banner:\n{aboard_txt}"
        );
        assert!(!aboard_txt.contains("SHORT] Fuel"));
        let out = st.handle_drawer_key(Key::Char('l'), &[], Instant::now());
        assert_eq!(out.commands, vec!["+ship/leave"]);
        assert_eq!(st.drawer, None);

        // Once ashore at Stickney Yards -> prompts b:Exchange to sell metals
        st.drawer = Some(PortDrawerKind::Sailing);
        st.aboard_ship = false;
        st.current_venue = Some("stickney".into());
        let ashore_txt = render_sailing(&mut st);
        assert!(
            ashore_txt
                .contains("[QUEST ARRIVED] At Stickney Yards -> b:Exchange (Sell 5 x metals)"),
            "expected ashore Exchange handoff banner:\n{ashore_txt}"
        );
        let _ = st.handle_drawer_key(Key::Char('b'), &[], Instant::now());
        assert_eq!(st.drawer, Some(PortDrawerKind::Trade));
    }

    #[test]
    fn vehicle_bay_top_bar_distinguishes_recover_rig_first_vs_ore_hold_ready() {
        let mut st = PortWalkState::new();
        st.aboard_ship = true;
        st.active_location_key = "bay".into();
        st.stowage_loaded = true;
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));

        // 1. Mined ore still in rig hopper (hold 0t) -> [RECOVER RIG FIRST]
        let (top_empty, _) = st.hud_lines("kitty");
        assert!(
            top_empty.contains("[RECOVER RIG FIRST] Rig Bay:"),
            "expected [RECOVER RIG FIRST] in Vehicle Bay top bar:\n{top_empty}"
        );
        assert!(top_empty.contains("Hold: 0t carbon ore"), "{top_empty}");

        // 2. Rig recovered into ship hold + ready to turn in -> [ORE HOLD READY] & [QUEST READY]
        st.cargo_lots.push(CargoLotRow {
            good_id: "tacsim:carbon_ore".into(),
            good_name: "Carbon Ore".into(),
            quantity: 1,
        });
        st.observe_quest_ready_turn_in(Some(QuestReadyTurnIn {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            turn_in_name: "Rosalind Qureshi-Mbeki".into(),
            next_room_name: "Exchange Hall".into(),
            can_finish_now: false,
            finish_cmd: String::new(),
        }));
        let (top_ready, _) = st.hud_lines("kitty");
        assert!(
            top_ready.contains("[ORE HOLD READY] Rig Bay:"),
            "expected [ORE HOLD READY] in Vehicle Bay top bar:\n{top_ready}"
        );
        assert!(top_ready.contains("Hold: 1t carbon ore"), "{top_ready}");
        assert!(
            top_ready.contains("[QUEST READY] +ship/leave -> Turn in to Rosalind Qureshi-Mbeki"),
            "{top_ready}"
        );
    }

    #[test]
    fn npc_interact_label_tie_breaks_guided_marker_over_optional_and_displays_step_badge() {
        let mut st = PortWalkState::new();
        st.observe_quest_markers(&[
            QuestMarker {
                npc_id: "#42".into(),
                npc_name: "Maren Halvorsen".into(),
                marker: "available".into(),
                symbol: "!".into(),
                quest_key: "side.extra_shift".into(),
                quest_title: "Optional Dockside Shift".into(),
                category: "optional".into(),
                command: String::new(),
            },
            QuestMarker {
                npc_id: "#42".into(),
                npc_name: "Maren Halvorsen".into(),
                marker: "available".into(),
                symbol: "!".into(),
                quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll".into(),
                quest_title: "First Papers at the Registry".into(),
                category: "guided".into(),
                command: String::new(),
            },
        ]);
        let best = st
            .find_quest_marker("#42", "Maren Halvorsen")
            .expect("guided marker wins equal urgency");
        assert_eq!(
            best.quest_key,
            "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"
        );
        assert_eq!(
            st.format_npc_interact_label("#42", "Maren Halvorsen", true),
            "[!] Maren Halvorsen — Quest Available [Step 1/8] (+1 more)"
        );
        st.selected_npc_name = "Maren Halvorsen".into();
        assert_eq!(
            st.selected_npc_quest_marker().map(|m| m.quest_key.as_str()),
            Some("tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll")
        );
    }

    #[test]
    fn jobs_drawer_shows_quest_ready_turn_in_and_corridor_captain_mastery_banners() {
        let render_drawer = |st: &mut PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(120, 20);
            let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
            terminal
                .draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("render jobs drawer");
            terminal
                .backend()
                .buffer()
                .content
                .iter()
                .map(|c| c.symbol())
                .collect()
        };

        // 1. Active quest ready to turn in here -> [QUEST READY] + f submits +quest/finish
        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Jobs);
        st.observe_quest_step_badge(" [Step 6/8]".into());
        st.observe_quest_ready_turn_in(Some(QuestReadyTurnIn {
            quest_title: "Stock the Locker and Tanks".into(),
            turn_in_name: "Ilse Oduya-Brandt".into(),
            next_room_name: "Registry & Co-op Desk".into(),
            can_finish_now: true,
            finish_cmd: "+quest/finish #18=tok-step2".into(),
        }));
        let ready_txt = render_drawer(&mut st);
        assert!(
            ready_txt.contains(
                "[QUEST READY] Stock the Locker and Tanks -> f:Turn In to Ilse Oduya-Brandt (+quest/finish) [Step 6/8]"
            ),
            "{ready_txt}"
        );
        let out_turn = st.handle_drawer_key(Key::Char('f'), &[], Instant::now());
        assert_eq!(out_turn.commands, vec!["+quest/finish #18=tok-step2"]);
        assert_eq!(st.drawer, None);

        // 2. Post-graduation 8/8 Corridor Captain -> green open contracts banner with f:haul & s:survey
        st.observe_quest_ready_turn_in(None);
        st.observe_quest_tour_mastered(true);
        st.drawer = Some(PortDrawerKind::Jobs);
        let master_txt = render_drawer(&mut st);
        assert!(
            master_txt.contains("[★ CORRIDOR CAPTAIN 8/8] Tour Complete"),
            "{master_txt}"
        );
        let out_haul = st.handle_drawer_key(Key::Char('f'), &[], Instant::now());
        assert_eq!(
            out_haul.open_jobs,
            Some((JobsTab::Board, Some("haul".to_owned())))
        );
        let out_survey = st.handle_drawer_key(Key::Char('s'), &[], Instant::now());
        assert_eq!(
            out_survey.open_jobs,
            Some((JobsTab::Board, Some("survey".to_owned())))
        );
    }

    #[test]
    fn sailing_drawer_guards_step6_with_recover_rig_first_and_ore_hold_ready() {
        let render_drawer_buf = |st: &mut PortWalkState| -> ratatui::buffer::Buffer {
            let backend = ratatui::backend::TestBackend::new(120, 22);
            let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
            terminal
                .draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("render sailing drawer");
            terminal.backend().buffer().clone()
        };
        let buf_text = |buf: &ratatui::buffer::Buffer| -> String {
            buf.content.iter().map(|c| c.symbol()).collect()
        };
        let line_fg = |buf: &ratatui::buffer::Buffer, needle: &str| -> Option<Color> {
            for y in 0..buf.area.height {
                let row: String = (0..buf.area.width).map(|x| buf[(x, y)].symbol()).collect();
                if let Some(col) = row.find(needle) {
                    return Some(buf[(col as u16, y)].fg);
                }
            }
            None
        };

        let mut st = PortWalkState::new();
        st.drawer = Some(PortDrawerKind::Sailing);
        st.observe_quest_step_badge(" [Step 4/8]".into());
        st.observe_quest_guidance(
            None,
            Some(QuestDestinationHint {
                quest_title: "Scan, Sound, and Mine a Landing Site".into(),
                port_id: "ceres".into(),
                port_label: "Ceres Freeport".into(),
            }),
        );
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));

        // 1. Landed at Freeport Commons with 0t carbon_ore stowed -> LightRed [RECOVER RIG FIRST] + v emits +tv/1 recover go
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
            Instant::now(),
        );
        let rec_buf = render_drawer_buf(&mut st);
        let rec_txt = buf_text(&rec_buf);
        assert!(
            rec_txt.contains(
                "[RECOVER RIG FIRST] Stow mined carbon ore before return! (v:+tv/1 recover go) [Step 4/8]"
            ),
            "{rec_txt}"
        );
        assert_eq!(
            line_fg(&rec_buf, "[RECOVER RIG FIRST]"),
            Some(Color::LightRed),
            "recover rig first alert should render in LightRed"
        );
        let out_rec = st.handle_drawer_key(Key::Char('v'), &[], Instant::now());
        assert_eq!(out_rec.commands, vec!["+tv/1 recover go"]);

        // 2. Rig recovered (1t carbon_ore in hold) -> Green [ORE HOLD READY] Return: Ceres Freeport
        st.observe_port_trade(
            &serde_json::json!({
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
            Instant::now(),
        );
        let ready_buf = render_drawer_buf(&mut st);
        let ready_txt = buf_text(&ready_buf);
        assert!(
            ready_txt.contains("[ORE HOLD READY] Return: Ceres Freeport (g:select) [Step 4/8]"),
            "{ready_txt}"
        );
        assert_eq!(
            line_fg(&ready_buf, "[ORE HOLD READY]"),
            Some(Color::Green),
            "ore hold ready banner should render in Green"
        );
        assert!(
            ready_txt.contains("[READY TO LEAVE] Fuel 10/1 t · Provisions 10/1 d"),
            "{ready_txt}"
        );
        let out_noop = st.handle_drawer_key(Key::Char('v'), &[], Instant::now());
        assert!(out_noop.commands.is_empty());

        // 3. Fallback Step 3 (quest_dest_port = None) still renders Green [ORE HOLD READY] + pre-flight summary
        st.observe_quest_guidance(None, None);
        let fallback_buf = render_drawer_buf(&mut st);
        let fallback_txt = buf_text(&fallback_buf);
        assert!(
            fallback_txt.contains("[ORE HOLD READY] Return: Ceres Freeport (g:select) [Step 4/8]"),
            "{fallback_txt}"
        );
        assert!(
            fallback_txt.contains("[READY TO LEAVE] Fuel 10/1 t · Provisions 10/1 d"),
            "{fallback_txt}"
        );
    }

    #[test]
    fn vehicle_bay_interactable_transitions_live_from_recover_rig_to_bay_exit_on_ore_stowage() {
        let mut st = PortWalkState::new();
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        if !st.ship_rooms.iter().any(|r| r.entry_id == "bay") {
            st.ship_rooms.push(RoomGeom {
                entry_id: "bay".into(),
                name: "Vehicle Bay".into(),
                kind: "bay",
                floor: 0,
                min_x: -4.0,
                max_x: 4.0,
                min_y: -4.0,
                max_y: 4.0,
            });
        }
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "tacsim".into(),
            json!({
                "mode": "interior",
                "room": "bay",
                "hull_name": "Starling",
                "unit_type": "tacsim.unit.dray_p"
            }),
        );
        let bay_view = RoomView {
            id: "#91".into(),
            name: "M/V Starling - Vehicle Bay".into(),
            desc: mush_proto::RichText::plain("Surface rig bay."),
            contents: vec![],
            exits: vec![],
            zone: None,
            ambient,
        };
        st.observe_room(&bay_view, Some("Pilot"));
        assert_eq!(st.active_location_key, "bay");

        // 0t ore stowed -> slot 0 is [Q] Recover Rig (+tv/1 recover go)
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
            Instant::now(),
        );
        assert_eq!(
            st.interactables[0].label,
            "[Q] Recover Rig (+tv/1 recover go)"
        );
        assert_eq!(
            st.interactables[0].action,
            InteractAction::Command("+tv/1 recover go")
        );

        // 1t carbon_ore stowed -> slot 0 automatically flips to [Q] Return to Cargo Hold (+tv/bay out) without duplicates
        st.observe_port_trade(
            &serde_json::json!({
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
            Instant::now(),
        );
        assert_eq!(
            st.interactables[0].label,
            "[Q] Return to Cargo Hold (+tv/bay out)"
        );
        assert_eq!(
            st.interactables[0].action,
            InteractAction::Command("+tv/bay out")
        );
        assert_eq!(
            st.interactables
                .iter()
                .filter(|t| t.action == InteractAction::Command("+tv/bay out"))
                .count(),
            1,
            "should not duplicate Return to Cargo Hold interactable"
        );
    }

    #[test]
    fn nearby_interactables_show_focused_npc_quest_brief_and_distinct_marker_colors() {
        let mut st = PortWalkState::new();
        st.interactables = vec![InteractableTarget {
            label: "[!] Maren Halvorsen — Quest Available [Step 1/8]".to_string(),
            action: InteractAction::OpenNpc {
                id: "#11".to_string(),
                name: "Maren Halvorsen".to_string(),
            },
            x_m: 1.0,
            y_m: 1.0,
            floor: 0,
        }];
        st.focus_idx = 0;

        // 1. Marker fallback subtitle when no live NpcQuestBrief is populated yet
        st.observe_quest_markers(&[crate::tui::quests::QuestMarker {
            npc_id: "#11".to_string(),
            npc_name: "Maren Halvorsen".to_string(),
            marker: "available".to_string(),
            symbol: "!".to_string(),
            quest_key: crate::tui::quests::GUIDED_TOUR_KEYS[0].to_string(),
            quest_title: "First Papers at the Registry".to_string(),
            category: "guided".to_string(),
            command: String::new(),
        }]);
        let (sub_offer, col_offer) = st
            .focused_interactable_quest_subtitle()
            .expect("offer subtitle");
        assert_eq!(sub_offer, "Offer: First Papers at the Registry");
        assert_eq!(col_offer, Color::Yellow);

        // 2. Live NpcQuestBrief overrides with real-time readiness & renders inside Nearby Interactables
        st.observe_npc_quest_briefs(vec![NpcQuestBrief {
            npc_name: "Maren Halvorsen".to_string(),
            status_line: "Next: Enroll at Registry (+coop/enroll) | [READY]".to_string(),
            ready: true,
            quick_action_key: Some('f'),
            quick_action_label: "Complete".to_string(),
            quick_action_cmd: "+quest/finish Maren".to_string(),
        }]);
        let (sub_brief, col_brief) = st
            .focused_interactable_quest_subtitle()
            .expect("brief subtitle");
        assert!(sub_brief.contains("[READY]"));
        assert_eq!(col_brief, Color::Green);

        let backend = ratatui::backend::TestBackend::new(140, 14);
        let mut term = ratatui::Terminal::new(backend).expect("terminal");
        term.draw(|f| st.draw_bottom_panel(f, f.area(), true, &|_| {}))
            .expect("draw bottom panel");
        let buf = term.backend().buffer();
        let rendered: String = (0..buf.area.height)
            .map(|y| {
                (0..buf.area.width)
                    .map(|x| buf[(x, y)].symbol())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            rendered.contains("Next: Enroll at Registry (+coop/enroll)"),
            "expected focused NPC quest brief inside Nearby Interactables:\n{rendered}"
        );
    }

    #[test]
    fn hud_lines_shows_step_badge_recover_rig_deck_and_ore_hold_ready() {
        let mut st = PortWalkState::new();
        st.aboard_ship = true;
        st.active_location_key = "bridge".into();
        st.observe_quest_step_badge(" [Step 4/8]".to_string());
        st.observe_quest_ship_target(Some("bay"));
        st.quest_dest_port = Some(crate::tui::quests::QuestDestinationHint {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            port_id: "ceres".into(),
            port_label: "Ceres Freeport".into(),
        });
        st.observe_quest_mining_status(Some(crate::tui::quests::QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));

        // 1. Post-mine with 0t ore stowed while on bridge -> [RECOVER RIG FIRST -> Deck: Vehicle Bay (+tv/1 recover go)] [Step 4/8]
        let now = std::time::Instant::now();
        let _ = st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
            now,
        );
        let (top_rec, _) = st.hud_lines("kitty");
        assert!(
            top_rec
                .contains("[RECOVER RIG FIRST -> Deck: Vehicle Bay (+tv/1 recover go)] [Step 4/8]"),
            "expected rig-recovery deck cue with Step 4/8:\n{top_rec}"
        );
        assert!(
            !top_rec.contains("[QUEST] Dest: Ceres Freeport"),
            "must not show premature Dest before rig recovery:\n{top_rec}"
        );

        // 2. After rig recovery (1t carbon_ore stowed) while in airlock targeting bridge -> [QUEST -> Deck: Bridge] [Step 4/8] & [ORE HOLD READY] Dest: Ceres Freeport
        st.active_location_key = "airlock".into();
        st.observe_quest_ship_target(Some("bridge"));
        let _ = st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000, "tank_kg": 10000, "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
            now,
        );
        let (top_ore, _) = st.hud_lines("kitty");
        assert!(
            top_ore.contains("[QUEST -> Deck: Bridge] [Step 4/8]"),
            "expected Bridge deck cue with Step 4/8:\n{top_ore}"
        );
        assert!(
            top_ore.contains("[ORE HOLD READY] Dest: Ceres Freeport [Step 4/8]"),
            "expected [ORE HOLD READY] Dest cue with Step 4/8:\n{top_ore}"
        );
    }

    #[test]
    fn port_drawers_suppress_premature_ready_turn_in_during_step6_rig_recovery() {
        let render_drawer_buf = |st: &mut PortWalkState| -> ratatui::buffer::Buffer {
            let backend = ratatui::backend::TestBackend::new(120, 20);
            let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
            terminal
                .draw(|f| st.draw_drawer_box(f, f.area(), true))
                .expect("render port drawer");
            terminal.backend().buffer().clone()
        };
        let buf_text = |buf: &ratatui::buffer::Buffer| -> String {
            buf.content.iter().map(|c| c.symbol()).collect()
        };
        let line_fg = |buf: &ratatui::buffer::Buffer, needle: &str| -> Option<Color> {
            for y in 0..buf.area.height {
                let row: String = (0..buf.area.width).map(|x| buf[(x, y)].symbol()).collect();
                if let Some(col) = row.find(needle) {
                    return Some(buf[(col as u16, y)].fg);
                }
            }
            None
        };

        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_quest_step_badge(" [Step 4/8]".into());
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        st.observe_quest_ready_turn_in(Some(QuestReadyTurnIn {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            turn_in_name: "Rosalind Qureshi-Mbeki".into(),
            next_room_name: "Ceres Exchange".into(),
            can_finish_now: true,
            finish_cmd: "+quest/finish #31=tok6".into(),
        }));

        // 1. 0t carbon_ore stowed -> Trade, Jobs, Industry, and Co-op drawers all show LightRed [RECOVER RIG FIRST]
        //    and pressing `f` dispatches +tv/1 recover go (never premature +quest/finish).
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
            now,
        );
        for kind in [
            PortDrawerKind::Trade,
            PortDrawerKind::Jobs,
            PortDrawerKind::Industry,
            PortDrawerKind::Coop,
        ] {
            st.drawer = Some(kind);
            let buf = render_drawer_buf(&mut st);
            let txt = buf_text(&buf);
            assert!(
                txt.contains(
                    "[RECOVER RIG FIRST] Stow mined carbon ore before turn-in! (f:+tv/1 recover go) [Step 4/8]"
                ),
                "expected [RECOVER RIG FIRST] in drawer {kind:?}:\n{txt}"
            );
            assert!(
                !txt.contains("[QUEST READY]"),
                "premature [QUEST READY] leaked in drawer {kind:?}:\n{txt}"
            );
            assert_eq!(
                line_fg(&buf, "[RECOVER RIG FIRST]"),
                Some(Color::LightRed),
                "expected LightRed in drawer {kind:?}"
            );
            let out = st.handle_drawer_key(Key::Char('f'), &[], now);
            assert_eq!(
                out.commands,
                vec!["+tv/1 recover go"],
                "expected f hotkey to recover rig in drawer {kind:?}"
            );
        }

        // 2. Rig recovered (1t carbon_ore stowed) -> Green [QUEST READY] resumes & f dispatches +quest/finish
        st.observe_port_trade(
            &serde_json::json!({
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
            now,
        );
        st.drawer = Some(PortDrawerKind::Jobs);
        let ready_buf = render_drawer_buf(&mut st);
        let ready_txt = buf_text(&ready_buf);
        assert!(ready_txt.contains("[QUEST READY]"), "{ready_txt}");
        assert!(!ready_txt.contains("[RECOVER RIG FIRST]"), "{ready_txt}");
        assert_eq!(line_fg(&ready_buf, "[QUEST READY]"), Some(Color::Green));
        let out_fin = st.handle_drawer_key(Key::Char('f'), &[], now);
        assert_eq!(out_fin.commands, vec!["+quest/finish #31=tok6"]);
    }

    #[test]
    fn nearby_interactables_guard_step6_npc_turn_in_and_color_recover_rig_lightred() {
        use ratatui::Terminal;
        use ratatui::backend::TestBackend;

        let render_bottom = |st: &PortWalkState| -> ratatui::buffer::Buffer {
            let backend = TestBackend::new(140, 12);
            let mut terminal = Terminal::new(backend).expect("terminal");
            terminal
                .draw(|f| st.draw_bottom_panel(f, f.area(), true, &|_| {}))
                .expect("render bottom panel");
            terminal.backend().buffer().clone()
        };
        let line_fg = |buf: &ratatui::buffer::Buffer, needle: &str| -> Option<Color> {
            for y in 0..buf.area.height {
                let row: String = (0..buf.area.width).map(|x| buf[(x, y)].symbol()).collect();
                if let Some(col) = row.find(needle) {
                    return Some(buf[(col as u16, y)].fg);
                }
            }
            None
        };

        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        st.observe_port_trade(
            &json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
            now,
        );

        // 1. Ceres Exchange with Rosalind turn_in marker while 0t carbon_ore stowed -> LightRed Recover Rig First
        let mut ex_amb = std::collections::BTreeMap::new();
        ex_amb.insert("tacsim".into(), json!({ "npc_ids": ["#31"] }));
        let ex_view = RoomView {
            id: "#70".into(),
            name: "Ceres Exchange".into(),
            desc: mush_proto::RichText::plain("Commodities exchange."),
            exits: Vec::new(),
            contents: vec![mush_proto::ObjRef {
                id: "#31".into(),
                name: "Rosalind Qureshi-Mbeki".into(),
            }],
            zone: None,
            ambient: ex_amb,
        };
        st.observe_quest_markers(
            &super::super::quests::parse_marks_frame(&json!({ "marks": [{
                "npc_id": "#31",
                "npc_name": "Rosalind Qureshi-Mbeki",
                "marker": "turn_in",
                "quest_key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                "title": "Scan, Sound, and Mine a Landing Site",
                "category": "guided"
            }] }))
            .1,
        );
        st.observe_room(&ex_view, Some("Pilot"));
        assert!(
            st.interactables
                .iter()
                .any(|it| it.label == "[!] Rosalind Qureshi-Mbeki — Recover Rig First [Step 4/8]"),
            "expected guarded Rosalind label, got: {:?}",
            st.interactables
                .iter()
                .map(|i| &i.label)
                .collect::<Vec<_>>()
        );
        let sub = st
            .focused_interactable_quest_subtitle()
            .expect("focused subtitle");
        assert!(sub.0.contains("[RECOVER RIG FIRST]"), "sub: {}", sub.0);
        assert_eq!(sub.1, Color::LightRed);
        let ex_buf = render_bottom(&st);
        assert_eq!(
            line_fg(&ex_buf, "Rosalind Qureshi-Mbeki"),
            Some(Color::LightRed)
        );

        // 2. Cargo Hold aboard Dray-P while 0t carbon_ore stowed -> LightRed Enter Vehicle Bay — Recover Rig
        let mut hold_amb = std::collections::BTreeMap::new();
        hold_amb.insert(
            "tacsim".into(),
            json!({
                "mode": "interior",
                "room": "hold",
                "hull_name": "Starling",
                "unit_type": "tacsim.unit.dray_p"
            }),
        );
        let hold_view = RoomView {
            id: "#54".into(),
            name: "M/V Starling - Cargo Hold".into(),
            desc: mush_proto::RichText::plain("Main cargo deck."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: hold_amb,
        };
        st.observe_room(&hold_view, Some("Pilot"));
        if !st.ship_rooms.iter().any(|r| r.entry_id == "bay") {
            st.ship_rooms.push(RoomGeom {
                entry_id: "bay".into(),
                name: "Vehicle Bay".into(),
                kind: "bay",
                floor: 0,
                min_x: -4.0,
                max_x: 4.0,
                min_y: -4.0,
                max_y: 4.0,
            });
            st.observe_room(&hold_view, Some("Pilot"));
        }
        assert!(
            st.interactables
                .iter()
                .any(|it| it.label == "[!] Enter Vehicle Bay — Recover Rig (+tv/bay in)"),
            "expected guarded bay hatch label, got: {:?}",
            st.interactables
                .iter()
                .map(|i| &i.label)
                .collect::<Vec<_>>()
        );
        let hold_buf = render_bottom(&st);
        assert_eq!(
            line_fg(&hold_buf, "Enter Vehicle Bay"),
            Some(Color::LightRed)
        );

        // 3. Vehicle Bay while 0t carbon_ore stowed -> LightRed Recover Rig (+tv/1 recover go)
        let mut bay_amb = std::collections::BTreeMap::new();
        bay_amb.insert(
            "tacsim".into(),
            json!({
                "mode": "interior",
                "room": "bay",
                "hull_name": "Starling",
                "unit_type": "tacsim.unit.dray_p"
            }),
        );
        let bay_view = RoomView {
            id: "#55".into(),
            name: "M/V Starling - Vehicle Bay".into(),
            desc: mush_proto::RichText::plain("Surface rover bay."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: bay_amb,
        };
        st.observe_room(&bay_view, Some("Pilot"));
        assert_eq!(
            st.interactables[0].label,
            "[Q] Recover Rig (+tv/1 recover go)"
        );
        let bay_buf = render_bottom(&st);
        assert_eq!(line_fg(&bay_buf, "Recover Rig"), Some(Color::LightRed));

        // 4. Return to Ceres Exchange & stow 1t carbon_ore via live observe_port_trade -> Rosalind flips live to Green Turn In Quest
        st.observe_room(&ex_view, Some("Pilot"));
        st.observe_port_trade(
            &json!({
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
            now,
        );
        assert!(
            st.interactables
                .iter()
                .any(|it| it.label == "[?] Rosalind Qureshi-Mbeki — Turn In Quest [Step 4/8]"),
            "expected Rosalind to flip live to Turn In Quest, got: {:?}",
            st.interactables
                .iter()
                .map(|i| &i.label)
                .collect::<Vec<_>>()
        );
        let ready_sub = st
            .focused_interactable_quest_subtitle()
            .expect("focused subtitle after recovery");
        assert_eq!(
            ready_sub.0,
            "Complete: Scan, Sound, and Mine a Landing Site"
        );
        assert_eq!(ready_sub.1, Color::Green);
        let ready_buf = render_bottom(&st);
        assert_eq!(
            line_fg(&ready_buf, "Rosalind Qureshi-Mbeki"),
            Some(Color::Green)
        );
    }

    #[test]
    fn walk_quick_action_f_hotkey_and_bay_hud_guard_step5_and_step6() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.aboard_ship = true;
        st.active_location_key = "bay".into();
        st.stowage_loaded = true;
        st.observe_quest_mining_status(Some(QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: true,
            sound_done: true,
            mine_done: true,
            recover_rig: true,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));

        // 1. Step 3 post-mine with 0t ore stowed -> Vehicle Bay HUD suppresses premature Return:,
        //    bottom legend shows [!] f:Recover Rig (+tv/1 recover go), and pressing 'f' runs +tv/1 recover go.
        let (top_rec, bot_rec) = st.hud_lines("kitty");
        assert!(top_rec.contains("[RECOVER RIG FIRST]"), "{top_rec}");
        assert!(top_rec.contains("(+tv/1 recover go)"), "{top_rec}");
        assert!(
            !top_rec.contains("Return:"),
            "must not show premature Return before rig recovery:\n{top_rec}"
        );
        assert!(
            bot_rec.starts_with("[!] f:Recover Rig (+tv/1 recover go)  |  "),
            "expected recover quick legend:\n{bot_rec}"
        );
        let out_rec = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_rec.commands, vec!["+tv/1 recover go"]);

        // 2. Rig recovered (1t carbon_ore stowed) -> Vehicle Bay HUD flips to (+tv/bay out) + Return: Ceres Freeport,
        //    bottom legend flips to [Q] f:Back to Hold (+tv/bay out), and 'f' runs +tv/bay out.
        st.cargo_lots.push(CargoLotRow {
            good_id: "tacsim:carbon_ore".into(),
            good_name: "Carbon Ore".into(),
            quantity: 1,
        });
        let (top_ore, bot_ore) = st.hud_lines("kitty");
        assert!(top_ore.contains("[ORE HOLD READY]"), "{top_ore}");
        assert!(top_ore.contains("(+tv/bay out)"), "{top_ore}");
        assert!(
            top_ore.contains("Return: Ceres Freeport (+ship/plan ceres)"),
            "{top_ore}"
        );
        assert!(
            bot_ore.starts_with("[Q] f:Back to Hold (+tv/bay out)  |  "),
            "expected back-to-hold quick legend:\n{bot_ore}"
        );
        let out_bay_out = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_bay_out.commands, vec!["+tv/bay out"]);

        // 3. Step 2 refit with non-empty hold -> [!] f:Clear Hold (Exchange) opens Trade drawer;
        //    once cargo & stores are empty -> [Q] f:Refit Dray-P runs +coop/refit prospector.
        st.observe_quest_mining_status(None);
        st.aboard_ship = false;
        st.stowage.cargo_kg = 2000;
        st.stowage.stores_days = 5;
        st.observe_quest_coop_action(Some(QuestSuggestedAction {
            label: "Refit Dray-P".into(),
            command: "+coop/refit prospector".into(),
        }));
        let (_, bot_clear) = st.hud_lines("kitty");
        assert!(
            bot_clear.starts_with("[!] f:Clear Hold (Exchange)  |  "),
            "expected clear-hold legend:\n{bot_clear}"
        );
        let _ = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(st.drawer, Some(PortDrawerKind::Trade));

        st.drawer = None;
        st.cargo_lots.clear();
        st.stowage.cargo_kg = 0;
        st.stowage.stores_days = 0;
        let (_, bot_refit) = st.hud_lines("kitty");
        assert!(
            bot_refit.starts_with("[Q] f:Refit Dray-P (+coop/refit prospector)  |  "),
            "expected refit-ready legend:\n{bot_refit}"
        );
        let out_refit = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_refit.commands, vec!["+coop/refit prospector"]);
    }

    #[test]
    fn origin_port_restock_routes_to_chandlery_and_highlights_provisions_ask() {
        use ratatui::Terminal;
        use ratatui::backend::TestBackend;

        let mut st = PortWalkState::new();
        let make_room = |entry: &str, name: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "atlas".into(),
                json!({ "pack": "neighborhood.ceres_freeport", "entry": entry }),
            );
            mush_proto::RoomView {
                id: format!("#{entry}"),
                name: name.into(),
                desc: mush_proto::RichText::default(),
                exits: vec![],
                contents: vec![],
                zone: None,
                ambient,
            }
        };
        st.observe_room(
            &make_room("room.c07_exchange", "Exchange Hall"),
            Some("Pilot"),
        );
        st.observe_quest_objective_room(Some(("room.p11_service".into(), false)));
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                checkpoint_title: "Sell 1t carbon_ore at Stickney".into(),
                commodity_slug: "carbon_ore".into(),
                target_quantity: 1,
                wants_buy: false,
                wants_sell: true,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        st.stowage_loaded = true;
        st.stowage.cargo_kg = 1000;
        st.stowage.reaction_kg = 12_000;
        st.stowage.max_reaction_kg = 80_000;
        st.stowage.stores_days = 0;
        st.stowage.max_stores_days = 120;
        st.cargo_lots.push(CargoLotRow {
            good_id: "tacsim:carbon_ore".into(),
            good_name: "Carbon Ore".into(),
            quantity: 1,
        });

        // 1. At Ceres Exchange with 1t carbon_ore stowed & 0d stores -> routes to Co-op Chandlery
        let hop = st.next_quest_hop().expect("restock hop to Chandlery");
        assert_eq!(hop.target_room_name, "Co-op Chandlery");

        // 2. Trade Drawer at Exchange (no provisions ask) shows [RESTOCK] Buy provisions at Co-op Chandlery
        st.drawer = Some(PortDrawerKind::Trade);
        st.asks = vec![AskRow {
            listing_id: 101,
            good_id: "tacsim:metals".into(),
            good_name: "Metals".into(),
            vendor_name: "Freeport".into(),
            shop: None,
            quantity: Some(20),
            sold_whole: false,
            unit_price_minor: Some(2000),
            unit_mass_kg: 1000,
            unit_vol_dm3: 500,
        }];
        let render_drawer = |state: &mut PortWalkState| -> String {
            let backend = TestBackend::new(120, 24);
            let mut term = Terminal::new(backend).expect("term");
            term.draw(|f| state.draw_drawer_box(f, f.area(), true))
                .expect("draw");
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
        let exch_txt = render_drawer(&mut st);
        assert!(
            exch_txt.contains("[RESTOCK] Buy provisions at Co-op Chandlery"),
            "expected restock desk hint:\n{exch_txt}"
        );

        // 3. At Chandlery with Voyage Provisions ask -> highlights [RESTOCK] and `g` jumps & sets qty=10
        st.asks.push(AskRow {
            listing_id: 102,
            good_id: "tacsim:provisions".into(),
            good_name: "Voyage Provisions".into(),
            vendor_name: "Ceres Co-op".into(),
            shop: None,
            quantity: Some(50),
            sold_whole: false,
            unit_price_minor: Some(1000),
            unit_mass_kg: 4,
            unit_vol_dm3: 4,
        });
        let chand_txt = render_drawer(&mut st);
        assert!(
            chand_txt.contains("[RESTOCK] #102"),
            "expected [RESTOCK] ask badge:\n{chand_txt}"
        );
        let _ = st.handle_drawer_key(Key::Char('g'), &[], Instant::now());
        assert_eq!(st.trade_subtab, 0);
        assert_eq!(st.cursor_row, 1);
        assert_eq!(st.custom_trade_qty, Some(10));

        // 4. Once provisions are stocked -> routes cleanly to Berth Gallery (Board Ship)
        st.stowage.stores_days = 10;
        let berth_hop = st.next_quest_hop().expect("berth hop once stocked");
        assert!(
            berth_hop.target_room_name.contains("Board Ship"),
            "expected Berth Gallery boarding route once stocked: {berth_hop:?}"
        );
    }

    #[test]
    fn sailing_drawer_shows_restock_desk_and_step_ashore_hotkey_when_aboard_with_empty_stores() {
        use ratatui::Terminal;
        use ratatui::backend::TestBackend;

        let mut st = PortWalkState::new();
        st.current_venue = Some("ceres".into());
        st.aboard_ship = true;
        st.docked = true;
        st.settled_pad = false;
        st.docked_port = Some("ceres".into());
        st.stowage_loaded = true;
        st.stowage.cargo_kg = 1000;
        st.stowage.reaction_kg = 12_000;
        st.stowage.max_reaction_kg = 80_000;
        st.stowage.stores_days = 0;
        st.stowage.max_stores_days = 120;
        st.cargo_lots.push(CargoLotRow {
            good_id: "tacsim:carbon_ore".into(),
            good_name: "Carbon Ore".into(),
            quantity: 1,
        });
        st.observe_quest_guidance(
            Some(QuestTradeNeed {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                checkpoint_title: "Sell 1t carbon_ore at Stickney".into(),
                commodity_slug: "carbon_ore".into(),
                target_quantity: 1,
                wants_buy: false,
                wants_sell: true,
                ..QuestTradeNeed::default()
            }),
            Some(QuestDestinationHint {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        st.drawer = Some(PortDrawerKind::Sailing);

        let backend = TestBackend::new(120, 24);
        let mut term = Terminal::new(backend).expect("term");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw");
        let buf = term.backend().buffer();
        let txt: String = (0..buf.area.height)
            .map(|y| {
                (0..buf.area.width)
                    .map(|x| buf[(x, y)].symbol())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            txt.contains("[RESTOCK] Step ashore (l:+ship/leave) -> provisions at Co-op Chandlery"),
            "expected Sailing drawer aboard-ship restock handoff:\n{txt}"
        );

        let out = st.handle_drawer_key(Key::Char('l'), &[], Instant::now());
        assert_eq!(out.commands, vec!["+ship/leave"]);
        assert!(st.drawer.is_none());

        // Aboard ship interior wayfinding routes to airlock (Cycle Ashore) while stores are empty,
        // flipping cleanly to bridge once provisions are stocked.
        st.active_location_key = "bridge".into();
        let hop_restock = st.next_quest_hop().expect("airlock restock hop");
        assert!(
            hop_restock.target_room_name.contains("Cycle Ashore"),
            "expected airlock Cycle Ashore hop: {hop_restock:?}"
        );
        st.stowage.stores_days = 10;
        let hop_ready = st.next_quest_hop();
        assert!(
            hop_ready.is_none(),
            "already on bridge once stocked -> no airlock detour: {hop_ready:?}"
        );
    }

    #[test]
    fn step6_pre_expedition_restock_routes_station_exchange_and_airlock_before_boarding() {
        let mut st = PortWalkState::default();
        st.observe_room(
            &RoomView {
                id: "#10".into(),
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
            },
            Some("Pilot"),
        );
        st.observe_quest_objective_room(Some(("room.c07_exchange".into(), false)));
        st.observe_quest_mining_status(Some(super::super::quests::QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: false,
            sound_done: false,
            mine_done: false,
            recover_rig: false,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        st.observe_quest_step_badge("[Step 4/8]".into());
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "listings": [
                    {
                        "id": 201, "side": "ask", "good": "tacsim:metals", "item": "Metals",
                        "vendor": "Freeport", "qty": 20, "unit": "t",
                        "unit_price_minor": 2000, "unit_price": "20 cr", "funded": true
                    },
                    {
                        "id": 202, "side": "ask", "good": "tacsim:provisions", "item": "Voyage Provisions",
                        "vendor": "Co-op Chandlery", "qty": 40, "unit": "d",
                        "unit_price_minor": 1000, "unit_price": "10 cr", "funded": true
                    }
                ],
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
            Instant::now(),
        );

        // 1. Just refitted in Step 2 (0d provisions) -> defers boarding, routes to Co-op Chandlery, flags [RESTOCK] ask
        assert!(!st.needs_surface_expedition_boarding());
        assert_eq!(
            st.origin_port_restock_desk(),
            Some(("provisions", "room.c08_chandlery", "Co-op Chandlery"))
        );
        let target = st
            .resolved_station_quest_target()
            .expect("chandlery target");
        assert_eq!(target, ("room.c08_chandlery".to_string(), false));
        assert!(st.is_restock_ask(&st.asks[1]));
        st.drawer = Some(PortDrawerKind::Trade);
        st.handle_drawer_key(Key::Char('g'), &[], Instant::now());
        assert_eq!(st.cursor_row, 1);
        assert_eq!(st.custom_trade_qty, Some(10));

        // 2. Aboard Dray-P docked at Ceres with 0d provisions -> routes to airlock (Cycle Ashore)
        st.observe_room(
            &RoomView {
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
            },
            Some("Pilot"),
        );
        let airlock_hop = st.next_quest_hop().expect("airlock restock hop");
        assert!(
            airlock_hop.target_room_name.contains("Cycle Ashore"),
            "expected Cycle Ashore hop when docked with empty stores: {airlock_hop:?}"
        );

        // 2b. Sailing Drawer during Step 3 pre-mine shows [PROVISIONS SHORT] + Step ashore (l:+ship/leave) & 'l' dispatches +ship/leave
        st.drawer = Some(PortDrawerKind::Sailing);
        let backend = ratatui::backend::TestBackend::new(120, 24);
        let mut term = ratatui::Terminal::new(backend).expect("term");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw sailing");
        let buf = term.backend().buffer();
        let sail_txt: String = (0..buf.area.height)
            .map(|y| {
                (0..buf.area.width)
                    .map(|x| buf[(x, y)].symbol())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            sail_txt.contains("[PROVISIONS SHORT] Fuel 12/1 t · Provisions 0/1 d (1 d short)"),
            "expected Step 3 Sailing Drawer pre-flight check:\n{sail_txt}"
        );
        assert!(
            sail_txt
                .contains("[RESTOCK] Step ashore (l:+ship/leave) -> provisions at Co-op Chandlery"),
            "expected Step 3 Sailing Drawer Step Ashore cue:\n{sail_txt}"
        );
        let out = st.handle_drawer_key(Key::Char('l'), &[], Instant::now());
        // The lock lets out only who stands in it, so they walk there from the bridge first.
        assert_eq!(out.commands, vec!["goto passage"]);
        assert!(st.drawer.is_none());

        // 3. Provisions stocked -> flips cleanly to bridge (aboard) and Berth Gallery boarding (ashore)
        st.stowage.stores_days = 10;
        assert!(st.origin_port_restock_desk().is_none());
        assert!(st.needs_surface_expedition_boarding());
        assert!(st.next_quest_hop().is_none());
    }

    #[test]
    fn step6_docked_vehicle_bay_and_hold_guard_restock_and_pre_landing_launch() {
        let mut st = PortWalkState::new();
        st.observe_quest_objective_room(Some(("room.c07_exchange".into(), false)));
        st.observe_quest_mining_status(Some(super::super::quests::QuestSurfaceMiningStatus {
            quest_title: "Scan, Sound, and Mine a Landing Site".into(),
            target_ore_slug: "carbon_ore".into(),
            recommended_family: "carbon".into(),
            scan_done: false,
            sound_done: false,
            mine_done: false,
            recover_rig: false,
            rig_out: None,
            has_mine_step: true,
            site: "commons",
            ..Default::default()
        }));
        st.observe_quest_step_badge("[Step 4/8]".into());
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "listings": [],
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
            Instant::now(),
        );
        let make_ship_room = |comp: &str, docked: bool, settled_pad: bool, port: &str| RoomView {
            id: "#99".into(),
            name: format!("M/V Starling - {comp}"),
            desc: mush_proto::RichText::default(),
            exits: vec![],
            contents: vec![],
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "room": comp,
                    "docked": docked,
                    "settled_pad": settled_pad,
                    "port": port,
                    "unit_type": "tacsim.unit.dray_p"
                }),
            )]),
        };

        // 1. Docked at Ceres Freeport inside Vehicle Bay with 0d provisions
        if !st.ship_rooms.iter().any(|r| r.entry_id == "bay") {
            st.ship_rooms.push(RoomGeom {
                entry_id: "bay".into(),
                name: "Vehicle Bay".into(),
                kind: "bay",
                floor: 0,
                min_x: -4.0,
                max_x: 4.0,
                min_y: -4.0,
                max_y: 4.0,
            });
        }
        st.observe_room(&make_ship_room("bay", true, false, "ceres"), Some("Pilot"));
        assert_eq!(
            st.walk_quest_quick_action_label().as_deref(),
            Some("[!] f:Step Ashore to Restock (+ship/leave)")
        );
        let mut out_restock = WalkKeyOutcome::default();
        st.trigger_walk_quest_quick_action(&[], Instant::now(), &mut out_restock);
        assert_eq!(out_restock.commands, vec!["+ship/leave"]);
        let (bay_blocked_top, _) = st.hud_lines("kitty");
        assert!(
            bay_blocked_top.contains("[CHECK HOLD] Rig Bay:")
                && bay_blocked_top.contains("(+ship/leave)")
                && bay_blocked_top.contains("Restock provisions at Co-op Chandlery"),
            "expected docked bay restock HUD cue: {bay_blocked_top}"
        );
        assert_eq!(
            st.interactables[0].label,
            "[!] Step Ashore to Restock (+ship/leave)"
        );

        // 2. Cargo Hold while docked at Ceres pre-mine -> Enter Vehicle Bay is NOT highlighted with [Q]
        st.observe_room(&make_ship_room("hold", true, false, "ceres"), Some("Pilot"));
        assert!(
            st.interactables
                .iter()
                .any(|it| it.label == "Enter Vehicle Bay (+tv/bay in)"),
            "expected unhighlighted Enter Vehicle Bay while docked at Ceres before landing: {:?}",
            st.interactables
        );

        // 3. Provisions stocked while still docked at Ceres -> bay promotes Plan Freeport Commons
        st.stowage.stores_days = 10;
        st.observe_room(&make_ship_room("bay", true, false, "ceres"), Some("Pilot"));
        assert_eq!(
            st.walk_quest_quick_action_label().as_deref(),
            Some("[Q] f:Plan Freeport Commons (+ship/plan commons)")
        );
        let mut out_plan = WalkKeyOutcome::default();
        st.trigger_walk_quest_quick_action(&[], Instant::now(), &mut out_plan);
        assert_eq!(out_plan.commands, vec!["+ship/plan commons"]);
        let (bay_ready_top, _) = st.hud_lines("kitty");
        assert!(
            bay_ready_top.contains("[READY TO LEAVE] Rig Bay:")
                && bay_ready_top.contains("(+ship/plan commons)")
                && bay_ready_top.contains("Sail to Ceres landing site"),
            "expected docked stocked bay flight cue: {bay_ready_top}"
        );
        assert_eq!(
            st.interactables[0].label,
            "[Q] Plan Freeport Commons (+ship/plan commons)"
        );

        // 4. Settled on Freeport Commons surface pad -> restores normal Launch Surface Rig & [Q] Enter Vehicle Bay
        st.observe_room(&make_ship_room("bay", true, true, "commons"), Some("Pilot"));
        assert_eq!(st.walk_quest_quick_action_label().as_deref(), None);
        let (pad_top, _) = st.hud_lines("kitty");
        assert!(
            pad_top.contains("[QUEST] Rig Bay:") && pad_top.contains("(+tv/1 launch go)"),
            "expected surface pad launch cue: {pad_top}"
        );
        assert_eq!(
            st.interactables[0].label,
            "[Q] Launch Surface Rig (+tv/1 launch go)"
        );
        st.observe_room(
            &make_ship_room("hold", true, true, "commons"),
            Some("Pilot"),
        );
        assert_eq!(
            st.interactables[0].label,
            "[Q] Enter Vehicle Bay (+tv/bay in)"
        );
    }

    #[test]
    fn step7_sailing_drawer_shows_ore_recovery_hint_instead_of_buy_carbon_ore_when_hold_empty() {
        let mut st = PortWalkState::new();
        st.observe_quest_guidance(
            Some(super::super::quests::QuestTradeNeed {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                checkpoint_title: "Sell 1t carbon_ore at Stickney Yards".into(),
                commodity_slug: "carbon_ore".into(),
                target_quantity: 1,
                wants_buy: false,
                wants_sell: true,
                buy_step_missing: false,
                room_entry: "room.p11_service".into(),
                room_name: "Service Counter".into(),
            }),
            Some(super::super::quests::QuestDestinationHint {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        st.observe_port_trade(
            &serde_json::json!({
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
            Instant::now(),
        );
        st.drawer = Some(PortDrawerKind::Sailing);
        let backend = ratatui::backend::TestBackend::new(120, 24);
        let mut term = ratatui::Terminal::new(backend).expect("term");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw sailing");
        let buf = term.backend().buffer();
        let sail_txt: String = (0..buf.area.height)
            .map(|y| {
                (0..buf.area.width)
                    .map(|x| buf[(x, y)].symbol())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            sail_txt.contains("[ORE] Stow/mine carbon ore (+tv/1 recover go | +chart/ground)"),
            "expected Step 4 ore recovery hint in Sailing Drawer:\n{sail_txt}"
        );
        assert!(
            !sail_txt.contains("Buy carbon ore"),
            "must not mislead player to Buy carbon ore:\n{sail_txt}"
        );
        assert!(
            !sail_txt.contains("(b:Exchange)"),
            "must not suggest b:Exchange when only mined ore is missing:\n{sail_txt}"
        );
    }

    #[test]
    fn surface_pad_sailing_drawer_shows_no_market_note_instead_of_exchange_hint() {
        let mut st = PortWalkState::new();
        st.aboard_ship = true;
        st.docked = false;
        st.settled_pad = true;
        st.observe_quest_guidance(
            None,
            Some(super::super::quests::QuestDestinationHint {
                quest_title: "Scan, Sound, and Mine a Landing Site".into(),
                port_id: "ceres".into(),
                port_label: "Ceres Freeport".into(),
            }),
        );
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "listings": [],
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 0, "stores_limit_days": 120,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
            Instant::now(),
        );
        st.drawer = Some(PortDrawerKind::Sailing);
        let backend = ratatui::backend::TestBackend::new(120, 24);
        let mut term = ratatui::Terminal::new(backend).expect("term");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw sailing");
        let buf = term.backend().buffer();
        let sail_txt: String = (0..buf.area.height)
            .map(|y| {
                (0..buf.area.width)
                    .map(|x| buf[(x, y)].symbol())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            sail_txt.contains("[SURFACE PAD] No market here — return to station port to restock"),
            "expected surface pad no-market note in Sailing Drawer:\n{sail_txt}"
        );
        assert!(
            !sail_txt.contains("(b:Exchange)"),
            "must not show (b:Exchange) on an uninhabited surface landing pad:\n{sail_txt}"
        );
    }

    #[test]
    fn docked_ship_step_ashore_guards_step5_refit_origin_buy_and_arrival() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.aboard_ship = true;
        st.docked = true;
        st.settled_pad = false;
        st.current_venue = Some("ceres".into());
        st.active_location_key = "bridge".into();

        // 1. Step 2 refit aboard ship at Ceres with 10d stores -> [!] f:Step Ashore to Clear Hold (+ship/leave)
        st.observe_quest_coop_action(Some(super::super::quests::QuestSuggestedAction {
            label: "Refit Dray-P".into(),
            command: "+coop/refit prospector".into(),
        }));
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "listings": [],
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 4_000, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
            now,
        );
        assert_eq!(
            st.walk_quest_quick_action_label().as_deref(),
            Some("[!] f:Step Ashore to Clear Hold (+ship/leave)")
        );
        let out_clear = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_clear.commands, vec!["+ship/leave"]);

        // 2. Cargo empty (provisions & propellant may stay aboard) while still aboard ship -> [Q] f:Step Ashore to Refit (+ship/leave)
        st.observe_port_trade(
            &serde_json::json!({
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
            now,
        );
        assert_eq!(
            st.walk_quest_quick_action_label().as_deref(),
            Some("[Q] f:Step Ashore to Refit (+ship/leave)")
        );
        let out_refit = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_refit.commands, vec!["+ship/leave"]);

        // 3. Step 6 origin procurement at Ceres with 0t metals -> [!] f:Step Ashore to Buy Cargo (+ship/leave)
        st.observe_quest_coop_action(None);
        st.observe_quest_ship_target(Some("airlock"));
        st.observe_quest_guidance(
            Some(super::super::quests::QuestTradeNeed {
                quest_title: "Deliver Metals to Stickney Yards".into(),
                checkpoint_title: "Buy 5t metals at Ceres Exchange".into(),
                commodity_slug: "metals".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: true,
                buy_step_missing: false,
                room_entry: "room.p07_receiving".into(),
                room_name: "Receiving Counter".into(),
            }),
            Some(super::super::quests::QuestDestinationHint {
                quest_title: "Deliver Metals to Stickney Yards".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        assert_eq!(
            st.walk_quest_quick_action_label().as_deref(),
            Some("[!] f:Step Ashore to Buy Cargo (+ship/leave)")
        );

        // 4. Arrived docked at Stickney Yards with 5t metals -> [Q] f:Step Ashore (+ship/leave)
        st.current_venue = Some("stickney".into());
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "venue": "stickney",
                "listings": [],
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5000, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
            now,
        );
        assert_eq!(
            st.walk_quest_quick_action_label().as_deref(),
            Some("[Q] f:Step Ashore (+ship/leave)")
        );
        let out_arr = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_arr.commands, vec!["+ship/leave"]);
    }

    #[test]
    fn ship_walk_hud_and_quick_action_guard_pre_undock_buy_restock_and_step7_missing_ore() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        st.aboard_ship = true;
        st.docked = true;
        st.settled_pad = false;
        st.active_location_key = "bridge".into();
        st.current_venue = Some("ceres".into());
        st.observe_quest_guidance(
            Some(super::super::quests::QuestTradeNeed {
                quest_title: "Metals Down the Corridor".into(),
                checkpoint_title: "Buy 5t metals at Ceres".into(),
                commodity_slug: "metals".into(),
                target_quantity: 5,
                wants_buy: true,
                wants_sell: true,
                buy_step_missing: false,
                room_entry: "room.p07_receiving".into(),
                room_name: "Receiving Counter".into(),
            }),
            Some(super::super::quests::QuestDestinationHint {
                quest_title: "Metals Down the Corridor".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        // 1. Step 6 missing metals at Ceres -> HUD shows [CHECK HOLD] Buy metals (+ship/leave)
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true, "venue": "ceres", "listings": [],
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
            now,
        );
        let (top_buy, _) = st.hud_lines("kitty");
        assert!(
            top_buy.contains("[CHECK HOLD] Buy metals (+ship/leave)"),
            "expected Step 6 Buy metals HUD guard:\n{top_buy}"
        );

        // 2. Step 6 metals loaded but 0d provisions -> HUD shows Restock provisions (+ship/leave)
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true, "venue": "ceres", "listings": [],
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5_000, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 0, "stores_limit_days": 120,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
            now,
        );
        let (top_restock, _) = st.hud_lines("kitty");
        assert!(
            top_restock.contains("[CHECK HOLD] Restock provisions (+ship/leave)"),
            "expected Step 6 Restock provisions HUD guard:\n{top_restock}"
        );

        // 3. Step 4 missing mined carbon_ore at Ceres -> HUD + quick action bind f:Recover Rig (+tv/1 recover go)
        st.observe_quest_guidance(
            Some(super::super::quests::QuestTradeNeed {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                checkpoint_title: "Sell 1t carbon_ore at Stickney Yards".into(),
                commodity_slug: "carbon_ore".into(),
                target_quantity: 1,
                wants_buy: false,
                wants_sell: true,
                buy_step_missing: false,
                room_entry: "room.p11_service".into(),
                room_name: "Service Counter".into(),
            }),
            Some(super::super::quests::QuestDestinationHint {
                quest_title: "Deliver Your Mined Ore to Market".into(),
                port_id: "stickney".into(),
                port_label: "Stickney Yards".into(),
            }),
        );
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true, "venue": "ceres", "listings": [],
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
            now,
        );
        let (top_s7, _) = st.hud_lines("kitty");
        assert!(
            top_s7.contains("[CHECK HOLD] Recover Rig (+tv/1 recover go)"),
            "expected Step 4 missing ore HUD guard:\n{top_s7}"
        );
        assert_eq!(
            st.walk_quest_quick_action_label().as_deref(),
            Some("[!] f:Recover Rig (+tv/1 recover go)")
        );
        let out_s7 = st.handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_s7.commands, vec!["+tv/1 recover go"]);
    }

    #[test]
    fn wave197_sim_drawer_parses_ship_sim_tournaments_cycles_filter_and_launches_drill() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "listings": [],
                "simulator": {
                    "is_ship_sim": true,
                    "rig_name": "Stickney Commercial Defense Rig",
                    "hull_name": "Phoenix",
                    "max_pods": 2,
                    "max_ai_per_side": 3,
                    "relay_delay_s": 222,
                    "relay_summary": "Under way — ~222 IC s light delay",
                    "arena": "proving_ground",
                    "match_state": "idle",
                    "slots": [],
                    "tournaments": [
                        {
                            "id": "gunnery",
                            "title": "Belt Gunnery Qualification",
                            "target_s": 180,
                            "my_best_score": 10400,
                            "my_best_rank": 1,
                            "leaderboard": [
                                {
                                    "rank": 1,
                                    "pilot_name": "Ada",
                                    "hull_name": "Phoenix",
                                    "score": 10400,
                                    "elapsed_ms": 68000,
                                    "digest": "abcdef012345",
                                    "relay_delay_s": 222
                                }
                            ]
                        },
                        {
                            "id": "gauntlet",
                            "title": "Scout Screen Skirmish",
                            "target_s": 240,
                            "leaderboard": []
                        }
                    ]
                }
            }),
            now,
        );

        let sim = st.simulator.as_ref().expect("simulator decoded");
        assert!(sim.is_ship_sim);
        assert_eq!(sim.relay_delay_s, 222);
        assert_eq!(sim.tournaments.len(), 2);
        assert_eq!(sim.tournaments[0].leaderboard[0].pilot_name, "Ada");

        // Open Sim drawer, cycle filter to Gunnery (`l`), verify filter wraps, then Enter launches drill & closes drawer.
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Sim, &[], &mut queries);
        assert_eq!(st.drawer, Some(PortDrawerKind::Sim));
        assert_eq!(st.sim_tour_filter, 0);

        st.handle_key(Key::Char('l'), false, false, &[], now);
        assert_eq!(st.sim_tour_filter, 1);

        let out = st.handle_key(Key::Enter, false, false, &[], now);
        assert_eq!(out.commands, vec!["SIM DRILL gunnery"]);
        assert_eq!(
            st.drawer, None,
            "Launching a sim drill must auto-close the drawer"
        );
    }

    #[test]
    fn the_simulator_center_offers_no_drill() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_port_trade(
            &serde_json::json!({
                "listings": [],
                "simulator": {
                    "is_ship_sim": false,
                    "room": "lobby",
                    "arena": "proving_ground",
                    "match_state": "idle",
                    "slots": [],
                    "tournaments": [{
                        "id": "gunnery",
                        "title": "Belt Gunnery Qualification",
                        "target_s": 180,
                        "leaderboard": []
                    }]
                }
            }),
            now,
        );
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Sim, &[], &mut queries);

        for key in [Key::Char('r'), Key::Char('n'), Key::Char('c')] {
            assert!(press(&mut st, key).commands.is_empty());
            assert_eq!(st.drawer, Some(PortDrawerKind::Sim));
        }
        press(&mut st, Key::Char('l'));
        let text = drawn_drawer(&st);
        assert!(!text.contains("SIM DRILL"), "{text}");
        assert!(!text.contains("launch drill below"), "{text}");
        // On a line of its own, for the career line is cut at the drawer's width.
        let on_its_own = |l: &str| l.contains(SIM_DRILLS_ELSEWHERE) && !l.contains("Career");
        assert!(text.lines().any(on_its_own), "{text}");
        let sheet: String = st
            .sim_honors_sheet_lines()
            .iter()
            .map(ToString::to_string)
            .collect();
        assert!(sheet.contains("Simulator Honors"), "{sheet}");
        assert!(!sheet.contains("SIM DRILL"), "{sheet}");

        // Enter on the fresh drawer, and on its last row.
        assert_eq!(press(&mut st, Key::Enter).commands, vec!["SIM TOURNAMENT"]);
        for _ in 0..SIM_LOADOUTS.len() {
            press(&mut st, Key::Down);
        }
        assert_eq!(press(&mut st, Key::Enter).commands, vec!["SIM START"]);
    }

    #[test]
    fn wave198_walk_emote_inference_expiry_and_hud_badge() {
        assert_eq!(
            infer_emote_from_command("say Hello crew!"),
            Some(WalkEmoteKind::Wave)
        );
        assert_eq!(
            infer_emote_from_command("\"Checking tanks."),
            Some(WalkEmoteKind::Talk)
        );
        assert_eq!(
            infer_emote_from_command("pose salutes sharply."),
            Some(WalkEmoteKind::Salute)
        );
        assert_eq!(
            infer_emote_from_command("+ship/plan stickney"),
            Some(WalkEmoteKind::Interact)
        );
        assert_eq!(infer_emote_from_command("look"), None);

        let t0 = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_player_command("pose salutes the dockmaster.", t0);
        assert_eq!(st.active_emote(), Some(WalkEmoteKind::Salute));
        let (top_active, _) = st.hud_lines("kitty");
        assert!(
            top_active.contains("[SALUTE]"),
            "expected [SALUTE] HUD badge:\n{top_active}"
        );

        let _ = st.tick(Duration::from_millis(50), t0 + Duration::from_secs(3));
        assert_eq!(st.active_emote(), None);
        let (top_expired, _) = st.hud_lines("kitty");
        assert!(
            !top_expired.contains("[SALUTE]"),
            "emote badge must clear after expiry:\n{top_expired}"
        );
    }

    #[test]
    fn wave199_ship_interior_hold_crew_and_bridge_interactables_wire_consoles_and_shortcuts() {
        let mut st = PortWalkState::new();
        let make_ship_room = |comp: &str, name: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                mush_proto::SmolStr::new_static("tacsim"),
                serde_json::json!({
                    "mode": "interior",
                    "unit": "tacsim.unit.dray",
                    "room": comp,
                    "hull_name": "Phoenix",
                    "docked": false,
                    "has_hold_console": comp == "hold",
                    "has_crew_log": comp == "crew",
                }),
            );
            RoomView {
                id: "#400".into(),
                name: name.to_string(),
                desc: String::new().into(),
                exits: vec![],
                contents: vec![],
                zone: None,
                ambient,
            }
        };

        // 1. Cargo Hold exposes Manifest Console & Engineering Sim descent interactables
        st.observe_room(&make_ship_room("hold", "Cargo Hold"), None);
        assert!(
            st.interactables
                .iter()
                .any(|i| i.action == InteractAction::Command("+ship/hold")),
            "Cargo Hold must expose +ship/hold manifest console interactable"
        );
        assert!(
            st.interactables
                .iter()
                .any(|i| i.action == InteractAction::Command("engineering")),
            "Cargo Hold must expose Engineering Sim Bay descent interactable"
        );

        // 2. Crew Quarters exposes Ship Log (+ship/orders) & Async Tournament Board (SIM TOURNAMENT)
        st.observe_room(&make_ship_room("crew", "Crew Compartment"), None);
        assert!(
            st.interactables
                .iter()
                .any(|i| i.action == InteractAction::Command("+ship/orders")),
            "Crew Quarters must expose +ship/orders ship log interactable"
        );
        assert!(
            st.interactables
                .iter()
                .any(|i| i.action == InteractAction::Command("SIM TOURNAMENT")),
            "Crew Quarters must expose SIM TOURNAMENT board interactable"
        );

        // 3. Bridge preserves Helm primary while exposing Engineering Sim Bay shortcut (passage)
        st.observe_room(&make_ship_room("bridge", "Bridge"), None);
        assert_eq!(
            st.interactables.first().map(|i| &i.action),
            Some(&InteractAction::TakeBridgeHelm)
        );
        assert!(
            st.interactables
                .iter()
                .any(|i| i.action == InteractAction::Command("passage")),
            "Bridge must expose Engineering Sim Bay descent shortcut"
        );
    }

    #[test]
    fn wave200_sim_debrief_decodes_renders_pb_and_triggers_refly_and_next_drill_hotkeys() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_port_trade(
            &serde_json::json!({
                "listings": [],
                "simulator": {
                    "is_ship_sim": true,
                    "rig_name": "Stickney Commercial Defense Rig",
                    "hull_name": "Phoenix",
                    "max_pods": 2,
                    "max_ai_per_side": 3,
                    "relay_delay_s": 222,
                    "arena": "proving_ground",
                    "match_state": "idle",
                    "slots": [],
                    "tournaments": [],
                    "last_debrief": {
                        "match_id": 9001,
                        "drill_id": "gunnery",
                        "drill_title": "Belt Gunnery Qualification",
                        "outcome": "win",
                        "score": 10950,
                        "elapsed_ms": 62000,
                        "kills": 3,
                        "hits": 9,
                        "shots": 10,
                        "integrity_pct": 96,
                        "rank": 1,
                        "is_new_pb": true,
                        "previous_best_score": 10400,
                        "digest": "abcdef012345",
                        "relay_delay_s": 222,
                        "next_drill_id": "gauntlet",
                        "next_drill_title": "Scout Screen Skirmish"
                    }
                }
            }),
            now,
        );
        let deb = st
            .simulator
            .as_ref()
            .and_then(|s| s.last_debrief.as_ref())
            .expect("last_debrief decoded");
        assert!(deb.is_new_pb);
        assert_eq!(deb.score, 10950);
        assert_eq!(deb.previous_best_score, Some(10400));
        assert_eq!(deb.next_drill_id, "gauntlet");

        // Open Sim drawer -> `r` launches Re-fly drill and closes drawer
        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Sim, &[], &mut queries);
        let refly = st.handle_key(Key::Char('r'), false, false, &[], now);
        assert_eq!(refly.commands, vec!["SIM DRILL gunnery"]);
        assert_eq!(st.drawer, None);

        // Re-open Sim drawer -> `n` launches Next Drill and closes drawer
        st.open_drawer(PortDrawerKind::Sim, &[], &mut queries);
        let next = st.handle_key(Key::Char('n'), false, false, &[], now);
        assert_eq!(next.commands, vec!["SIM DRILL gauntlet"]);
        assert_eq!(st.drawer, None);
    }

    #[test]
    fn wave202_deck_footing_badge_and_stair_transition_cues_track_vertical_movement() {
        let t0 = Instant::now();
        let mut st = PortWalkState::new();
        st.last_tick = Some(t0);
        let ship_room = |comp: &str, title: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "room": comp,
                    "hull_name": "Phoenix",
                    "docked": true,
                    "port": "ceres"
                }),
            );
            RoomView {
                id: "#100".into(),
                name: title.into(),
                zone: None,
                desc: "".into(),
                exits: Vec::new(),
                contents: Vec::new(),
                ambient,
            }
        };

        // 1. Start on Main deck (Passage) -> Deck: Main, no transition cue
        st.observe_room(
            &ship_room("passage", "Phoenix - Central Passage"),
            Some("Pilot"),
        );
        assert_eq!(st.deck_footing_badge(), Some("Deck: Main"));
        assert_eq!(st.active_deck_transition_cue(), None);

        // 2. Climb up to Bridge -> Deck: Upper + Climbing Stairs cue
        st.observe_room(&ship_room("bridge", "Phoenix - Bridge"), Some("Pilot"));
        assert_eq!(st.deck_footing_badge(), Some("Deck: Upper"));
        assert_eq!(st.active_deck_transition_cue(), Some("Climbing Stairs"));
        let (top_up, _) = st.hud_lines("kitty");
        assert!(top_up.contains("Deck: Upper"), "{top_up}");
        assert!(top_up.contains("Climbing Stairs"), "{top_up}");

        // 3. Descend to Engineering -> Deck: Lower + Descending Stairs cue
        st.observe_room(
            &ship_room("engineering", "Phoenix - Engineering"),
            Some("Pilot"),
        );
        assert_eq!(st.deck_footing_badge(), Some("Deck: Lower"));
        assert_eq!(st.active_deck_transition_cue(), Some("Descending Stairs"));

        // 4. Transition cue expires cleanly after 3s
        let _ = st.tick(Duration::from_millis(50), t0 + Duration::from_secs(3));
        assert_eq!(st.active_deck_transition_cue(), None);
    }

    #[test]
    fn wave204_sim_debrief_decodes_medal_tier_and_next_medal_gap() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_port_trade(
            &serde_json::json!({
                "listings": [],
                "simulator": {
                    "is_ship_sim": true,
                    "rig_name": "Stickney Commercial Defense Rig",
                    "hull_name": "Phoenix",
                    "max_pods": 2,
                    "max_ai_per_side": 3,
                    "relay_delay_s": 222,
                    "arena": "proving_ground",
                    "match_state": "idle",
                    "slots": [],
                    "tournaments": [],
                    "last_debrief": {
                        "match_id": 9002,
                        "drill_id": "gunnery",
                        "drill_title": "Belt Gunnery Qualification",
                        "outcome": "win",
                        "score": 9850,
                        "medal": "Gold",
                        "next_medal": "Ace",
                        "next_medal_score": 10500,
                        "elapsed_ms": 64000,
                        "kills": 3,
                        "hits": 9,
                        "shots": 10,
                        "integrity_pct": 94,
                        "rank": 2,
                        "is_new_pb": true,
                        "previous_best_score": 9400,
                        "digest": "aa11bb22cc33",
                        "relay_delay_s": 222,
                        "next_drill_id": "gauntlet",
                        "next_drill_title": "Scout Screen Skirmish"
                    }
                }
            }),
            now,
        );
        let deb = st
            .simulator
            .as_ref()
            .and_then(|s| s.last_debrief.as_ref())
            .expect("debrief decoded");
        assert_eq!(deb.medal.as_deref(), Some("Gold"));
        assert_eq!(deb.next_medal.as_deref(), Some("Ace"));
        assert_eq!(deb.next_medal_score, Some(10_500));
    }

    #[test]
    fn wave205_sim_career_cabinet_summarizes_medals_launches_recommended_on_c_and_renders_sheet_honors()
     {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_port_trade(
            &serde_json::json!({
                "listings": [],
                "simulator": {
                    "is_ship_sim": true,
                    "rig_name": "Stickney Commercial Defense Rig",
                    "hull_name": "Phoenix",
                    "max_pods": 2,
                    "max_ai_per_side": 3,
                    "relay_delay_s": 222,
                    "arena": "proving_ground",
                    "match_state": "idle",
                    "slots": [],
                    "tournaments": [
                        {
                            "id": "gunnery",
                            "title": "Belt Gunnery Qualification",
                            "target_s": 180,
                            "my_best_score": 10850,
                            "my_best_rank": 1,
                            "my_best_medal": "Ace",
                            "leaderboard": [
                                {
                                    "rank": 1,
                                    "pilot_name": "Vega",
                                    "hull_name": "Phoenix",
                                    "score": 10850,
                                    "medal": "Ace",
                                    "elapsed_ms": 58000,
                                    "digest": "11223344",
                                    "relay_delay_s": 222
                                }
                            ]
                        },
                        {
                            "id": "gauntlet",
                            "title": "Scout Screen Skirmish",
                            "target_s": 180,
                            "my_best_score": 9400,
                            "my_best_rank": 2,
                            "my_best_medal": "Gold",
                            "leaderboard": []
                        },
                        {
                            "id": "ford_hold",
                            "title": "Hold the Crossing",
                            "target_s": 210,
                            "my_best_score": null,
                            "my_best_rank": null,
                            "my_best_medal": null,
                            "leaderboard": []
                        }
                    ]
                }
            }),
            now,
        );

        let career = st.sim_career_summary().expect("career summary");
        assert_eq!(career.cleared_drills, 2);
        assert_eq!(career.total_drills, 3);
        assert_eq!(career.ace_count, 1);
        assert_eq!(career.gold_count, 1);
        assert_eq!(career.career_score, 20_250);
        assert_eq!(career.recommended_drill_id, "ford_hold");
        assert_eq!(
            career.recommended_action_label,
            "Launch Next: Hold the Crossing"
        );

        // Pressing 'c' in the Sim drawer launches the recommended drill and closes the drawer
        st.drawer = Some(PortDrawerKind::Sim);
        let out = st.handle_key(Key::Char('c'), false, false, &[], now);
        assert_eq!(out.commands, vec!["SIM DRILL ford_hold".to_string()]);
        assert_eq!(st.drawer, None);

        // Sheet honors surface summary and next drill
        let sheet_text: String = st
            .sim_honors_sheet_lines()
            .into_iter()
            .map(|l| l.to_string())
            .collect::<Vec<_>>()
            .join("\n");
        assert!(sheet_text.contains("Simulator Honors"));
        assert!(sheet_text.contains("2/3 Cleared · 1 Ace · 1 Gold · 20250 pts"));
        assert!(sheet_text.contains("Launch Next: Hold the Crossing"));
    }

    #[test]
    fn wave206_avatar_posture_badge_tracks_seated_stairs_walking_and_focus_attention() {
        let t0 = Instant::now();
        let mut st = PortWalkState::new();
        assert_eq!(st.avatar_posture_badge(t0), "At Ease");

        // 1. Focused interactable surfaces Attentive posture
        st.interactables.push(InteractableTarget {
            label: "Maren Halvorsen".to_string(),
            action: InteractAction::OpenDrawer(PortDrawerKind::Npc),
            x_m: 1.0,
            y_m: 1.0,
            floor: 0,
        });
        st.focus_idx = 0;
        assert_eq!(st.avatar_posture_badge(t0), "Attentive: Maren Halvorsen");

        // 2. Recent step switches cleanly to Walking, then relaxes back after 650ms
        st.last_step_at = Some(t0);
        assert_eq!(
            st.avatar_posture_badge(t0 + Duration::from_millis(200)),
            "Walking"
        );
        assert_eq!(
            st.avatar_posture_badge(t0 + Duration::from_millis(800)),
            "Attentive: Maren Halvorsen"
        );

        // 3. Stair transition and Seated Helm take precedence cleanly
        st.deck_transition_cue = Some(("Climbing Stairs", t0 + Duration::from_secs(2)));
        assert_eq!(st.avatar_posture_badge(t0), "Climbing Stairs");
        st.seated_at_helm = true;
        assert_eq!(st.avatar_posture_badge(t0), "Seated: Helm");
    }

    #[test]
    fn wave208_ship_deckplan_strip_highlights_active_compartment_stairs_and_sim_bay() {
        let mut st = PortWalkState::new();
        assert_eq!(st.ship_deckplan_strip(true), None);

        st.aboard_ship = true;
        st.active_location_key = "engineering".to_string();
        st.quest_ship_target = Some("bridge".to_string());

        let strip_utf8 = st.ship_deckplan_strip(true).expect("utf8 deckplan strip");
        assert!(strip_utf8.contains("BRG▲!"), "{strip_utf8}");
        assert!(strip_utf8.contains("PSG(CRW/LCK)"), "{strip_utf8}");
        assert!(strip_utf8.contains("HLD▼"), "{strip_utf8}");
        assert!(strip_utf8.contains("[SIM*]"), "{strip_utf8}");

        let strip_ascii = st.ship_deckplan_strip(false).expect("ascii deckplan strip");
        assert!(strip_ascii.contains("BRG^!"), "{strip_ascii}");
        assert!(strip_ascii.contains("HLDv"), "{strip_ascii}");
    }

    #[test]
    fn wave211_room_speaker_switches_avatar_posture_badge_to_listening_and_expires() {
        let t0 = Instant::now();
        let mut st = PortWalkState::new();
        st.actors.push(ActorEntry {
            id: "#401".to_string(),
            name: "Maren Halvorsen".to_string(),
            npc: true,
            x_m: 2.0,
            y_m: 3.0,
            floor: 0,
        });
        assert_eq!(st.active_room_speaker(t0), None);
        assert_eq!(st.avatar_posture_badge(t0), "At Ease");

        st.insert_speech_bubble(
            "#401".to_string(),
            "Welcome to Ceres Freeport, pilot.".to_string(),
            t0 + Duration::from_secs(5),
        );
        assert_eq!(
            st.active_room_speaker(t0 + Duration::from_secs(1)),
            Some(("Maren Halvorsen", "Welcome to Ceres Freeport, pilot."))
        );
        assert_eq!(
            st.avatar_posture_badge(t0 + Duration::from_secs(1)),
            "Listening: Maren Halvorsen"
        );
        // Once the speech bubble expires, posture smoothly returns to At Ease
        assert_eq!(st.active_room_speaker(t0 + Duration::from_secs(6)), None);
        assert_eq!(
            st.avatar_posture_badge(t0 + Duration::from_secs(6)),
            "At Ease"
        );
    }

    #[test]
    fn wave212_sim_debrief_formats_verified_receipt_and_prefills_share_on_s() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_port_trade(
            &serde_json::json!({
                "listings": [],
                "simulator": {
                    "is_ship_sim": true,
                    "rig_name": "Stickney Commercial Defense Rig",
                    "hull_name": "Phoenix",
                    "max_pods": 2,
                    "max_ai_per_side": 3,
                    "relay_delay_s": 222,
                    "match_state": "idle",
                    "slots": [],
                    "tournaments": [],
                    "last_debrief": {
                        "drill_id": "gunnery",
                        "drill_title": "Belt Gunnery Qualification",
                        "outcome": "win",
                        "score": 10900,
                        "medal": "Ace",
                        "elapsed_ms": 54000,
                        "kills": 3,
                        "hits": 11,
                        "shots": 12,
                        "integrity_pct": 94,
                        "rank": 1,
                        "is_new_pb": true,
                        "digest": "abcdef012345",
                        "relay_delay_s": 222,
                        "next_drill_id": "gauntlet"
                    }
                }
            }),
            now,
        );
        let expected = "[SIM] Belt Gunnery Qualification · 10900 pts (Ace) · 00:54 · 3K · 92% acc · 94% hull · #1 · digest:abcdef012345 (+222s lag)";
        assert_eq!(
            st.format_last_sim_debrief_receipt().as_deref(),
            Some(expected)
        );

        st.drawer = Some(PortDrawerKind::Sim);
        let out = st.handle_key(Key::Char('s'), false, false, &[], now);
        assert!(
            out.commands.is_empty(),
            "share must prefill, never auto-send"
        );
        assert_eq!(
            out.prefill_input.as_deref(),
            Some(format!("say {expected}").as_str())
        );
        assert!(!st.drawer_open());
    }

    #[test]
    fn wave213_room_npc_quick_address_resolves_short_names_swaps_prefix_and_tracks_thinking() {
        let cast = vec![
            "Rosalind Qureshi-Mbeki".to_string(),
            "Margit Søndergaard-Achebe".to_string(),
            "Yusra \"Ma\" Petrossian".to_string(),
        ];
        assert_eq!(
            resolve_unambiguous_npc_address_name("Rosalind Qureshi-Mbeki", &cast),
            "Rosalind"
        );
        assert_eq!(
            resolve_unambiguous_npc_address_name("Margit Søndergaard-Achebe", &cast),
            "Margit"
        );
        assert_eq!(
            resolve_unambiguous_npc_address_name("Yusra \"Ma\" Petrossian", &cast),
            "Ma"
        );
        let collided = vec!["Alex Smith".to_string(), "Alex Jones".to_string()];
        assert_eq!(
            resolve_unambiguous_npc_address_name("Alex Smith", &collided),
            "Alex Smith"
        );
        assert_eq!(
            apply_npc_address_prefill(
                "say Yusra \"Ma\" Petrossian, how do I sell ore?",
                "Margit Søndergaard-Achebe"
            ),
            "say Margit Søndergaard-Achebe, how do I sell ore?"
        );
        assert_eq!(
            apply_npc_address_prefill("say \"Hi\" they said, and left", "Rosalind Qureshi-Mbeki"),
            "say Rosalind Qureshi-Mbeki, \"Hi\" they said, and left"
        );
        assert_eq!(
            apply_npc_address_prefill("+market/list", "Rosalind Qureshi-Mbeki"),
            "say Rosalind Qureshi-Mbeki, "
        );
        assert_eq!(
            apply_npc_address_prefill("鉱石です", "Rosalind Qureshi-Mbeki"),
            "say Rosalind Qureshi-Mbeki, 鉱石です"
        );
        let nobody = PortWalkState::new();
        assert_eq!(
            nobody.detect_handoff_colleague("Rosalind", "鉱石です"),
            None
        );

        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.actors = vec![
            ActorEntry {
                id: "#10".into(),
                name: "Rosalind Qureshi-Mbeki".into(),
                npc: true,
                x_m: 0.0,
                y_m: 0.0,
                floor: 0,
            },
            ActorEntry {
                id: "#11".into(),
                name: "Margit Søndergaard-Achebe".into(),
                npc: true,
                x_m: 1.5,
                y_m: 0.0,
                floor: 0,
            },
            ActorEntry {
                id: "#20".into(),
                name: "Nick".into(),
                npc: false,
                x_m: 0.5,
                y_m: 1.0,
                floor: 0,
            },
        ];
        st.selected_npc_name = "Margit Søndergaard-Achebe".into();
        st.set_npc_thinking("Margit Søndergaard-Achebe", true);

        let chips = st.room_npc_address_chips();
        assert_eq!(chips.len(), 2);
        assert_eq!(chips[0].1, "Rosalind");
        assert!(!chips[0].2);
        assert_eq!(chips[1].1, "Margit");
        assert!(chips[1].2);

        st.drawer = Some(PortDrawerKind::Npc);
        let backend = ratatui::backend::TestBackend::new(120, 24);
        let mut term = ratatui::Terminal::new(backend).expect("terminal");
        term.draw(|f| st.draw_drawer_box(f, f.area(), true))
            .expect("draw");
        let buf = term.backend().buffer();
        let mut rendered = String::new();
        for y in 0..buf.area.height {
            for x in 0..buf.area.width {
                rendered.push_str(buf[(x, y)].symbol());
            }
            rendered.push('\n');
        }
        assert!(
            rendered.contains("[thinking…]"),
            "Talk drawer must show live thinking badge: {rendered}"
        );
        assert!(
            rendered.contains("[Rosalind] [Margit…]"),
            "Talk drawer must render quick-address chips with thinking pulse: {rendered}"
        );

        let out = st.handle_key(Key::Enter, false, false, &[], now);
        let question = NPC_TOPICS[0].1;
        assert_eq!(
            out.commands,
            [format!("say Margit Søndergaard-Achebe, {question}")]
        );

        let out = st.handle_key(Key::Char('t'), false, false, &[], now);
        assert!(
            out.commands.is_empty(),
            "t quick-address must prefill, never auto-send"
        );
        assert_eq!(
            out.prefill_input.as_deref(),
            Some("say Margit Søndergaard-Achebe, ")
        );
        assert!(!st.drawer_open());
    }

    #[test]
    fn wave214_rigging_pass6_thinking_awaiting_and_colleague_handoff_posture_badges() {
        let t0 = Instant::now();
        let mut st = PortWalkState::new();
        st.actors = vec![
            ActorEntry {
                id: "#10".into(),
                name: "Rosalind Qureshi-Mbeki".into(),
                npc: true,
                x_m: 0.0,
                y_m: 0.0,
                floor: 0,
            },
            ActorEntry {
                id: "#11".into(),
                name: "Margit Søndergaard-Achebe".into(),
                npc: true,
                x_m: 1.8,
                y_m: 0.0,
                floor: 0,
            },
        ];

        // 1. Active npc.thinking shows Awaiting posture badge
        st.set_npc_thinking("Rosalind Qureshi-Mbeki", true);
        assert_eq!(st.avatar_posture_badge(t0), "Awaiting: Rosalind…");

        // 2. Colleague handoff line transitions posture badge to `Listening: Rosalind -> Margit`
        st.set_npc_thinking("Rosalind Qureshi-Mbeki", false);
        st.insert_speech_bubble(
            "#10".into(),
            "Margit, Nick here wants to know about clearing.".into(),
            t0 + Duration::from_secs(5),
        );
        assert_eq!(
            st.avatar_posture_badge(t0 + Duration::from_secs(1)),
            "Listening: Rosalind -> Margit"
        );

        // 3. Normal direct answer reverts to standard Listening badge
        st.insert_speech_bubble(
            "#11".into(),
            "Nick, clearing settles at the end of the cycle.".into(),
            t0 + Duration::from_secs(10),
        );
        assert_eq!(
            st.avatar_posture_badge(t0 + Duration::from_secs(6)),
            "Listening: Margit Søndergaard-Ache…"
        );
    }

    #[test]
    fn wave216_sim_tournament_scope_filter_split_pace_delta_and_v_key() {
        assert_eq!(format_sim_split_pace_delta(167_500, 180), "-12.5s vs PAR");
        assert_eq!(format_sim_split_pace_delta(184_200, 180), "+4.2s vs PAR");
        assert_eq!(format_sim_split_pace_delta(180_010, 180), "ON PAR");
        assert_eq!(
            format_sim_leader_gap(Some(9_750), Some(10_400)),
            "-650 to #1"
        );
        assert_eq!(format_sim_leader_gap(Some(10_400), Some(10_400)), "Tied #1");
        assert_eq!(
            format_sim_leader_gap(Some(10_800), Some(10_400)),
            "Leads #1"
        );

        let now = Instant::now();
        let mut st = PortWalkState::new();
        st.observe_port_trade(
            &serde_json::json!({
                "enabled": true,
                "listings": [],
                "simulator": {
                    "is_ship_sim": true,
                    "rig_name": "Stickney Commercial Defense Rig",
                    "hull_name": "Phoenix",
                    "max_pods": 2,
                    "max_ai_per_side": 3,
                    "relay_delay_s": 222,
                    "arena": "proving_ground",
                    "match_state": "idle",
                    "slots": [],
                    "last_debrief": {
                        "match_id": 77,
                        "drill_id": "gunnery",
                        "drill_title": "Belt Gunnery Qualification",
                        "outcome": "win",
                        "score": 9750,
                        "medal": "Gold",
                        "next_medal": "Ace",
                        "next_medal_score": 10500,
                        "elapsed_ms": 82000,
                        "kills": 3,
                        "hits": 8,
                        "shots": 10,
                        "integrity_pct": 91,
                        "rank": 2,
                        "is_new_pb": true,
                        "digest": "bbb222",
                        "relay_delay_s": 222
                    },
                    "tournaments": [
                        {
                            "id": "gunnery",
                            "title": "Belt Gunnery Qualification",
                            "target_s": 100,
                            "my_best_score": 9750,
                            "my_best_rank": 2,
                            "my_best_medal": "Gold",
                            "leaderboard": [
                                {
                                    "rank": 1,
                                    "pilot_name": "Ada",
                                    "hull_name": "Vanguard",
                                    "score": 10400,
                                    "medal": "Gold",
                                    "elapsed_ms": 68000,
                                    "digest": "aaa111",
                                    "relay_delay_s": 0
                                },
                                {
                                    "rank": 2,
                                    "pilot_name": "Nick",
                                    "hull_name": "Phoenix",
                                    "score": 9750,
                                    "medal": "Gold",
                                    "elapsed_ms": 82000,
                                    "digest": "bbb222",
                                    "relay_delay_s": 222
                                },
                                {
                                    "rank": 3,
                                    "pilot_name": "Bo",
                                    "hull_name": "Phoenix",
                                    "score": 8900,
                                    "medal": "Silver",
                                    "elapsed_ms": 105500,
                                    "digest": "ccc333",
                                    "relay_delay_s": 222
                                }
                            ]
                        }
                    ]
                }
            }),
            now,
        );

        let mut queries = Vec::new();
        st.open_drawer(PortDrawerKind::Sim, &[], &mut queries);
        st.handle_key(Key::Char('l'), false, false, &[], now);
        assert_eq!(st.sim_tour_filter, 1);
        assert_eq!(st.sim_tour_scope, SimTournamentScope::All);

        let render_text = |state: &PortWalkState| {
            let backend = ratatui::backend::TestBackend::new(140, 32);
            let mut term = ratatui::Terminal::new(backend).expect("terminal");
            term.draw(|f| state.draw_modal_overlay(f, f.area(), true))
                .expect("draw");
            let buf = term.backend().buffer();
            let mut txt = String::new();
            for y in 0..buf.area.height {
                for x in 0..buf.area.width {
                    txt.push_str(buf[(x, y)].symbol());
                }
                txt.push('\n');
            }
            txt
        };

        let all_txt = render_text(&st);
        assert!(
            all_txt.contains("-18.0s vs PAR"),
            "debrief/row split pace: {all_txt}"
        );
        assert!(all_txt.contains("-650 to #1"), "leader gap: {all_txt}");
        assert!(all_txt.contains("Ada"), "ALL HULLS includes Ada: {all_txt}");

        // Press `v` -> This Hull (Phoenix only: hides Ada, keeps Nick & Bo)
        st.handle_key(Key::Char('v'), false, false, &[], now);
        assert_eq!(st.sim_tour_scope, SimTournamentScope::ThisHull);
        let hull_txt = render_text(&st);
        assert!(hull_txt.contains("This Hull"), "scope badge: {hull_txt}");
        assert!(
            !hull_txt.contains("Ada"),
            "This Hull excludes Vanguard: {hull_txt}"
        );
        assert!(
            hull_txt.contains("Nick"),
            "This Hull keeps Phoenix Nick: {hull_txt}"
        );
        assert!(
            hull_txt.contains("Bo"),
            "This Hull keeps Phoenix Bo: {hull_txt}"
        );

        // Press `v` -> My Best (keeps Nick only)
        st.handle_key(Key::Char('v'), false, false, &[], now);
        assert_eq!(st.sim_tour_scope, SimTournamentScope::MyBest);
        let pb_txt = render_text(&st);
        assert!(pb_txt.contains("My Best"), "scope badge: {pb_txt}");
        assert!(pb_txt.contains("#2 Nick"), "My Best keeps Nick: {pb_txt}");
        assert!(
            !pb_txt.contains("#3 Bo"),
            "My Best filters out Bo: {pb_txt}"
        );
    }

    #[test]
    fn b64_b85_b108_b145_sailing_confirm_arbitrage_ship_sim_and_hull_swap() {
        let now = Instant::now();
        let mut st = PortWalkState::new();
        // Hydrate with ship #9 at ceres + market bulletins + onboard ship simulator
        let _ = st.observe_port_trade(
            &serde_json::json!({
                "venue": "ceres",
                "balance_minor": 500_000,
                "ship": {
                    "hull_id": "#9",
                    "hull_name": "Copperfinch",
                    "docked": true,
                    "stowage": {
                        "cargo_kg": 10000,
                        "cargo_limit_kg": 40000,
                        "reaction_kg": 5000,
                        "reaction_limit_kg": 10000,
                        "stores_days": 20,
                        "stores_limit_days": 40
                    }
                },
                "market_bulletins": {
                    "by_good": {
                        "metals": [
                            { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport", "best_ask_minor": 18000, "best_ask_qty": 25, "is_current_port": true },
                            { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney Yards", "best_bid_minor": 26000, "best_bid_qty": 20, "is_current_port": false }
                        ]
                    }
                },
                "simulator": {
                    "is_ship_sim": true,
                    "my_unit": "striker",
                    "max_ai_per_side": 2,
                    "match_state": "lobby",
                    "slots": []
                }
            }),
            now,
        );
        let _ = st.drain_trade_deltas();

        // B-145: switching ship hull_id resets snapshot and emits ZERO bogus deltas
        let _ = st.observe_port_trade(
            &serde_json::json!({
                "venue": "ceres",
                "balance_minor": 500_000,
                "ship": {
                    "hull_id": "#12",
                    "hull_name": "Ironlark",
                    "docked": true,
                    "stowage": {
                        "cargo_kg": 25000,
                        "cargo_limit_kg": 60000,
                        "reaction_kg": 9000,
                        "reaction_limit_kg": 20000,
                        "stores_days": 50,
                        "stores_limit_days": 80
                    }
                }
            }),
            now,
        );
        assert!(
            st.drain_trade_deltas().is_empty(),
            "hull swap must not emit bogus cargo/fuel/stores delta toasts"
        );

        // B-85: Sailing `x` and `u` require 2-step confirmation
        st.read_a_plan();
        let mut q = Vec::new();
        st.open_drawer(PortDrawerKind::Sailing, &[], &mut q);
        let x1 = st.handle_key(Key::Char('x'), false, false, &[], now);
        assert!(x1.commands.is_empty(), "1st `x` must only arm");
        let _ = st.handle_key(Key::Down, false, false, &[], now); // cancels arm
        let x2 = st.handle_key(Key::Char('x'), false, false, &[], now);
        assert!(x2.commands.is_empty(), "re-arms after cancel");
        let x3 = st.handle_key(Key::Char('x'), false, false, &[], now);
        assert_eq!(x3.commands, vec!["+ship/order clear"]);

        let u1 = st.handle_key(Key::Char('u'), false, false, &[], now);
        assert!(u1.commands.is_empty(), "1st `u` must only arm");
        let held = st.handle_key(Key::Char('u'), false, false, &[], now);
        assert!(held.commands.is_empty(), "a held key is no second press");
        let later = now + Duration::from_secs(2);
        let u2 = st.handle_key(Key::Char('u'), false, false, &[], later);
        assert_eq!(u2.commands.len(), 1);
        assert!(u2.commands[0].starts_with("+ship/undock "));

        // B-64: Arbitrage Enter requires 2-step confirm and files ONLY buy leg (short=hold)
        st.open_trade_subtab(3, &[], &mut q);
        let a1 = st.handle_key(Key::Enter, false, false, &[], now);
        assert!(a1.commands.is_empty(), "1st Enter on arbitrage must arm");
        let a2 = st.handle_key(Key::Enter, false, false, &[], now);
        assert_eq!(
            a2.commands,
            vec!["+ship/order buy metals 5 max=180 short=hold"]
        );

        // B-108: Onboard ship simulator blocks d/p/e
        st.open_drawer(PortDrawerKind::Sim, &[], &mut q);
        assert!(
            st.handle_key(Key::Char('d'), false, false, &[], now)
                .commands
                .is_empty()
        );
        assert!(
            st.handle_key(Key::Char('p'), false, false, &[], now)
                .commands
                .is_empty()
        );
        assert!(
            st.handle_key(Key::Char('e'), false, false, &[], now)
                .commands
                .is_empty()
        );
    }

    fn press(st: &mut PortWalkState, key: Key) -> WalkKeyOutcome {
        st.handle_key(key, false, false, &[], Instant::now())
    }

    fn drawn_drawer(st: &PortWalkState) -> String {
        let backend = ratatui::backend::TestBackend::new(120, 34);
        let mut term = ratatui::Terminal::new(backend).expect("terminal");
        term.draw(|f| st.draw_modal_overlay(f, f.area(), true))
            .expect("draw");
        let buf = term.backend().buffer();
        (0..buf.area.height)
            .map(|y| {
                let row = (0..buf.area.width).map(|x| buf[(x, y)].symbol());
                row.collect::<String>() + "\n"
            })
            .collect()
    }

    /// The real frame with only its 7.62 mm listing, sold whole at 40 units for 25.00 cr each.
    fn whole_lot_frame() -> Value {
        let mut frame = trade_fixture();
        let rows = frame["listings"].as_array().expect("listings");
        let mut lot = rows
            .iter()
            .find(|r| r["good"] == "ammo_ball_762")
            .expect("the lot")
            .clone();
        lot["is_exact_lot"] = true.into();
        lot["available_qty"] = 40.into();
        frame["listings"] = json!([lot]);
        frame
    }

    /// B-473: a lot that the server sells only whole is quoted whole, and the first press says so.
    /// Letting go of its key does not cancel.
    #[test]
    fn a_lot_sold_whole_is_quoted_whole_and_asks_first() {
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let _ = st.observe_port_trade(&whole_lot_frame(), now);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        assert!(drawn_drawer(&st).contains("sold whole"));

        for key in [Key::Enter, Key::Char('b')] {
            assert!(press(&mut st, key).commands.is_empty(), "{key:?} asks");
            let asked = st.drawer_log.back().expect("the question");
            assert!(asked.contains("Sold whole: 40 x"), "{asked}");
            assert!(asked.contains("1000.00 cr"), "{asked}");
            let _ = press(&mut st, Key::Char('v'));
            assert!(
                press(&mut st, key).commands.is_empty(),
                "another key cancels"
            );
            let _ = press(&mut st, Key::CharRelease('b'));
            assert_eq!(press(&mut st, key).commands, ["+market/quote 68=40"]);
            // The server refused, and the key was let go.
            st.pending_quote = None;
            st.spending = spending::Spending::default();
        }

        // Max Fit takes all of it or nothing.
        let _ = press(&mut st, Key::Char('m'));
        let _ = press(&mut st, Key::Enter);
        let bought = press(&mut st, Key::Enter);
        assert_eq!(bought.commands, ["+market/quote 68=40"]);
        let mut poor = whole_lot_frame();
        poor["balance_minor"] = 25_000.into();
        let _ = st.observe_port_trade(&poor, now);
        assert!(press(&mut st, Key::Enter).commands.is_empty());
        let said = st.drawer_log.back().expect("the reason");
        assert_eq!(said, "[BUY] Short 750 cr.");
    }

    /// B-475: a refresh that lands between the ask for the next page and that page replaces the
    /// list, and the page still goes under it. The server pages from the newest id down. A page that
    /// does not go on where the list ends is not in it, or rows in between would be missing.
    #[test]
    fn a_refresh_in_flight_does_not_lose_the_first_page() {
        let page = |after: Option<i64>, ids: &[i64], next: Option<i64>| {
            let mut frame = trade_fixture();
            if let Some(after) = after {
                frame["params"] = json!({ "sections": ["listings"], "after": after });
            }
            let row = first_listing(&frame, "ask").clone();
            frame["listings"] = ids
                .iter()
                .map(|id| {
                    let mut row = row.clone();
                    row["id"] = (*id).into();
                    row
                })
                .collect();
            frame["next_after"] = next.into();
            frame
        };
        let ids =
            |st: &PortWalkState| -> Vec<i64> { st.asks.iter().map(|a| a.listing_id).collect() };
        let mut st = PortWalkState::new();
        let now = Instant::now();
        let _ = st.observe_port_trade(&page(None, &[73, 71], Some(71)), now);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        assert!(press(&mut st, Key::Char('>')).queries.is_empty());
        assert_eq!(st.trade_page, Some(71));
        let _ = st.observe_port_trade(&page(None, &[74, 73, 71], Some(71)), now);
        assert_eq!(ids(&st), [74, 73, 71], "the refresh");
        let second = page(Some(71), &[66, 64], Some(64));
        for _ in 0..2 {
            let _ = st.observe_port_trade(&second, now);
            assert_eq!(ids(&st), [74, 73, 71, 66, 64]);
            assert_eq!(st.trade_next_after, Some(64), "the same page again");
        }
        let _ = st.observe_port_trade(&page(None, &[75, 74, 73], Some(73)), now);
        let _ = st.observe_port_trade(&second, now);
        assert_eq!(
            ids(&st),
            [75, 74, 73, 71, 66, 64],
            "old until they are read again"
        );
        assert_eq!(st.trade_next_after, Some(73));

        let mut elsewhere = json!({ "venue": "stickney", "balance_minor": 5 });
        let _ = st.observe_port_trade(&elsewhere, now);
        assert_eq!(ids(&st), [0; 0], "the board of the last port");
        elsewhere["listings"] = page(None, &[12, 11], None)["listings"].clone();
        let _ = st.observe_port_trade(&elsewhere, now);
        assert_eq!((ids(&st), st.trade_next_after), (vec![12, 11], None));
    }

    /// B-373 and B-371: a frame with a shorter list leaves the cursor on the row that is drawn as
    /// picked, so Enter acts on it; and the arbitrage pane promises only what Enter does.
    #[test]
    fn a_shorter_list_keeps_the_picked_row() {
        let frame = |goods: &[&str]| {
            let mut frame = trade_fixture();
            let hold = &mut frame["ship"]["stowage"];
            hold["charter_locked"] = false.into();
            hold["stays_aboard"] = Value::Null;
            let item = hold["items"][0].clone();
            let rows = goods.iter().map(|good| {
                let mut item = item.clone();
                item["good"] = (*good).into();
                item
            });
            hold["items"] = rows.collect();
            frame["locker"]["open"] = true.into();
            frame["locker"]["vault_id"] = 77.into();
            let quotes = json!([
                { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport",
                  "best_ask_minor": 18_000, "best_ask_qty": 25, "is_current_port": true },
                { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney Yards",
                  "best_bid_minor": 26_000, "best_bid_qty": 20, "is_current_port": false }
            ]);
            let by_good: serde_json::Map<String, Value> = goods
                .iter()
                .map(|good| ((*good).to_string(), quotes.clone()))
                .collect();
            frame["market_bulletins"]["by_good"] = by_good.into();
            frame
        };
        let now = Instant::now();
        let shorten = |tab: usize| {
            let mut st = PortWalkState::new();
            let _ = st.observe_port_trade(&frame(&["metals", "volatiles"]), now);
            st.open_trade_subtab(tab, &[], &mut Vec::new());
            let _ = press(&mut st, Key::Down);
            assert_eq!(st.cursor_row, 1);
            let _ = st.observe_port_trade(&frame(&["metals"]), now);
            st
        };
        let mut hold = shorten(2);
        assert_eq!(
            press(&mut hold, Key::Enter).commands,
            ["@inv/move 167/metals:3=77"]
        );

        let mut arbitrage = shorten(3);
        let text = drawn_drawer(&arbitrage);
        assert!(text.contains("Enter: queue the buy order"), "{text}");
        assert!(!text.contains("loop"), "{text}");
        let _ = press(&mut arbitrage, Key::Enter);
        assert_eq!(
            press(&mut arbitrage, Key::Enter).commands,
            ["+ship/order buy metals 5 max=180 short=hold"]
        );
    }
}
