//! WoW-style Quest Markers, Tracker, Quest Dialog & Completion Log for the SSH TUI.
//!
//! Consumes the `"tacsim.quests"` and `"tacsim.marks"` panel feeds.
//! Every mutation submits a server-signed `+quest/...` command after an explicit key
//! inside the modal overlay (never from a bare nav key on the main screen).

use std::collections::{BTreeMap, HashSet};
use std::sync::Arc;
use std::time::Instant;

use ratatui::Frame;
use ratatui::layout::{Constraint, Direction, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Clear, Paragraph, Wrap};
use serde_json::Value;

use super::desk::HeldKey;
use super::fit;
use super::keys::Key;
use super::pad::{PadStep, QuestShip, ShipAt};
use super::passage::{Passage, Passages, departure_line, departure_style};
use super::port_walk::QuestExitBreadcrumb;
use super::render::clean;
use super::second_press::SecondPress;

/// Panel feed id carrying structured quest state.
pub const QUESTS_FEED: &str = "tacsim.quests";

/// Panel feed id carrying who has something for the player where they stand. The server pushes it.
pub const MARKS_FEED: &str = "tacsim.marks";

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestMarker {
    pub npc_id: String,
    pub npc_name: String,
    pub marker: String, // "turn_in" | "available" | "in_progress" | "passenger" | "crew_hire"
    pub symbol: String, // "!" | "?" | "$" | "#"
    pub quest_key: String,
    pub quest_title: String,
    pub category: String,
    /// What the mark leads to. The server made the mark from this command's own check.
    pub command: String,
}

/// What the server says that a step proves. The kinds are those of the quest packs.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestObjective {
    pub kind: String,
    pub mode: String,
    pub commodity: String,
    pub quantity: i64,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestCheckpoint {
    pub id: String,
    pub title: String,
    pub instructions: String,
    pub room_entry: String,
    pub room_name: String,
    pub checked: bool,
    pub live_ready: bool,
    pub detail_text: Option<String>,
    /// `None` from a server that does not send it: then the words of the step decide.
    pub objective: Option<QuestObjective>,
}

/// What a step asks for.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum StepKind {
    Enroll,
    Refit,
    License,
    Rig,
    Scan,
    Sound,
    Mine,
    Trade,
    Other,
}

impl StepKind {
    /// The server's objective says it. Without one, the words of the step do.
    fn of(cp: Option<&QuestCheckpoint>, next_step: &str) -> Self {
        if let Some(objective) = cp.and_then(|cp| cp.objective.as_ref()) {
            return match objective.kind.as_str() {
                "coop_enrolment" => Self::Enroll,
                "ship_refit" => Self::Refit,
                "prospecting_license" => Self::License,
                "rig_aboard" => Self::Rig,
                "survey" if objective.mode == "sound" => Self::Sound,
                "survey" => Self::Scan,
                "surface_mine" => Self::Mine,
                "market_purchase" | "market_sale" | "trade" => Self::Trade,
                _ => Self::Other,
            };
        }
        let id = cp.map(|cp| cp.id.to_ascii_lowercase()).unwrap_or_default();
        let title = cp.map(|cp| cp.title.to_ascii_lowercase());
        let title = title.unwrap_or_default();
        let instructions = cp.map_or("", |cp| cp.instructions.as_str());
        let text = format!("{id} {title} {instructions} {next_step}").to_ascii_lowercase();
        let says = |words: &[&str]| words.iter().any(|word| text.contains(word));
        if says(&["+coop/refit", "refit_dray"]) {
            Self::Refit
        } else if says(&["+coop/enroll", "enroll_coop"]) {
            Self::Enroll
        } else if id.contains("scan") || says(&["surface scan", "scan go"]) {
            Self::Scan
        } else if id.contains("sound") || says(&["sound a detected", "sound go"]) {
            Self::Sound
        } else if id.starts_with("mine_")
            || title.starts_with("mine ")
            || says(&["mine at least", "mine go"])
        {
            Self::Mine
        } else {
            Self::Other
        }
    }
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct ActiveQuest {
    pub key: String,
    pub title: String,
    pub category: String,
    pub introduction: String,
    pub reward_summary: String,
    pub giver_name: String,
    pub turn_in_name: String,
    pub turn_in_here: bool,
    pub allow_restart: bool,
    pub ready_to_finish: bool,
    pub next_step: String,
    pub next_room_entry: String,
    pub next_room_name: String,
    pub can_check_now: bool,
    pub can_finish_now: bool,
    /// The rig that the last `tv.status` of each puts outside the bay, the lowest number of several.
    /// Not in the quest frame: [`QuestsSnapshot::set_ship`] fills it.
    pub rig_out: Option<u8>,
    /// What is known of the player's ship. Not in the quest frame: [`QuestsSnapshot::set_ship`] fills it.
    pub ship: Arc<QuestShip>,
    pub check_cmd: String,
    pub finish_cmd: String,
    pub abandon_cmd: String,
    pub checkpoints: Vec<QuestCheckpoint>,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct AvailableQuest {
    pub key: String,
    pub title: String,
    pub category: String,
    pub introduction: String,
    pub reward_summary: String,
    pub giver_name: String,
    pub turn_in_name: String,
    pub allow_restart: bool,
    pub accept_cmd: String,
    pub decline_cmd: String,
    pub checkpoints: Vec<QuestCheckpoint>,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct CompletedQuest {
    pub key: String,
    pub title: String,
    pub category: String,
    pub giver_name: String,
    pub turn_in_name: String,
    pub completion: String,
    pub reward_summary: String,
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct QuestsSnapshot {
    pub room_name: String,
    /// From [`MARKS_FEED`], and never from the quest frame.
    pub room_markers: Vec<QuestMarker>,
    pub active: Vec<ActiveQuest>,
    /// What the server has said of the player's ship.
    pub ship: Arc<QuestShip>,
    pub available: Vec<AvailableQuest>,
    pub completed: Vec<CompletedQuest>,
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct QuestTradeNeed {
    pub quest_title: String,
    pub checkpoint_title: String,
    pub commodity_slug: String,
    pub target_quantity: i64,
    pub wants_buy: bool,
    pub wants_sell: bool,
    pub room_entry: String,
    pub room_name: String,
}

/// Snapshot of live ship stowage passed into the F11 Quest Overlay so Steps 2, 4, 5, 6, and 7
/// display live hold quantity and Step 2 empty-hold refit readiness beside the quest objectives.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct QuestStowageTelemetry {
    pub cargo_kg: i64,
    pub propellant_kg: i64,
    pub provisions_days: i64,
    pub cargo_lots: Vec<(String, String, i64)>,
    /// What the server says of the voyages that the quests ask for.
    pub passages: Passages,
}

impl QuestStowageTelemetry {
    fn aboard(&self) -> (i64, i64) {
        (
            self.propellant_kg.max(0) / 1000,
            self.provisions_days.max(0),
        )
    }

    /// Whether there is enough fuel, and enough provisions, for the voyage to this port.
    pub(super) fn has_for(&self, passage: &Passage) -> (bool, bool) {
        let (tank, stores) = self.aboard();
        passage.has(tank, stores)
    }

    #[must_use]
    pub fn commodity_qty(&self, slug: &str) -> i64 {
        let needle = slug.trim().to_ascii_lowercase();
        if needle.is_empty() {
            return 0;
        }
        let norm = needle.replace('_', " ");
        let suffix = format!(":{needle}");
        self.cargo_lots
            .iter()
            .filter(|(g, l, _)| {
                let gl = g.to_ascii_lowercase();
                let ll = l.to_ascii_lowercase();
                gl == needle || gl.ends_with(&suffix) || gl.contains(&needle) || ll.contains(&norm)
            })
            .map(|(_, _, qty)| (*qty).max(0))
            .sum()
    }
}

impl QuestTradeNeed {
    #[must_use]
    pub fn matches_listing(&self, good_id: &str, good_name: &str, is_bid: bool) -> bool {
        if is_bid {
            if !self.wants_sell {
                return false;
            }
        } else if !self.wants_buy {
            return false;
        }
        let code = normalize_good_slug(good_id);
        if !code.is_empty() && code == self.commodity_slug {
            return true;
        }
        let name = normalize_good_slug(good_name);
        !name.is_empty() && name == self.commodity_slug
    }

    /// Human-readable station desk label when no matching listing appears on the current board.
    #[must_use]
    pub fn venue_hint_label(&self) -> Option<&str> {
        let trimmed = self.room_name.trim();
        if !trimmed.is_empty() {
            return Some(trimmed);
        }
        match self.room_entry.trim() {
            "room.c08_chandlery" | "room.c06_chandlery" => Some("Co-op Chandlery"),
            "room.c07_exchange" => Some("Exchange Hall"),
            "room.c05_registry" => Some("Registry & Co-op Desk"),
            "room.p07_receiving" => Some("Receiving Counter"),
            "room.p11_service" => Some("Service Counter"),
            _ => match self.commodity_slug.as_str() {
                "provisions" => Some("Co-op Chandlery"),
                "propellant" => Some("Exchange Hall"),
                _ => None,
            },
        }
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestDestinationHint {
    pub quest_title: String,
    pub port_id: String,
    pub port_label: String,
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct QuestSurfaceMiningStatus {
    pub quest_title: String,
    pub target_ore_slug: String,
    pub recommended_family: String,
    pub scan_done: bool,
    pub sound_done: bool,
    pub mine_done: bool,
    /// The ore is mined and a rig is known to be out. Not where the quest can be finished, or its last
    /// steps verified beside the person who takes it in. A step verified elsewhere does not lift this.
    pub recover_rig: bool,
    /// The quest asks for ore, and not only for a survey.
    pub has_mine_step: bool,
    /// The scans and the soundings that it asks for are done.
    pub survey_done: bool,
    /// The landing site that it sends the ship to.
    pub site: &'static str,
    /// The next act on the pad where the ship stands.
    pub pad: Option<PadStep>,
    /// See [`ActiveQuest::rig_out`].
    pub rig_out: Option<u8>,
}

/// **The command that brings a rig home** (53a B-469): the one that is out, and rig 1 while none is
/// known to be, as the quest itself speaks of that one. A bay has four slots at most.
#[must_use]
pub const fn recover_rig_command(rig_out: Option<u8>) -> &'static str {
    match rig_out {
        Some(2) => "+tv/2 recover go",
        Some(3) => "+tv/3 recover go",
        Some(4) => "+tv/4 recover go",
        _ => "+tv/1 recover go",
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestGroundSiteRecommendation {
    pub venue: String,
    pub site_name: String,
    pub here: bool,
}

impl QuestSurfaceMiningStatus {
    /// Whether nothing is left to do on the ground.
    #[must_use]
    pub const fn ground_work_done(&self) -> bool {
        if self.has_mine_step {
            self.mine_done
        } else {
            self.survey_done
        }
    }

    /// Where the mined ore is, with `held` tonnes of it in the hold: `Some(true)` in the hold,
    /// `Some(false)` in a rig to recover first, `None` before the mining and once the ore is gone.
    #[must_use]
    pub fn ore_stowed(&self, held: i64) -> Option<bool> {
        if !self.mine_done {
            None
        } else if held >= 1 && !(self.pad.is_some() && self.recover_rig) {
            Some(true)
        } else {
            // From a pad she does not lift with a rig out, whatever lies in the hold.
            self.recover_rig.then_some(false)
        }
    }

    /// True for the ore that this quest wants: the `family` of a reading, the `best_family` of a site.
    #[must_use]
    pub fn wants(&self, family: &Value) -> bool {
        family.as_str() == Some(self.recommended_family.as_str())
    }

    /// Pick the best non-`here` landing site from a live `body.ground` frame:
    /// prefers a site with matching ore readings, falling back to the site that the quest names
    /// or the first open site before the pilot has scanned any ground.
    #[must_use]
    pub fn recommended_ground_site(
        &self,
        ground_frame: &Value,
    ) -> Option<QuestGroundSiteRecommendation> {
        let sites = ground_frame.pointer("/ground/sites")?.as_array()?;
        let parse_site = |item: &Value| -> Option<(String, String, bool, bool, bool)> {
            let venue = str_field(item, "venue");
            if venue.is_empty() {
                return None;
            }
            let site_name = str_field(item, "site");
            let here = bool_field(item, "here");
            let wanted = self.wants(&item["best_family"]);
            Some((venue, site_name, here, wanted, has_free_block(item)))
        };
        let parsed: Vec<_> = sites.iter().filter_map(parse_site).collect();

        if let Some((venue, site_name, here, _, _)) = parsed
            .iter()
            .find(|(_, _, here, wanted, _)| !*here && *wanted)
        {
            return Some(QuestGroundSiteRecommendation {
                venue: venue.clone(),
                site_name: if site_name.is_empty() {
                    venue.clone()
                } else {
                    site_name.clone()
                },
                here: *here,
            });
        }

        if let Some((venue, site_name, here, _, _)) = parsed
            .iter()
            .find(|(v, _, here, _, _)| !*here && v.eq_ignore_ascii_case(self.site))
        {
            return Some(QuestGroundSiteRecommendation {
                venue: venue.clone(),
                site_name: if site_name.is_empty() {
                    venue.clone()
                } else {
                    site_name.clone()
                },
                here: *here,
            });
        }

        parsed
            .into_iter()
            .find(|(_, _, here, _, free)| !*here && *free)
            .map(
                |(venue, site_name, here, _, _)| QuestGroundSiteRecommendation {
                    site_name: if site_name.is_empty() {
                        venue.clone()
                    } else {
                        site_name
                    },
                    venue,
                    here,
                },
            )
    }

    /// Compact verified prospecting prep & rig recovery hint for Quarry HUD and Quest Overlay.
    #[must_use]
    pub fn prep_hint_line(&self) -> String {
        if let Some(pad) = &self.pad {
            format!("Pad: {}", pad.words())
        } else if !self.scan_done {
            "Prep: +license | +tv/lease | +chart/ground".to_string()
        } else if !self.mine_done {
            format!(
                "Prep: +chart/ground | Recover: {}",
                recover_rig_command(self.rig_out)
            )
        } else {
            format!(
                "Recover: {} (unload {} into hold)",
                recover_rig_command(self.rig_out),
                self.target_ore_slug
            )
        }
    }

    /// Return the first matching reading target (`"A"`, `"B"`, etc.) from a live `site.map`
    /// frame of the ore that this quest wants.
    #[must_use]
    pub fn first_matching_site_reading(&self, site_frame: &Value) -> Option<String> {
        let family_matches = self.wants(&site_frame["site"]["family_word"]);
        let readings = site_frame.pointer("/site/readings")?.as_array()?;
        for item in readings {
            let target = str_field(item, "target");
            if target.is_empty() {
                continue;
            }
            if family_matches || self.wants(&item["family"]) {
                return Some(target);
            }
        }
        None
    }
}

/// Whether a site of the ground chart has a block that nobody claims.
#[must_use]
pub fn has_free_block(site: &Value) -> bool {
    let count = |key: &str| site[key].as_u64().unwrap_or(0);
    count("open_block_count") > 0 || count("commons_block_count") > 0
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct GuidedTourProgress {
    pub completed: usize,
    pub total: usize,
    pub current_step: Option<usize>,
    pub all_done: bool,
}

impl GuidedTourProgress {
    #[must_use]
    pub fn progress_bar(&self) -> String {
        let mut bar = String::with_capacity(self.total + 2);
        bar.push('[');
        for step in 1..=self.total {
            if step <= self.completed {
                bar.push('#');
            } else if !self.all_done && self.current_step == Some(step) {
                bar.push('>');
            } else {
                bar.push('-');
            }
        }
        bar.push(']');
        bar
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum GuidedTourStepStatus {
    Completed,
    Active,
    Available,
    Upcoming,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct GuidedTourRoadmapStep {
    pub step: usize,
    pub key: &'static str,
    pub short_label: &'static str,
    pub giver_label: &'static str,
    pub giver_room_entry: &'static str,
    pub giver_room_name: &'static str,
    pub location_label: &'static str,
    pub status: GuidedTourStepStatus,
    pub ready_to_turn_in: bool,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestSuggestedAction {
    pub label: String,
    pub command: String,
}

pub const GUIDED_TOUR_ROADMAP_META: [(&str, &str, &str, &str, &str, &str); 8] = [
    (
        "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
        "Co-op Charter",
        "Maren Halvorsen",
        "room.c03_arrivals",
        "Port Watch Arrivals",
        "Ceres Arrivals -> Registry",
    ),
    (
        "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
        "Dray-P Refit",
        "Ilse Oduya-Brandt",
        "room.c05_registry",
        "Registry & Co-op Desk",
        "Ceres Registry -> Exchange",
    ),
    (
        FIT_OUT_STEP,
        "Pre-flight",
        "Rosalind Qureshi-Mbeki",
        "room.c07_exchange",
        "Exchange Hall",
        "Ceres Exchange & Chandlery",
    ),
    (
        "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
        "Surface Mining",
        "Rosalind Qureshi-Mbeki",
        "room.c07_exchange",
        "Exchange Hall",
        "Ceres Surface Landing Site",
    ),
    (
        "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
        "Sell Mined Ore",
        "Rosalind Qureshi-Mbeki",
        "room.c07_exchange",
        "Exchange Hall",
        "Ceres Exchange -> Registry",
    ),
    (
        "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
        "Locker & Tanks",
        "Ilse Oduya-Brandt",
        "room.c05_registry",
        "Registry & Co-op Desk",
        "Ceres Chandlery & Exchange",
    ),
    (
        "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
        "Metals Haul",
        "Ilse Oduya-Brandt",
        "room.c05_registry",
        "Registry & Co-op Desk",
        "Ceres -> Stickney Receiving",
    ),
    (
        "tacsim.quests.guided_onboarding/quest.guide_04_return_haul",
        "Return Load",
        "Jonas Achterberg-Nkemelu",
        "room.p07_receiving",
        "Receiving Counter",
        "Stickney -> Ceres Chandlery",
    ),
];

/// The step that came into the tour after others had passed its place. The server does not offer it to them.
const FIT_OUT_STEP: &str = "tacsim.quests.guided_onboarding/quest.guide_08_preflight";

/// The step that stocks the locker and the tank. Ilse hears of it at the Registry.
const STORES_STEP: &str = "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel";

pub const GUIDED_TOUR_KEYS: [&str; GUIDED_TOUR_ROADMAP_META.len()] = [
    GUIDED_TOUR_ROADMAP_META[0].0,
    GUIDED_TOUR_ROADMAP_META[1].0,
    GUIDED_TOUR_ROADMAP_META[2].0,
    GUIDED_TOUR_ROADMAP_META[3].0,
    GUIDED_TOUR_ROADMAP_META[4].0,
    GUIDED_TOUR_ROADMAP_META[5].0,
    GUIDED_TOUR_ROADMAP_META[6].0,
    GUIDED_TOUR_ROADMAP_META[7].0,
];

/// How the tour names a step: `3/8`.
#[must_use]
pub fn tour_step(step: usize) -> String {
    format!("{step}/{}", GUIDED_TOUR_KEYS.len())
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum QuestMilestoneKind {
    Accepted,
    Checkpoint,
    RecoverRig,
    Ready,
    Completed,
    Abandoned,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestMilestone {
    pub kind: QuestMilestoneKind,
    pub title: String,
    pub detail: Option<String>,
    pub step: Option<usize>,
    pub tour_all_done: bool,
    pub restartable: bool,
}

impl QuestMilestone {
    #[must_use]
    pub fn notice_text(&self) -> String {
        let step_tag = self
            .step
            .map(|n| format!(" [Step {n}/{}]", GUIDED_TOUR_KEYS.len()))
            .unwrap_or_default();
        match self.kind {
            QuestMilestoneKind::Accepted => format!("[QUEST]{step_tag} Accepted: {}", self.title),
            QuestMilestoneKind::Checkpoint => {
                let step = self.detail.as_deref().unwrap_or(&self.title);
                format!("[QUEST]{step_tag} Objective Complete: {step}")
            }
            QuestMilestoneKind::RecoverRig => {
                let cmd = self.detail.as_deref().unwrap_or(recover_rig_command(None));
                format!(
                    "[QUEST]{step_tag} Recover Rig First [!]: {} ({cmd})",
                    self.title
                )
            }
            QuestMilestoneKind::Ready => match self.detail.as_deref() {
                Some(who) if !who.is_empty() => {
                    format!(
                        "[QUEST]{step_tag} Ready to turn in: {} -> {who}",
                        self.title
                    )
                }
                _ => format!("[QUEST]{step_tag} Ready to turn in: {}", self.title),
            },
            QuestMilestoneKind::Completed => {
                if self.tour_all_done {
                    format!(
                        "[QUEST] ★ Corridor Captain ({}) — Guided Tour Complete: {} · Try +market/jobs",
                        tour_step(GUIDED_TOUR_KEYS.len()),
                        self.title
                    )
                } else if let Some(next_hint) = self.detail.as_deref().filter(|s| !s.is_empty()) {
                    format!("[QUEST]{step_tag} Completed: {} · {next_hint}", self.title)
                } else {
                    format!("[QUEST]{step_tag} Completed: {}", self.title)
                }
            }
            QuestMilestoneKind::Abandoned => {
                if let Some(where_hint) = self.detail.as_deref().filter(|s| !s.is_empty()) {
                    format!(
                        "[QUEST]{step_tag} Abandoned (restart with {where_hint}): {}",
                        self.title
                    )
                } else if self.restartable {
                    format!(
                        "[QUEST]{step_tag} Abandoned (restartable anytime): {}",
                        self.title
                    )
                } else {
                    format!("[QUEST]{step_tag} Abandoned: {}", self.title)
                }
            }
        }
    }
}

/// Tracks genuine post-hydration quest state transitions (accepted, checkpoint complete,
/// ready to turn in, completed + mastery, abandoned) so initial login/reconnect
/// keyframes never spam duplicate notices.
#[derive(Clone, Debug, Default)]
pub struct QuestMilestoneTracker {
    hydrated: bool,
    seen_active: HashSet<String>,
    seen_active_meta: BTreeMap<String, (String, bool, String)>,
    seen_recover_rig: HashSet<String>,
    seen_ready: HashSet<String>,
    seen_checkpoints: HashSet<String>,
    seen_completed: HashSet<String>,
    seen_tour_all_done: bool,
}

impl QuestMilestoneTracker {
    pub fn reset(&mut self) {
        self.hydrated = false;
        self.seen_active.clear();
        self.seen_active_meta.clear();
        self.seen_recover_rig.clear();
        self.seen_ready.clear();
        self.seen_checkpoints.clear();
        self.seen_completed.clear();
        self.seen_tour_all_done = false;
    }

    pub fn observe(&mut self, snap: &QuestsSnapshot) -> Vec<QuestMilestone> {
        self.observe_with_stowage(snap, None)
    }

    pub fn observe_with_stowage(
        &mut self,
        snap: &QuestsSnapshot,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Vec<QuestMilestone> {
        let mut out = Vec::new();
        let current_active_keys: HashSet<&str> =
            snap.active.iter().map(|q| q.key.as_str()).collect();
        let current_completed_keys: HashSet<&str> =
            snap.completed.iter().map(|c| c.key.as_str()).collect();
        let tour_all_done = snap.guided_tour_progress().is_some_and(|p| p.all_done);
        let newly_mastered = tour_all_done && !self.seen_tour_all_done;
        let step_of = |key: &str| {
            GUIDED_TOUR_KEYS
                .iter()
                .position(|&k| k == key)
                .map(|idx| idx + 1)
        };
        let needs_recovery = |q: &ActiveQuest| -> bool {
            stowage
                .and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st))
                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
        };

        if self.hydrated {
            for q in &snap.active {
                let was_active = self.seen_active.contains(&q.key);
                let needs_rec = needs_recovery(q);
                let is_ready = (q.ready_to_finish || q.can_finish_now) && !needs_rec;
                let became_ready = is_ready && !self.seen_ready.contains(&q.key);
                let became_recover = needs_rec && !self.seen_recover_rig.contains(&q.key);
                let step = step_of(&q.key);
                if !was_active {
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Accepted,
                        title: q.title.clone(),
                        detail: None,
                        step,
                        tour_all_done: false,
                        restartable: false,
                    });
                } else if became_recover {
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::RecoverRig,
                        title: q.title.clone(),
                        detail: Some(recover_rig_command(q.rig_out).to_string()),
                        step,
                        tour_all_done: false,
                        restartable: false,
                    });
                } else if !became_ready {
                    for cp in &q.checkpoints {
                        if !(cp.checked || cp.live_ready) {
                            continue;
                        }
                        let cp_id = if cp.id.is_empty() { &cp.title } else { &cp.id };
                        let cp_key = format!("{}:{cp_id}", q.key);
                        if !self.seen_checkpoints.contains(&cp_key) {
                            out.push(QuestMilestone {
                                kind: QuestMilestoneKind::Checkpoint,
                                title: q.title.clone(),
                                detail: Some(cp.title.clone()),
                                step,
                                tour_all_done: false,
                                restartable: false,
                            });
                        }
                    }
                }
                if became_ready {
                    let turn_in_detail = if q.turn_in_name.is_empty() {
                        None
                    } else if q.next_room_name.is_empty() {
                        Some(q.turn_in_name.clone())
                    } else {
                        Some(format!("{} ({})", q.turn_in_name, q.next_room_name))
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Ready,
                        title: q.title.clone(),
                        detail: turn_in_detail,
                        step,
                        tour_all_done: false,
                        restartable: false,
                    });
                }
            }
            for (prev_key, (prev_title, prev_restartable, prev_giver)) in &self.seen_active_meta {
                if !current_active_keys.contains(prev_key.as_str())
                    && !current_completed_keys.contains(prev_key.as_str())
                {
                    let guided_meta = GUIDED_TOUR_ROADMAP_META
                        .iter()
                        .find(|m| m.0 == prev_key.as_str());
                    let restartable = *prev_restartable || guided_meta.is_some();
                    let restart_detail = if !restartable {
                        None
                    } else if let Some(meta) = guided_meta {
                        Some(format!("{} in {}", meta.2, meta.4))
                    } else if !prev_giver.is_empty() {
                        Some(prev_giver.clone())
                    } else {
                        None
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Abandoned,
                        title: prev_title.clone(),
                        detail: restart_detail,
                        step: step_of(prev_key),
                        tour_all_done: false,
                        restartable,
                    });
                }
            }
            for c in &snap.completed {
                if !self.seen_completed.contains(&c.key) {
                    let is_mastery = newly_mastered && GUIDED_TOUR_KEYS.contains(&c.key.as_str());
                    let next_detail = if is_mastery {
                        None
                    } else {
                        GUIDED_TOUR_KEYS
                            .iter()
                            .position(|&k| k == c.key.as_str())
                            .and_then(|idx| {
                                let next_meta = GUIDED_TOUR_ROADMAP_META.get(idx + 1)?;
                                if snap.tour_step_done(next_meta.0)
                                    || current_active_keys.contains(next_meta.0)
                                {
                                    return None;
                                }
                                let next_step = idx + 2;
                                let offered_here =
                                    snap.available.iter().any(|av| av.key == next_meta.0);
                                Some(if offered_here {
                                    format!(
                                        "Next ({next_step}/{}): Speak with {} here",
                                        GUIDED_TOUR_KEYS.len(),
                                        next_meta.2
                                    )
                                } else {
                                    format!(
                                        "Next ({next_step}/{}): {} in {}",
                                        GUIDED_TOUR_KEYS.len(),
                                        next_meta.2,
                                        next_meta.4
                                    )
                                })
                            })
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Completed,
                        title: c.title.clone(),
                        detail: next_detail,
                        step: step_of(&c.key),
                        tour_all_done: is_mastery,
                        restartable: false,
                    });
                }
            }
        }
        self.hydrated = true;
        self.seen_active.clear();
        self.seen_active_meta.clear();
        self.seen_recover_rig.clear();
        self.seen_ready.clear();
        self.seen_checkpoints.clear();
        for q in &snap.active {
            self.seen_active.insert(q.key.clone());
            self.seen_active_meta.insert(
                q.key.clone(),
                (q.title.clone(), q.allow_restart, q.giver_name.clone()),
            );
            let needs_rec = needs_recovery(q);
            if needs_rec {
                self.seen_recover_rig.insert(q.key.clone());
            } else if q.ready_to_finish || q.can_finish_now {
                self.seen_ready.insert(q.key.clone());
            }
            for cp in &q.checkpoints {
                if cp.checked || cp.live_ready {
                    let cp_id = if cp.id.is_empty() { &cp.title } else { &cp.id };
                    self.seen_checkpoints.insert(format!("{}:{cp_id}", q.key));
                }
            }
        }
        self.seen_completed.clear();
        for c in &snap.completed {
            self.seen_completed.insert(c.key.clone());
        }
        self.seen_tour_all_done = tour_all_done;
        out
    }

    /// Re-evaluates deferred Step 4 readiness when live ship stowage updates (e.g. after
    /// the recover command puts `1t carbon_ore` into the hold), firing the deferred `Ready`
    /// milestone immediately without waiting for another quest keyframe.
    pub fn observe_stowage(
        &mut self,
        snap: &QuestsSnapshot,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Vec<QuestMilestone> {
        let mut out = Vec::new();
        let Some(st) = stowage else {
            return out;
        };
        if !self.hydrated || snap.active.is_empty() {
            return out;
        }
        let step_of = |key: &str| {
            GUIDED_TOUR_KEYS
                .iter()
                .position(|&k| k == key)
                .map(|idx| idx + 1)
        };
        for q in &snap.active {
            let needs_rec = QuestsSnapshot::hold_readiness_line_for(q, st)
                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
            if needs_rec {
                self.seen_recover_rig.insert(q.key.clone());
            } else {
                self.seen_recover_rig.remove(&q.key);
                if (q.ready_to_finish || q.can_finish_now) && !self.seen_ready.contains(&q.key) {
                    self.seen_ready.insert(q.key.clone());
                    let turn_in_detail = if q.turn_in_name.is_empty() {
                        None
                    } else if q.next_room_name.is_empty() {
                        Some(q.turn_in_name.clone())
                    } else {
                        Some(format!("{} ({})", q.turn_in_name, q.next_room_name))
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Ready,
                        title: q.title.clone(),
                        detail: turn_in_detail,
                        step: step_of(&q.key),
                        tour_all_done: false,
                        restartable: false,
                    });
                }
            }
        }
        out
    }
}

const KNOWN_TRADE_COMMODITIES: [(&str, &[&str]); 10] = [
    (
        "industrial_parts",
        &["industrial_parts", "industrial parts"],
    ),
    ("carbon_ore", &["carbon_ore", "carbon ore"]),
    (
        "structural_alloys",
        &["structural_alloys", "structural alloys"],
    ),
    ("rare_earths", &["rare_earths", "rare earths"]),
    ("water_ice", &["water_ice", "water ice"]),
    ("provisions", &["provisions"]),
    ("propellant", &["propellant"]),
    ("volatiles", &["volatiles"]),
    ("silicates", &["silicates"]),
    ("metals", &["metals"]),
];

/// The ports that are landing sites with ore.
pub const MINING_SITES: [&str; 7] = [
    "commons",
    "ahuna",
    "occator",
    "kerwan",
    "juling",
    "urvara",
    "rheasilvia",
];

/// What a departure for a landing site says while no rig is aboard. It does not hold her.
pub(super) const NO_RIG: &str =
    "No rig in your bay. There is nothing to do at a landing site without one.";

/// The commands that show the terms of the license, and of the lease of a rig. Each is paid with `go`.
pub const LICENSE_COMMAND: &str = "+license/buy";
pub const LEASE_COMMAND: &str = "+tv/lease";

/// The name of a port by its venue word.
#[must_use]
pub(super) fn port_label(venue: &str) -> Option<&'static str> {
    let port = KNOWN_DESTINATIONS.iter().find(|(id, ..)| *id == venue);
    port.map(|(_, name, _)| *name)
}

pub(super) const KNOWN_DESTINATIONS: [(&str, &str, &[&str]); 13] = [
    (
        "stickney",
        "Stickney Yards",
        &[
            "+ship/plan stickney",
            "+ship/order depart stickney",
            "stickney yards",
            "stickney",
        ],
    ),
    (
        "ceres",
        "Ceres Freeport",
        &[
            "+ship/plan ceres",
            "+ship/order depart ceres",
            "ceres freeport",
            "back to ceres",
            "return to ceres",
        ],
    ),
    (
        "luna",
        "Aitken Highport",
        &[
            "+ship/plan luna",
            "+ship/order depart luna",
            "aitken highport",
        ],
    ),
    (
        "deimos",
        "Voltaire Anchorage",
        &[
            "+ship/plan deimos",
            "+ship/order depart deimos",
            "voltaire anchorage",
        ],
    ),
    (
        "titan",
        "Ligeia Terminal",
        &[
            "+ship/plan titan",
            "+ship/order depart titan",
            "ligeia terminal",
        ],
    ),
    (
        "isidis",
        "Isidis Concession",
        &[
            "+ship/plan isidis",
            "+ship/order depart isidis",
            "isidis concession",
        ],
    ),
    (
        "commons",
        "Freeport Commons",
        &["+ship/plan commons", "freeport commons"],
    ),
    ("ahuna", "Ahuna Flank", &["+ship/plan ahuna", "ahuna flank"]),
    (
        "occator",
        "Occator Rim",
        &["+ship/plan occator", "occator rim"],
    ),
    (
        "kerwan",
        "Kerwan Floor",
        &["+ship/plan kerwan", "kerwan floor"],
    ),
    (
        "juling",
        "Juling Shadow",
        &["+ship/plan juling", "juling shadow"],
    ),
    (
        "urvara",
        "Urvara Reach",
        &["+ship/plan urvara", "urvara reach"],
    ),
    (
        "rheasilvia",
        "Rheasilvia Commons",
        &["+ship/plan rheasilvia", "rheasilvia commons"],
    ),
];

#[must_use]
pub fn normalize_good_slug(raw: &str) -> String {
    let trimmed = raw.trim().to_ascii_lowercase();
    let tail = trimmed
        .rsplit_once(':')
        .map_or(trimmed.as_str(), |(_, rhs)| rhs);
    let mut out = String::with_capacity(tail.len());
    let mut prev_us = false;
    for ch in tail.chars() {
        let mapped = if ch == '-' || ch.is_ascii_whitespace() {
            '_'
        } else {
            ch
        };
        if mapped == '_' {
            if !prev_us {
                out.push('_');
            }
            prev_us = true;
        } else {
            out.push(mapped);
            prev_us = false;
        }
    }
    out
}

fn extract_leading_positive_i64(text: &str) -> Option<i64> {
    let bytes = text.as_bytes();
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i].is_ascii_digit() {
            let mut val: i64 = 0;
            while i < bytes.len() && bytes[i].is_ascii_digit() && val < 10_000 {
                val = val * 10 + i64::from(bytes[i] - b'0');
                i += 1;
            }
            if val > 0 {
                return Some(val);
            }
        } else {
            i += 1;
        }
    }
    None
}

/// Infer a corridor port slug (`"ceres"`, `"stickney"`, `"luna"`, `"deimos"`, `"titan"`)
/// from a canonical station room entry prefix (`room.c*`, `room.p*`, `room.l*`, `room.d*`, `room.t*`).
#[must_use]
pub fn infer_station_port_from_room_entry(room_entry: &str) -> Option<&'static str> {
    let low = room_entry.trim().to_ascii_lowercase();
    let rest = low.strip_prefix("room.")?;
    let mut chars = rest.chars();
    let prefix = chars.next()?;
    let second = chars.next()?;
    if !second.is_ascii_digit() {
        return None;
    }
    match prefix {
        'c' => Some("ceres"),
        'p' => Some("stickney"),
        'l' => Some("luna"),
        'd' => Some("deimos"),
        't' => Some("titan"),
        _ => None,
    }
}

fn infer_origin_port_from_trade_quest(
    q: &ActiveQuest,
    exclude_dest_port: Option<&str>,
) -> Option<&'static str> {
    let cp = q
        .checkpoints
        .iter()
        .find(|c| !c.checked && !c.live_ready)
        .or_else(|| q.checkpoints.first());
    let text_low = format!(
        "{} {} {} {}",
        q.title,
        cp.map(|c| c.title.as_str()).unwrap_or(""),
        cp.map(|c| c.instructions.as_str()).unwrap_or(""),
        q.next_step
    )
    .to_ascii_lowercase();
    for port in ["ceres", "stickney", "luna", "deimos", "titan"] {
        if exclude_dest_port.is_some_and(|dp| dp.eq_ignore_ascii_case(port)) {
            continue;
        }
        if text_low.contains(&format!("at {port}"))
            || text_low.contains(&format!("from {port}"))
            || text_low.contains(&format!("{port}'s"))
            || text_low.contains(&format!("{port} exchange"))
            || text_low.contains(&format!("{port} co-op"))
        {
            return Some(port);
        }
    }
    None
}

impl QuestsSnapshot {
    /// Reads what the server has said of the ship, and tells every quest.
    pub fn observe_ship(&mut self, read: impl FnOnce(&mut QuestShip)) {
        let mut ship = std::mem::take(&mut self.ship);
        read(Arc::make_mut(&mut ship));
        self.set_ship(ship);
    }

    /// Carries what is known of the ship onto a new quest frame, which does not hold it.
    pub fn set_ship(&mut self, ship: Arc<QuestShip>) {
        for q in &mut self.active {
            q.rig_out = ship.rig_to_recover();
            q.ship = Arc::clone(&ship);
        }
        self.ship = ship;
    }

    /// The slot of the rig to bring home.
    #[must_use]
    pub fn rig_to_recover(&self) -> Option<u8> {
        self.ship.rig_to_recover()
    }

    /// The family of ore whose readings the next act on a pad needs, or none where nobody needs them.
    #[must_use]
    pub fn pad_family(&self, tracked_key: Option<&str>) -> Option<String> {
        let mining = self
            .tracked_only(tracked_key)?
            .surface_mining_status(None)?;
        mining.pad.map(|_| mining.recommended_family)
    }

    /// The landing site of a mining quest: the first that a step of it names, done or not.
    #[must_use]
    fn mining_site_of(q: &ActiveQuest) -> &'static str {
        let named = q.checkpoints.iter().find_map(|cp| {
            let text = cp.instructions.to_ascii_lowercase();
            text.split("+ship/plan ").skip(1).find_map(|rest| {
                let word = rest
                    .split(|c: char| !(c.is_ascii_alphanumeric() || c == '_'))
                    .next()?;
                MINING_SITES.into_iter().find(|site| *site == word)
            })
        });
        named.unwrap_or("commons")
    }

    /// Whether a step of the tour is done. The fit-out counts as done for a player who is past it.
    fn tour_step_done(&self, key: &str) -> bool {
        let done = |key: &str| self.completed.iter().any(|c| c.key == key);
        let under_way = |key: &str| self.active.iter().any(|q| q.key == key);
        let mut after = GUIDED_TOUR_KEYS
            .iter()
            .skip_while(|it| **it != FIT_OUT_STEP);
        done(key)
            || (key == FIT_OUT_STEP && after.any(|it| *it != key && (done(it) || under_way(it))))
    }

    /// The command that brings home the rig that is out.
    #[must_use]
    pub fn recover_command(&self) -> &'static str {
        recover_rig_command(self.rig_to_recover())
    }

    /// Puts rig 1 outside the bay, or in it.
    #[cfg(test)]
    pub(super) fn set_rig_out(&mut self, out: bool) {
        let state = if out { "out" } else { "bay" };
        let rig = serde_json::json!({ "rig": { "slot": 1, "state": state } });
        self.observe_ship(|ship| ship.observe_rig_status(&rig));
    }

    /// Default tracked quest key: prefers an active Guided Tour quest over unrelated side jobs.
    #[must_use]
    pub fn default_tracked_key(&self) -> Option<&str> {
        self.active
            .iter()
            .find(|q| {
                GUIDED_TOUR_KEYS.contains(&q.key.as_str())
                    || q.category.eq_ignore_ascii_case("guided")
            })
            .or_else(|| self.active.first())
            .map(|q| q.key.as_str())
    }

    pub(crate) fn ordered_active<'a>(&'a self, tracked_key: Option<&str>) -> Vec<&'a ActiveQuest> {
        let mut out = Vec::with_capacity(self.active.len());
        let effective_key = tracked_key
            .filter(|tk| self.active.iter().any(|q| q.key == *tk))
            .or_else(|| self.default_tracked_key());
        if let Some(tk) = effective_key
            && let Some(found) = self.active.iter().find(|q| q.key == tk)
        {
            out.push(found);
        }
        for q in &self.active {
            if !out.iter().any(|existing| existing.key == q.key) {
                out.push(q);
            }
        }
        out
    }

    #[must_use]
    pub fn active_trade_needs(&self, tracked_key: Option<&str>) -> Vec<QuestTradeNeed> {
        for q in self.ordered_active(tracked_key) {
            let mut out = Vec::new();
            let mut seen = HashSet::new();
            for cp in &q.checkpoints {
                if cp.checked || cp.live_ready {
                    continue;
                }
                let id_low = cp.id.to_ascii_lowercase();
                let title_low = cp.title.to_ascii_lowercase();
                let instr_low = cp.instructions.to_ascii_lowercase();
                if !matches!(
                    StepKind::of(Some(cp), ""),
                    StepKind::Trade | StepKind::Other
                ) {
                    continue;
                }
                let primary = format!("{id_low} {title_low}");
                let named = |text: &str| {
                    let mut goods = KNOWN_TRADE_COMMODITIES.iter();
                    goods.find(|(_, pats)| pats.iter().any(|p| text.contains(p)))
                };
                let slug = match &cp.objective {
                    Some(objective) => Some(objective.commodity.as_str()),
                    None => named(&primary)
                        .or_else(|| named(&instr_low))
                        .map(|(slug, _)| *slug),
                };
                let Some(slug) = slug.filter(|slug| !slug.is_empty()) else {
                    continue;
                };
                let kind = cp.objective.as_ref().map(|it| it.kind.as_str());
                let wants_buy = id_low.starts_with("buy_")
                    || id_low.starts_with("deliver_")
                    || id_low.starts_with("return_")
                    || title_low.contains("buy ")
                    || title_low.contains("haul ")
                    || instr_low.contains("buy ");
                let wants_sell = id_low.starts_with("sell_")
                    || id_low.starts_with("deliver_")
                    || id_low.starts_with("return_")
                    || title_low.contains("sell ")
                    || title_low.contains("deliver ")
                    || title_low.contains("haul ")
                    || instr_low.contains("+market/sell");
                let wants_buy = kind.map_or(wants_buy, |kind| kind != "market_sale");
                let wants_sell = kind.map_or(wants_sell, |kind| kind != "market_purchase");
                if !wants_buy && !wants_sell {
                    continue;
                }
                let dedup = (slug, wants_buy, wants_sell);
                if !seen.insert(dedup) {
                    continue;
                }
                let asked = cp.objective.as_ref().map(|it| it.quantity);
                let target_quantity = asked
                    .filter(|quantity| *quantity > 0)
                    .or_else(|| extract_leading_positive_i64(&cp.title))
                    .or_else(|| extract_leading_positive_i64(&cp.instructions))
                    .unwrap_or(1);
                out.push(QuestTradeNeed {
                    quest_title: q.title.clone(),
                    checkpoint_title: cp.title.clone(),
                    commodity_slug: slug.to_string(),
                    target_quantity,
                    wants_buy,
                    wants_sell,
                    room_entry: cp.room_entry.clone(),
                    room_name: cp.room_name.clone(),
                });
            }
            if !out.is_empty() {
                return out;
            }
        }
        Vec::new()
    }

    #[must_use]
    pub fn active_trade_need(&self, tracked_key: Option<&str>) -> Option<QuestTradeNeed> {
        self.active_trade_needs(tracked_key).into_iter().next()
    }

    #[must_use]
    pub fn active_destination_port(
        &self,
        tracked_key: Option<&str>,
    ) -> Option<QuestDestinationHint> {
        for q in self.ordered_active(tracked_key) {
            if let Some(mining) = Self::mining_of(q)
                && !mining.ground_work_done()
            {
                if q.ship.at.is_some_and(|at| at != ShipAt::Station) {
                    return None;
                }
                let site = mining.site;
                return Some(QuestDestinationHint {
                    quest_title: q.title.clone(),
                    port_id: site.to_owned(),
                    port_label: port_label(site).unwrap_or(site).to_owned(),
                });
            }
            let mut has_pending_cp = false;
            for cp in &q.checkpoints {
                if cp.checked || cp.live_ready {
                    continue;
                }
                has_pending_cp = true;
                let combined = format!("{} {}", cp.instructions, cp.title).to_ascii_lowercase();
                for prefix in ["+ship/plan ", "+ship/order depart ", "+ship/undock "] {
                    if let Some(pos) = combined.find(prefix) {
                        let rest = &combined[pos + prefix.len()..];
                        let word: String = rest
                            .chars()
                            .take_while(|c| c.is_ascii_alphanumeric() || *c == '_')
                            .collect();
                        if let Some((id, label, _)) =
                            KNOWN_DESTINATIONS.iter().find(|(id, _, _)| *id == word)
                        {
                            return Some(QuestDestinationHint {
                                quest_title: q.title.clone(),
                                port_id: (*id).to_string(),
                                port_label: (*label).to_string(),
                            });
                        }
                    }
                }
                if let Some((id, label, _)) = KNOWN_DESTINATIONS
                    .iter()
                    .find(|(_, _, pats)| pats.iter().any(|p| combined.contains(p)))
                {
                    return Some(QuestDestinationHint {
                        quest_title: q.title.clone(),
                        port_id: (*id).to_string(),
                        port_label: (*label).to_string(),
                    });
                }
            }
            if !q.can_finish_now
                && !q.turn_in_here
                && (q.ready_to_finish || (!has_pending_cp && !q.checkpoints.is_empty()))
            {
                let turn_in_room = if !q.next_room_entry.is_empty() {
                    Some(q.next_room_entry.as_str())
                } else {
                    q.checkpoints
                        .last()
                        .map(|c| c.room_entry.as_str())
                        .filter(|s| !s.is_empty())
                };
                if let Some(port_slug) = turn_in_room.and_then(infer_station_port_from_room_entry)
                    && let Some((id, label, _)) = KNOWN_DESTINATIONS
                        .iter()
                        .find(|(id, _, _)| *id == port_slug)
                {
                    return Some(QuestDestinationHint {
                        quest_title: q.title.clone(),
                        port_id: (*id).to_string(),
                        port_label: (*label).to_string(),
                    });
                }
            }
        }
        None
    }

    #[must_use]
    pub fn surface_mining_status(
        &self,
        tracked_key: Option<&str>,
    ) -> Option<QuestSurfaceMiningStatus> {
        let mut quests = self.ordered_active(tracked_key).into_iter();
        quests.find_map(Self::mining_of)
    }

    fn mining_of(q: &ActiveQuest) -> Option<QuestSurfaceMiningStatus> {
        let mut scan_done = None;
        let mut sound_done = None;
        let mut mine_done = None;
        let mut ore_slug = "";
        for cp in &q.checkpoints {
            let done = Some(cp.checked || cp.live_ready);
            match StepKind::of(Some(cp), "") {
                StepKind::Scan => scan_done = done,
                StepKind::Sound => sound_done = done,
                StepKind::Mine => {
                    mine_done = done;
                    let text = format!("{} {} {}", cp.id, cp.title, cp.instructions);
                    let text = text.to_ascii_lowercase();
                    let says = |words: &[&str]| words.iter().any(|word| text.contains(word));
                    if let Some(objective) = &cp.objective {
                        ore_slug = &objective.commodity;
                    } else if says(&["carbon_ore", "carbon ore"]) {
                        ore_slug = "carbon_ore";
                    } else if says(&["rare_earths", "rare earths"]) {
                        ore_slug = "rare_earths";
                    } else if says(&["volatiles", "water_ice"]) {
                        ore_slug = "volatiles";
                    } else if says(&["metals"]) {
                        ore_slug = "metals";
                    }
                }
                _ => {}
            }
        }
        scan_done.or(sound_done).or(mine_done)?;
        if ore_slug.is_empty() {
            ore_slug = "carbon_ore";
        }
        let recommended_family = match ore_slug {
            "carbon_ore" => "carbon",
            "rare_earths" => "strategic",
            "metals" => "metals",
            _ => "volatiles",
        };
        let mut status = QuestSurfaceMiningStatus {
            quest_title: q.title.clone(),
            target_ore_slug: ore_slug.to_owned(),
            recommended_family: recommended_family.to_owned(),
            scan_done: scan_done.unwrap_or(false),
            sound_done: sound_done.unwrap_or(false),
            mine_done: mine_done.unwrap_or(false),
            recover_rig: mine_done == Some(true)
                && q.rig_out.is_some()
                && !q.can_finish_now
                && !(q.can_check_now && q.turn_in_here),
            has_mine_step: mine_done.is_some(),
            survey_done: scan_done.unwrap_or(true) && sound_done.unwrap_or(true),
            site: Self::mining_site_of(q),
            pad: None,
            rig_out: q.rig_out,
        };
        status.pad = q.ship.pad_step(&status);
        Some(status)
    }

    /// The next act of the tracked quest on the pad where the ship stands.
    #[must_use]
    pub fn pad_step(&self, tracked_key: Option<&str>) -> Option<PadStep> {
        let q = self.ordered_active(tracked_key).into_iter().next()?;
        Self::mining_of(q)?.pad
    }

    /// Returns `(room_entry, is_turn_in)` for the tracked active quest's next station room objective,
    /// falling back to the next guided NPC giver room between steps.
    #[must_use]
    pub fn active_objective_room(&self, tracked_key: Option<&str>) -> Option<(String, bool)> {
        self.active_objective_room_with_stowage(tracked_key, None)
    }

    /// Stowage-aware variant of [`Self::active_objective_room`]: during Step 2 (`+coop/refit`),
    /// dynamically redirects station wayfinding to `room.c07_exchange` while cargo remains in the
    /// For Step 2 refit quests (`+coop/refit`), route to `room.c07_exchange` while cargo remains in
    /// the hold (provisions and propellant may stay aboard), flipping back to the Co-op
    /// Registry once the cargo hold is clear for refit.
    #[must_use]
    pub fn active_objective_room_with_stowage(
        &self,
        tracked_key: Option<&str>,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Option<(String, bool)> {
        if let Some(q) = self.ordered_active(tracked_key).into_iter().next() {
            let is_turn_in = q.ready_to_finish || q.can_finish_now;
            if !is_turn_in
                && let Some(st) = stowage
                && Self::suggested_action_for(q)
                    .is_some_and(|a| a.command.to_ascii_lowercase().starts_with("+coop/refit"))
            {
                let has_cargo = st.cargo_kg > 0 || st.cargo_lots.iter().any(|(_, _, qty)| *qty > 0);
                if has_cargo {
                    return Some(("room.c07_exchange".to_string(), false));
                }
            }
            if !is_turn_in && let Some(st) = stowage {
                let single = Self {
                    active: vec![q.clone()],
                    ..Default::default()
                };
                let needs = single.active_trade_needs(None);
                // A license or a lease in front of the purchases comes first, and the server says where that is.
                let mut unmet = q
                    .checkpoints
                    .iter()
                    .filter(|cp| !cp.checked && !cp.live_ready);
                let buys_next = unmet.next().is_none_or(|first| {
                    let only = ActiveQuest {
                        checkpoints: vec![first.clone()],
                        ..q.clone()
                    };
                    let only = Self {
                        active: vec![only],
                        ..Default::default()
                    };
                    only.active_trade_need(None).is_some()
                });
                if buys_next
                    && !needs.is_empty()
                    && needs.iter().all(|n| n.wants_buy && !n.wants_sell)
                {
                    let is_satisfied = |n: &QuestTradeNeed| -> bool {
                        let req = n.target_quantity.max(1);
                        match n.commodity_slug.as_str() {
                            "provisions" => st.provisions_days >= req,
                            "propellant" => (st.propellant_kg / 1000) >= req,
                            slug => {
                                let have: i64 = st
                                    .cargo_lots
                                    .iter()
                                    .filter(|(g, l, _)| {
                                        normalize_good_slug(g) == slug
                                            || normalize_good_slug(l) == slug
                                    })
                                    .map(|(_, _, qty)| (*qty).max(0))
                                    .sum();
                                have >= req
                            }
                        }
                    };
                    if let Some(next_need) = needs.iter().find(|n| !is_satisfied(n)) {
                        if !next_need.room_entry.is_empty() {
                            return Some((next_need.room_entry.clone(), false));
                        }
                        if next_need.commodity_slug == "provisions" {
                            return Some(("room.c08_chandlery".to_string(), false));
                        }
                        if next_need.commodity_slug == "propellant" {
                            return Some(("room.c07_exchange".to_string(), false));
                        }
                    } else if q.key == STORES_STEP {
                        return Some(("room.c05_registry".to_string(), false));
                    }
                }
            }
            if !q.next_room_entry.is_empty() {
                return Some((q.next_room_entry.clone(), is_turn_in));
            }
            for cp in &q.checkpoints {
                if !cp.checked && !cp.live_ready && !cp.room_entry.is_empty() {
                    return Some((cp.room_entry.clone(), is_turn_in));
                }
            }
            return None;
        }
        self.next_guided_offer()
            .map(|next| (next.giver_room_entry.to_string(), false))
    }

    /// Resolve the ship interior target compartment (`"airlock"` when docked at the
    /// active quest's objective port, `"bay"` for active surface mining quests, or
    /// `"bridge"` for active corridor flight quests).
    #[must_use]
    pub fn active_ship_target_compartment(
        &self,
        tracked_key: Option<&str>,
    ) -> Option<&'static str> {
        self.active_ship_target_compartment_for_port(tracked_key, None)
    }

    /// Docked-port aware ship compartment resolver for cross-port disembark wayfinding.
    #[must_use]
    pub fn active_ship_target_compartment_for_port(
        &self,
        tracked_key: Option<&str>,
        docked_port: Option<&str>,
    ) -> Option<&'static str> {
        self.active_ship_target_compartment_for_location(tracked_key, docked_port, false)
    }

    /// Return a single-quest snapshot containing only the currently tracked active quest,
    /// preventing station/ship wayfinding from leaking into untracked quests in the log.
    #[must_use]
    pub fn tracked_only(&self, tracked_key: Option<&str>) -> Option<Self> {
        let q = self.ordered_active(tracked_key).into_iter().next()?;
        Some(Self {
            active: vec![q.clone()],
            ..Default::default()
        })
    }

    /// Docked-port and settled-pad aware ship compartment resolver:
    /// - Docked at station (`!settled_pad`) with incomplete Step 4 mining -> `"bridge"` (fly to surface site).
    /// - Settled on a surface pad (or station-docked unset) with incomplete Step 4 mining -> `"bay"`.
    /// - Step 4 mining complete, not yet docked at turn-in station -> `"bridge"` (lift off & return to Ceres).
    /// - Docked at turn-in station (`!settled_pad`) with mining done or non-mining quest -> `"airlock"`.
    #[must_use]
    pub fn active_ship_target_compartment_for_location(
        &self,
        tracked_key: Option<&str>,
        docked_port: Option<&str>,
        settled_pad: bool,
    ) -> Option<&'static str> {
        self.active_ship_target_compartment_for_location_with_stowage(
            tracked_key,
            docked_port,
            settled_pad,
            None,
        )
    }

    /// Live-stowage-aware ship compartment resolver:
    /// - Step 4 post-mine (`mine_done`) on a surface pad with live stowage showing `ore_qty < 1`
    ///   routes to `"bay"` (`[RECOVER RIG FIRST]`), flipping to `"bridge"` once ore is stowed.
    /// - Cross-port buy+deliver quests (Steps 7 & 8) while docked at the origin port without the
    ///   required cargo loaded route to `"airlock"` (`+ship/leave` to buy ashore) before `"bridge"`.
    #[must_use]
    pub fn active_ship_target_compartment_for_location_with_stowage(
        &self,
        tracked_key: Option<&str>,
        docked_port: Option<&str>,
        settled_pad: bool,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Option<&'static str> {
        let tracked_snap = self.tracked_only(tracked_key);
        let mining = tracked_snap
            .as_ref()
            .and_then(|s| s.surface_mining_status(tracked_key));
        if let Some(pad) = mining.as_ref().and_then(|it| it.pad.as_ref()) {
            return Some(if pad.home { "bridge" } else { "bay" });
        }
        let docked_station = if settled_pad {
            None
        } else {
            docked_port.filter(|s| !s.is_empty())
        };
        if let Some(docked) = docked_station
            && let Some(q) = tracked_snap.as_ref().and_then(|s| s.active.first())
        {
            let mining_blocking = mining.as_ref().is_some_and(|m| !m.mine_done);
            if !mining_blocking || q.ready_to_finish || q.can_finish_now {
                let target_port = self
                    .active_objective_room(tracked_key)
                    .and_then(|(room_entry, _)| infer_station_port_from_room_entry(&room_entry));
                if let Some(tp) = target_port
                    && tp.eq_ignore_ascii_case(docked)
                {
                    return Some("airlock");
                }
                if !q.ready_to_finish
                    && !q.can_finish_now
                    && let Some(st) = stowage
                    && let Some(need) = tracked_snap
                        .as_ref()
                        .and_then(|s| s.active_trade_need(tracked_key))
                    && need.wants_buy
                    && need.wants_sell
                    && need.commodity_slug != "propellant"
                    && need.commodity_slug != "provisions"
                {
                    let have: i64 = st
                        .cargo_lots
                        .iter()
                        .filter(|(g, l, _)| {
                            normalize_good_slug(g) == need.commodity_slug
                                || normalize_good_slug(l) == need.commodity_slug
                        })
                        .map(|(_, _, qty)| (*qty).max(0))
                        .sum();
                    if have < need.target_quantity.max(1) {
                        let origin_port = infer_origin_port_from_trade_quest(q, target_port);
                        let at_origin = match origin_port {
                            Some(op) => op.eq_ignore_ascii_case(docked),
                            None => target_port.is_none_or(|tp| !tp.eq_ignore_ascii_case(docked)),
                        };
                        if at_origin {
                            return Some("airlock");
                        }
                    }
                }
                if !q.ready_to_finish
                    && !q.can_finish_now
                    && let Some(st) = stowage
                    && Self::origin_port_restock_need(q, st, docked).is_some()
                {
                    return Some("airlock");
                }
            }
        }
        if let Some(m) = mining {
            if !m.mine_done {
                if let Some(docked) = docked_station
                    && let Some(q) = tracked_snap.as_ref().and_then(|s| s.active.first())
                    && let Some(st) = stowage
                    && Self::origin_port_restock_need(q, st, docked).is_some()
                {
                    return Some("airlock");
                }
                return if docked_station.is_some() {
                    Some("bridge")
                } else {
                    Some("bay")
                };
            }
            if let Some(st) = stowage {
                let want = normalize_good_slug(&m.target_ore_slug);
                let ore_qty: i64 = st
                    .cargo_lots
                    .iter()
                    .filter(|(g, l, _)| {
                        normalize_good_slug(g) == want || normalize_good_slug(l) == want
                    })
                    .map(|(_, _, qty)| (*qty).max(0))
                    .sum();
                if m.ore_stowed(ore_qty) == Some(false) {
                    return Some("bay");
                }
            }
            return Some("bridge");
        }
        if tracked_snap
            .as_ref()
            .and_then(|s| s.active_destination_port(tracked_key))
            .is_some()
        {
            return Some("bridge");
        }
        if self.active.is_empty()
            && let Some(next) = self.next_guided_offer()
        {
            if let Some(docked) = docked_station
                && let Some(target_port) = infer_station_port_from_room_entry(next.giver_room_entry)
                && target_port.eq_ignore_ascii_case(docked)
            {
                return Some("airlock");
            }
            if let Some(docked) = docked_station
                && let Some(st) = stowage
                && self.next_guided_offer_restock_need(st, docked).is_some()
            {
                return Some("airlock");
            }
            return Some("bridge");
        }
        None
    }

    /// Compute guided onboarding progress across active, available, and completed quests.
    #[must_use]
    pub fn guided_tour_progress(&self) -> Option<GuidedTourProgress> {
        let step_of = |key: &str| {
            GUIDED_TOUR_KEYS
                .iter()
                .position(|&k| k == key)
                .map(|i| i + 1)
        };
        let done = GUIDED_TOUR_KEYS
            .iter()
            .filter(|key| self.tour_step_done(key));
        let completed = done.count();
        let active_step = self.active.iter().find_map(|q| step_of(&q.key));
        let avail_step = self.available.iter().find_map(|q| step_of(&q.key));
        if completed == 0 && active_step.is_none() && avail_step.is_none() {
            return None;
        }
        let total = GUIDED_TOUR_KEYS.len();
        Some(GuidedTourProgress {
            completed,
            total,
            current_step: active_step.or(avail_step),
            all_done: completed >= total,
        })
    }

    /// Build the Guided Corridor Tour roadmap with live completed / active /
    /// available / upcoming status for each step.
    #[must_use]
    pub fn guided_tour_roadmap(&self) -> Vec<GuidedTourRoadmapStep> {
        GUIDED_TOUR_ROADMAP_META
            .iter()
            .enumerate()
            .map(
                |(
                    idx,
                    &(
                        key,
                        short_label,
                        giver_label,
                        giver_room_entry,
                        giver_room_name,
                        location_label,
                    ),
                )| {
                    let active_match = self.active.iter().find(|q| q.key == key);
                    let status = if self.tour_step_done(key) {
                        GuidedTourStepStatus::Completed
                    } else if active_match.is_some() {
                        GuidedTourStepStatus::Active
                    } else if self.available.iter().any(|a| a.key == key) {
                        GuidedTourStepStatus::Available
                    } else {
                        GuidedTourStepStatus::Upcoming
                    };
                    GuidedTourRoadmapStep {
                        step: idx + 1,
                        key,
                        short_label,
                        giver_label,
                        giver_room_entry,
                        giver_room_name,
                        location_label,
                        status,
                        ready_to_turn_in: active_match
                            .is_some_and(|q| q.can_finish_now || q.ready_to_finish),
                    }
                },
            )
            .collect()
    }

    /// Between-steps guided tour locator: when at least 1 guided step is complete (and not all),
    /// with no active quest and no offer in the current room, returns the next upcoming step.
    #[must_use]
    pub fn next_guided_offer(&self) -> Option<GuidedTourRoadmapStep> {
        if !self.active.is_empty() || !self.available.is_empty() {
            return None;
        }
        let roadmap = self.guided_tour_roadmap();
        let done_count = roadmap
            .iter()
            .filter(|s| s.status == GuidedTourStepStatus::Completed)
            .count();
        if done_count == 0 || done_count >= roadmap.len() {
            return None;
        }
        roadmap
            .into_iter()
            .find(|s| s.status == GuidedTourStepStatus::Upcoming)
    }

    /// Resolve a corridor destination hint for the between-steps Next Guided Offer when the
    /// pilot is viewing the Sky Chart from a different station/body than the next giver's port.
    #[must_use]
    pub fn next_guided_offer_destination(
        &self,
        current_port_or_body: Option<&str>,
    ) -> Option<QuestDestinationHint> {
        let next = self.next_guided_offer()?;
        let port_slug = infer_station_port_from_room_entry(next.giver_room_entry)?;
        let (id, label, _) = KNOWN_DESTINATIONS
            .iter()
            .find(|(id, _, _)| *id == port_slug)?;
        if let Some(cur) = current_port_or_body {
            let cur_low = cur.trim().to_ascii_lowercase();
            let label_low = label.to_ascii_lowercase();
            if !cur_low.is_empty()
                && (cur_low == *id || cur_low.contains(id) || cur_low.contains(&label_low))
            {
                return None;
            }
        }
        Some(QuestDestinationHint {
            quest_title: format!(
                "Next Guided ({}): {} — {}",
                tour_step(next.step),
                next.short_label,
                next.giver_label
            ),
            port_id: (*id).to_string(),
            port_label: (*label).to_string(),
        })
    }

    /// Render a compact, color-coded Guided Corridor Tour roadmap line for the F11 overlay.
    #[must_use]
    pub fn render_guided_tour_roadmap_line(&self) -> Option<Line<'static>> {
        self.render_guided_tour_roadmap_line_with_stowage(None)
    }

    /// Live-stowage-aware variant of [`Self::render_guided_tour_roadmap_line`] that guards
    /// Step 4 (`[RECOVER RIG FIRST]`) with bold `LightRed` `[!]` instead of premature green `[?]`.
    #[must_use]
    pub fn render_guided_tour_roadmap_line_with_stowage(
        &self,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Option<Line<'static>> {
        self.guided_tour_progress()?;
        let steps = self.guided_tour_roadmap();
        let mut spans: Vec<Span<'static>> = Vec::with_capacity(steps.len() * 2);
        for (idx, s) in steps.iter().enumerate() {
            if idx > 0 {
                spans.push(Span::raw("  "));
            }
            let recover_rig_first = s.status == GuidedTourStepStatus::Active
                && stowage.is_some_and(|st| {
                    self.active.iter().any(|q| {
                        q.key == s.key
                            && Self::hold_readiness_line_for(q, st)
                                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
                    })
                });
            let (badge, style) = match s.status {
                GuidedTourStepStatus::Completed => ("[x]", Style::default().fg(Color::Green)),
                GuidedTourStepStatus::Active if recover_rig_first => (
                    "[!]",
                    Style::default()
                        .fg(Color::LightRed)
                        .add_modifier(Modifier::BOLD),
                ),
                GuidedTourStepStatus::Active => {
                    let mark = if s.ready_to_turn_in { "[?]" } else { "[>]" };
                    let color = if s.ready_to_turn_in {
                        Color::Green
                    } else {
                        Color::Yellow
                    };
                    (
                        mark,
                        Style::default().fg(color).add_modifier(Modifier::BOLD),
                    )
                }
                GuidedTourStepStatus::Available => (
                    "[!]",
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                ),
                GuidedTourStepStatus::Upcoming => {
                    ("[ ]", Style::default().add_modifier(Modifier::DIM))
                }
            };
            spans.push(Span::styled(
                format!("{badge} {}. {}", s.step, s.short_label),
                style,
            ));
        }
        Some(Line::from(spans))
    }

    /// Extract a verified, registered next command to prefill for an active quest's next step.
    #[must_use]
    pub fn suggested_action_for(q: &ActiveQuest) -> Option<QuestSuggestedAction> {
        Self::suggested_action_for_with_stowage(q, None)
    }

    /// Live-stowage-aware variant of [`Self::suggested_action_for`]:
    /// - Step 2 refit with cargo/stores aboard -> `Clear Hold (+market/list)` until empty.
    /// - Step 4 post-mine with mined ore stowed -> `Plan <Return Port>` (`+ship/plan <port>`).
    /// - Steps 7 & 8 buy+deliver with cargo not yet loaded -> `Buy Cargo (+market/list)` until loaded.
    #[must_use]
    pub fn suggested_action_for_with_stowage(
        q: &ActiveQuest,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Option<QuestSuggestedAction> {
        Self::suggested_action_for_with_stowage_and_port(q, stowage, None)
    }

    /// Canonical origin-port consumable restock need (`provisions` first, then `propellant`) when
    /// a cross-port quest (Steps 7/8 once cargo is loaded) is ready to depart from an origin port with empty stores or tanks.
    /// Returns `None` once docked at the destination port so cargo sales are never interrupted.
    #[must_use]
    pub(crate) fn normalize_origin_restock_port(current_port: &str) -> Option<&'static str> {
        let low = current_port.trim().to_ascii_lowercase();
        if low.is_empty()
            || MINING_SITES.iter().any(|site| low.contains(site))
            || low.contains("flank")
            || low.contains("rim")
        {
            return None;
        }
        if low.contains("stickney") || low == "phobos" {
            Some("stickney")
        } else if low.contains("ceres") || low.contains("freeport") {
            Some("ceres")
        } else {
            None
        }
    }

    pub fn origin_port_restock_need(
        q: &ActiveQuest,
        stowage: &QuestStowageTelemetry,
        current_port: &str,
    ) -> Option<QuestTradeNeed> {
        if q.can_finish_now || q.ready_to_finish {
            return None;
        }
        let port_slug = Self::normalize_origin_restock_port(current_port)?;
        let single = QuestsSnapshot {
            active: vec![q.clone()],
            ..Default::default()
        };
        let passage = if let Some(mining) = single.surface_mining_status(Some(&q.key)) {
            // Post-mine expeditions never interrupt return/turn-in at Ceres.
            if mining.ground_work_done() {
                return None;
            }
            stowage.passages.to(mining.site)
        } else {
            let dest = single.active_destination_port(Some(&q.key))?;
            if dest.port_id.eq_ignore_ascii_case(port_slug) {
                return None;
            }
            stowage.passages.to(&dest.port_id)
        };
        if let Some(need) = single.active_trade_need(Some(&q.key))
            && need.commodity_slug != "propellant"
            && need.commodity_slug != "provisions"
            && stowage.commodity_qty(&need.commodity_slug) < need.target_quantity.max(1)
        {
            return None;
        }
        let (has_fuel, has_provisions) = stowage.has_for(&passage);
        if !has_provisions {
            let (room_entry, room_name) = if port_slug == "stickney" {
                ("room.p09_commissary", "Yard Commissary")
            } else {
                ("room.c08_chandlery", "Co-op Chandlery")
            };
            return Some(QuestTradeNeed {
                quest_title: q.title.clone(),
                checkpoint_title: "Stock provisions before undocking".into(),
                commodity_slug: "provisions".into(),
                target_quantity: passage.stores_needed.unwrap_or(0).max(10),
                wants_buy: true,
                wants_sell: false,
                room_entry: room_entry.into(),
                room_name: room_name.into(),
            });
        }
        if !has_fuel {
            let (room_entry, room_name) = if port_slug == "stickney" {
                ("room.p08_exchange", "Materials Exchange")
            } else {
                ("room.c07_exchange", "Exchange Hall")
            };
            return Some(QuestTradeNeed {
                quest_title: q.title.clone(),
                checkpoint_title: "Stock propellant before undocking".into(),
                commodity_slug: "propellant".into(),
                target_quantity: passage.tank_needed.unwrap_or(0).max(5),
                wants_buy: true,
                wants_sell: false,
                room_entry: room_entry.into(),
                room_name: room_name.into(),
            });
        }
        None
    }

    /// Origin-port consumable restock need (`provisions` first, then `propellant`) between guided
    /// steps (`active.is_empty()`) when the next guided step's giver is at a different corridor port.
    #[must_use]
    pub fn next_guided_offer_restock_need(
        &self,
        stowage: &QuestStowageTelemetry,
        current_port: &str,
    ) -> Option<QuestTradeNeed> {
        if !self.active.is_empty() {
            return None;
        }
        let port_slug = Self::normalize_origin_restock_port(current_port)?;
        let dest = self.next_guided_offer_destination(Some(port_slug))?;
        let passage = stowage.passages.to(&dest.port_id);
        let (has_fuel, has_provisions) = stowage.has_for(&passage);
        if !has_provisions {
            let (room_entry, room_name) = if port_slug == "stickney" {
                ("room.p09_commissary", "Yard Commissary")
            } else {
                ("room.c08_chandlery", "Co-op Chandlery")
            };
            return Some(QuestTradeNeed {
                quest_title: dest.quest_title,
                checkpoint_title: "Stock provisions before undocking".into(),
                commodity_slug: "provisions".into(),
                target_quantity: passage.stores_needed.unwrap_or(0).max(10),
                wants_buy: true,
                wants_sell: false,
                room_entry: room_entry.into(),
                room_name: room_name.into(),
            });
        }
        if !has_fuel {
            let (room_entry, room_name) = if port_slug == "stickney" {
                ("room.p08_exchange", "Materials Exchange")
            } else {
                ("room.c07_exchange", "Exchange Hall")
            };
            return Some(QuestTradeNeed {
                quest_title: dest.quest_title,
                checkpoint_title: "Stock propellant before undocking".into(),
                commodity_slug: "propellant".into(),
                target_quantity: passage.tank_needed.unwrap_or(0).max(5),
                wants_buy: true,
                wants_sell: false,
                room_entry: room_entry.into(),
                room_name: room_name.into(),
            });
        }
        None
    }

    /// Pre-flight readiness summary for a between-steps off-port `next_guided_offer` transit.
    #[must_use]
    pub fn next_guided_offer_preflight_line(
        &self,
        stowage: &QuestStowageTelemetry,
        current_port: Option<&str>,
    ) -> Option<(String, bool)> {
        if !self.active.is_empty() {
            return None;
        }
        let dest = self.next_guided_offer_destination(current_port)?;
        let restock = current_port.and_then(|p| self.next_guided_offer_restock_need(stowage, p));
        Some(departure_check(stowage, "", &dest, restock))
    }

    /// Live-stowage and current-port aware variant of [`Self::suggested_action_for`]:
    /// additionally suggests `Stock Provisions (+market/list)` / `Stock Propellant (+market/list)`
    /// at the origin port before `+ship/plan <dest>` when cargo is stowed but stores/tanks are empty.
    #[must_use]
    pub fn suggested_action_for_with_stowage_and_port(
        q: &ActiveQuest,
        stowage: Option<&QuestStowageTelemetry>,
        current_port: Option<&str>,
    ) -> Option<QuestSuggestedAction> {
        let mining = Self::mining_of(q);
        if let Some(pad) = mining.as_ref().and_then(|it| it.pad.clone()) {
            let label = pad.label;
            return pad
                .command
                .map(|command| QuestSuggestedAction { label, command });
        }
        if let Some(st) = stowage {
            let single = QuestsSnapshot {
                active: vec![q.clone()],
                ..Default::default()
            };
            if let Some(mining) = single.surface_mining_status(Some(&q.key))
                && mining.ore_stowed(st.commodity_qty(&mining.target_ore_slug)) == Some(false)
            {
                return Some(QuestSuggestedAction {
                    label: "Recover Rig".into(),
                    command: recover_rig_command(q.rig_out).into(),
                });
            }
        }
        if q.can_finish_now || q.can_check_now || q.ready_to_finish {
            return None;
        }
        let pending = q
            .checkpoints
            .iter()
            .find(|cp| !cp.checked && !cp.live_ready);
        let kind = StepKind::of(pending, &q.next_step);
        if kind == StepKind::Refit {
            if let Some(st) = stowage {
                let has_cargo = st.cargo_kg > 0 || st.cargo_lots.iter().any(|(_, _, qty)| *qty > 0);
                if has_cargo {
                    return Some(QuestSuggestedAction {
                        label: "Clear Hold (+market/list)".into(),
                        command: "+market/list".into(),
                    });
                }
            }
            return Some(QuestSuggestedAction {
                label: "Refit Dray-P".into(),
                command: "+coop/refit prospector".into(),
            });
        }
        let act = |label: &str, command: &str| {
            Some(QuestSuggestedAction {
                label: label.into(),
                command: command.into(),
            })
        };
        match kind {
            StepKind::Enroll => return act("Enroll Co-op", "+coop/enroll "),
            StepKind::License => return act("Buy License", LICENSE_COMMAND),
            StepKind::Rig => return act("Lease Rig", LEASE_COMMAND),
            _ => {}
        }
        if let Some(st) = stowage
            && let Some(port) = current_port
        {
            let pre_single = QuestsSnapshot {
                active: vec![q.clone()],
                ..Default::default()
            };
            if let Some(mining) = pre_single.surface_mining_status(Some(&q.key))
                && !mining.mine_done
                && let Some(restock) = Self::origin_port_restock_need(q, st, port)
            {
                let label = if restock.commodity_slug == "provisions" {
                    "Stock Provisions (+market/list)"
                } else {
                    "Stock Propellant (+market/list)"
                };
                return Some(QuestSuggestedAction {
                    label: label.into(),
                    command: "+market/list".into(),
                });
            }
        }
        if matches!(kind, StepKind::Scan | StepKind::Sound | StepKind::Mine) {
            if q.ship.at.is_some_and(|at| at != ShipAt::Pad) {
                let single = QuestsSnapshot {
                    active: vec![q.clone()],
                    ..Default::default()
                };
                let dest = single.active_destination_port(Some(&q.key))?;
                let plan = format!("+ship/plan {}", dest.port_id);
                return act(&format!("Plan {}", dest.port_label), &plan);
            }
            return match kind {
                StepKind::Scan => act("Scan Site", "+tv/1 scan go"),
                StepKind::Sound => act("Sound Pocket", "+tv/1 sound go"),
                _ => act("Mine Ore", "+tv/1 mine go"),
            };
        }
        let single = QuestsSnapshot {
            active: vec![q.clone()],
            ..Default::default()
        };
        if let Some(mining) = single.surface_mining_status(Some(&q.key))
            && mining.mine_done
        {
            let have_ore = stowage.is_some_and(|st| st.commodity_qty(&mining.target_ore_slug) >= 1);
            if have_ore || !mining.recover_rig {
                let (port_id, port_label) =
                    if let Some(dest) = single.active_destination_port(Some(&q.key)) {
                        (dest.port_id, dest.port_label)
                    } else {
                        let slug = infer_station_port_from_room_entry(&q.next_room_entry)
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
                return Some(QuestSuggestedAction {
                    label: format!("Plan {port_label}"),
                    command: format!("+ship/plan {port_id}"),
                });
            }
            return Some(QuestSuggestedAction {
                label: "Recover Rig".into(),
                command: recover_rig_command(mining.rig_out).into(),
            });
        }
        if let Some(st) = stowage
            && let Some(need) = single.active_trade_need(Some(&q.key))
            && need.wants_buy
            && need.commodity_slug != "propellant"
            && need.commodity_slug != "provisions"
        {
            let have: i64 = st
                .cargo_lots
                .iter()
                .filter(|(g, l, _)| {
                    normalize_good_slug(g) == need.commodity_slug
                        || normalize_good_slug(l) == need.commodity_slug
                })
                .map(|(_, _, qty)| (*qty).max(0))
                .sum();
            if have < need.target_quantity.max(1) {
                return Some(QuestSuggestedAction {
                    label: "Buy Cargo (+market/list)".into(),
                    command: "+market/list".into(),
                });
            }
        }
        let active_dest = single.active_destination_port(Some(&q.key));
        if let (Some(st), Some(dest)) = (stowage, active_dest.as_ref())
            && let Some(need) = single.active_trade_need(Some(&q.key))
            && need.wants_sell
            && !need.wants_buy
            && need.commodity_slug == "carbon_ore"
        {
            let at_dest = current_port
                .and_then(Self::normalize_origin_restock_port)
                .is_some_and(|p| p == dest.port_id);
            if !at_dest && st.commodity_qty(&need.commodity_slug) < need.target_quantity.max(1) {
                return Some(QuestSuggestedAction {
                    label: format!(
                        "Recover Rig / Load Ore ({})",
                        recover_rig_command(q.rig_out)
                    ),
                    command: recover_rig_command(q.rig_out).into(),
                });
            }
        }
        if let (Some(st), Some(port)) = (stowage, current_port)
            && let Some(restock) = Self::origin_port_restock_need(q, st, port)
        {
            let label = if restock.commodity_slug == "provisions" {
                "Stock Provisions (+market/list)"
            } else {
                "Stock Propellant (+market/list)"
            };
            return Some(QuestSuggestedAction {
                label: label.into(),
                command: "+market/list".into(),
            });
        }
        if let Some(dest) = active_dest {
            let at_dest = current_port
                .and_then(Self::normalize_origin_restock_port)
                .is_some_and(|p| p == dest.port_id);
            if at_dest {
                if single
                    .active_trade_need(Some(&q.key))
                    .is_some_and(|n| n.wants_sell)
                {
                    return Some(QuestSuggestedAction {
                        label: "Sell Cargo (+market/list)".into(),
                        command: "+market/list".into(),
                    });
                }
                return Some(QuestSuggestedAction {
                    label: "Check Progress (+quest)".into(),
                    command: "+quest".into(),
                });
            }
            return Some(QuestSuggestedAction {
                label: format!("Plan {}", dest.port_label),
                command: format!("+ship/plan {}", dest.port_id),
            });
        }
        let instructions = pending.map_or("", |cp| cp.instructions.as_str());
        if kind == StepKind::Trade
            || instructions.contains("+market/")
            || q.next_step.contains("+market/")
        {
            return Some(QuestSuggestedAction {
                label: "Market Board".into(),
                command: "+market/list".into(),
            });
        }
        None
    }

    /// Returns a verified `+coop/...` action when the tracked active quest asks for Co-op enrollment or Dray-P refit.
    #[must_use]
    pub fn active_coop_action(&self, tracked_key: Option<&str>) -> Option<QuestSuggestedAction> {
        for q in self.ordered_active(tracked_key) {
            if let Some(act) = Self::suggested_action_for(q)
                && act.command.starts_with("+coop/")
            {
                return Some(act);
            }
        }
        None
    }

    /// Format a live hold-progress or Step 2 empty-hold refit readiness line for an active quest
    /// inside the F11 Quest Overlay. Returns `(formatted_text, is_ready)`.
    #[must_use]
    pub fn hold_readiness_line_for(
        q: &ActiveQuest,
        stowage: &QuestStowageTelemetry,
    ) -> Option<(String, bool)> {
        if let Some(act) = Self::suggested_action_for(q)
            && act.command.starts_with("+coop/refit")
        {
            let cargo_kg = stowage.cargo_kg.max(0);
            let has_cargo_lots = stowage.cargo_lots.iter().any(|(_, _, qty)| *qty > 0);
            let cargo_empty = cargo_kg == 0 && !has_cargo_lots;
            let prov_days = stowage.provisions_days.max(0);
            let tank_t = stowage.propellant_kg.max(0) / 1000;
            let ready = cargo_empty;
            let cargo_txt = if cargo_empty {
                "Cargo empty".to_string()
            } else {
                format!("Cargo {:.1}t", cargo_kg as f64 / 1000.0)
            };
            let stores_txt = format!("Stores {prov_days}d OK");
            let tag = if ready { "[READY]" } else { "[REFIT CHECK]" };
            return Some((
                format!("{tag} {cargo_txt} | {stores_txt} | Tank {tank_t}t OK"),
                ready,
            ));
        }
        let single = QuestsSnapshot {
            active: vec![q.clone()],
            ..Default::default()
        };
        let needs = single.active_trade_needs(Some(&q.key));
        if needs.is_empty() {
            let mine = single.surface_mining_status(Some(&q.key))?;
            let current = stowage.commodity_qty(&mine.target_ore_slug);
            let ready = current >= 1;
            let label = mine.target_ore_slug.replace('_', " ").to_ascii_uppercase();
            if ready {
                return Some((format!("[ORE HOLD READY] {label}: {current}/1 t"), true));
            }
            if mine.recover_rig {
                return Some((
                    format!(
                        "[RECOVER RIG FIRST] {label}: {current}/1 t (run {})",
                        recover_rig_command(mine.rig_out)
                    ),
                    false,
                ));
            }
            return Some((format!("[ORE HOLD] {label}: {current}/1 t"), false));
        }
        let eval_need = |need: &QuestTradeNeed| -> (String, i64, i64, &'static str, bool) {
            let target = need.target_quantity.max(1);
            let label = need.commodity_slug.replace('_', " ").to_ascii_uppercase();
            let (current, unit) = match need.commodity_slug.as_str() {
                "propellant" => (stowage.propellant_kg.max(0) / 1000, "t"),
                "provisions" => (stowage.provisions_days.max(0), "d"),
                slug => {
                    let sum: i64 = stowage
                        .cargo_lots
                        .iter()
                        .filter(|(id, name, _)| {
                            normalize_good_slug(id) == slug || normalize_good_slug(name) == slug
                        })
                        .map(|(_, _, qty)| (*qty).max(0))
                        .sum();
                    (sum, "u")
                }
            };
            (label, current, target, unit, current >= target)
        };
        let evaluated: Vec<_> = needs.iter().map(eval_need).collect();
        let primary_idx = evaluated
            .iter()
            .position(|(_, _, _, _, ready)| !*ready)
            .unwrap_or(0);
        let (label, current, target, unit, ready) = &evaluated[primary_idx];
        let tag = if *ready { "[HOLD READY]" } else { "[HOLD]" };
        let mut text = format!("{tag} {label}: {current}/{target} {unit}");
        if evaluated.len() > 1 {
            let extras: Vec<String> = evaluated
                .iter()
                .enumerate()
                // The metals to buy and the metals to deliver are the same load.
                .filter(|(idx, other)| *idx != primary_idx && other.0 != *label)
                .map(|(_, (l, c, t, u, r))| {
                    if *r {
                        format!("{l} {c}/{t}{u} OK")
                    } else {
                        format!("{l} {c}/{t}{u}")
                    }
                })
                .collect();
            if !extras.is_empty() {
                text.push_str(" | ");
                text.push_str(&extras.join(", "));
            }
        }
        Some((text, *ready))
    }

    /// Format a compact cross-port sailing pre-flight fuel & provisions readiness line for
    /// inter-station quests (Steps 7 and 8) inside the F11 Quest Overlay.
    #[must_use]
    pub fn preflight_readiness_line_for(
        q: &ActiveQuest,
        stowage: &QuestStowageTelemetry,
    ) -> Option<(String, bool)> {
        Self::preflight_readiness_line_for_port(q, stowage, None)
    }

    /// The port of the departure that the quest asks for next, with the player at `current_port`.
    #[must_use]
    pub fn departure_port(
        q: &ActiveQuest,
        stowage: &QuestStowageTelemetry,
        current_port: Option<&str>,
    ) -> Option<QuestDestinationHint> {
        let single = QuestsSnapshot {
            active: vec![q.clone()],
            ..Default::default()
        };
        if let Some(mine) = single.surface_mining_status(Some(&q.key))
            && mine.ore_stowed(stowage.commodity_qty(&mine.target_ore_slug)) == Some(false)
        {
            return None;
        }
        // Until a room has said where she is, only a port says that she lies at a station.
        if q.ship.at.is_none()
            && current_port
                .and_then(Self::normalize_origin_restock_port)
                .is_none()
            && Self::mining_of(q).is_some_and(|m| !m.ground_work_done())
        {
            return None;
        }
        if let Some(dest) = single.active_destination_port(Some(&q.key)) {
            let is_surface_mining = single.surface_mining_status(Some(&q.key)).is_some();
            let wants_sell = single
                .active_trade_need(Some(&q.key))
                .is_some_and(|n| n.wants_sell);
            let at_dest = current_port
                .and_then(Self::normalize_origin_restock_port)
                .is_some_and(|p| p == dest.port_id);
            if !is_surface_mining && wants_sell && at_dest {
                return None;
            }
            Some(dest)
        } else {
            None
        }
    }

    /// Port-aware pre-flight readiness line (Steps 7 and 8 cross-port hauls plus pre-mine Step 4
    /// when at a station port `ceres`/`stickney`). Appends the local restock desk when blocked.
    #[must_use]
    pub fn preflight_readiness_line_for_port(
        q: &ActiveQuest,
        stowage: &QuestStowageTelemetry,
        current_port: Option<&str>,
    ) -> Option<(String, bool)> {
        let dest = Self::departure_port(q, stowage, current_port)?;
        let single = QuestsSnapshot {
            active: vec![q.clone()],
            ..Default::default()
        };
        let cargo_req = single
            .active_trade_need(Some(&q.key))
            .filter(|n| n.commodity_slug != "propellant" && n.commodity_slug != "provisions");
        let cargo_gap = cargo_req.map_or_else(String::new, |need| {
            let have = stowage.commodity_qty(&need.commodity_slug);
            let target = need.target_quantity.max(1);
            if have >= target {
                String::new()
            } else {
                let label = need.commodity_slug.replace('_', " ");
                format!("{label} {have}/{target}")
            }
        });
        let restock = current_port.and_then(|p| Self::origin_port_restock_need(q, stowage, p));
        let (mut line, stocked) = departure_check(stowage, &cargo_gap, &dest, restock);
        if q.ship.has_no_rig() && MINING_SITES.contains(&dest.port_id.as_str()) {
            line = format!("{line} {NO_RIG}");
        }
        Some((line, stocked))
    }

    /// Live per-checkpoint stowage/refit badge for an unchecked checkpoint row in the
    /// HUD Quest Tracker and F11 Quest Overlay (Steps 2, 3, 4, 5, 6, 7).
    /// Returns `(badge_text, color, is_ready)`.
    #[must_use]
    pub fn checkpoint_live_badge(
        cp: &QuestCheckpoint,
        st: &QuestStowageTelemetry,
    ) -> Option<(String, Color, bool)> {
        if cp.checked || cp.live_ready {
            return None;
        }
        let kind = StepKind::of(Some(cp), "");
        if kind == StepKind::Refit {
            let cargo_empty = st.cargo_kg <= 0 && !st.cargo_lots.iter().any(|(_, _, q)| *q > 0);
            return if cargo_empty {
                Some(("[HOLD CLEAR]".to_string(), Color::Green, true))
            } else {
                Some(("[CLEAR HOLD]".to_string(), Color::Red, false))
            };
        }

        if kind == StepKind::Mine {
            let text_low =
                format!("{} {} {}", cp.id, cp.title, cp.instructions).to_ascii_lowercase();
            let ore_slug = if let Some(objective) = &cp.objective {
                objective.commodity.as_str()
            } else if text_low.contains("rare_earths") || text_low.contains("rare earths") {
                "rare_earths"
            } else if text_low.contains("metals") {
                "metals"
            } else if text_low.contains("volatiles") || text_low.contains("water_ice") {
                "volatiles"
            } else {
                "carbon_ore"
            };
            let have: i64 = st
                .cargo_lots
                .iter()
                .filter(|(g, l, _)| {
                    normalize_good_slug(g) == ore_slug || normalize_good_slug(l) == ore_slug
                })
                .map(|(_, _, q)| (*q).max(0))
                .sum();
            let asked = cp.objective.as_ref().map(|it| it.quantity);
            let target = asked
                .or_else(|| extract_leading_positive_i64(&cp.title))
                .or_else(|| extract_leading_positive_i64(&cp.instructions))
                .unwrap_or(1)
                .max(1);
            return (have >= target).then(|| ("[STOWED]".to_string(), Color::Green, true));
        }

        let single = Self {
            active: vec![ActiveQuest {
                checkpoints: vec![cp.clone()],
                ..Default::default()
            }],
            ..Default::default()
        };
        let need = single.active_trade_needs(None).into_iter().next()?;
        let target = need.target_quantity.max(1);
        let (have, unit) = match need.commodity_slug.as_str() {
            "propellant" => (st.propellant_kg.max(0) / 1000, "t"),
            "provisions" => (st.provisions_days.max(0), "d"),
            slug => {
                let qty: i64 = st
                    .cargo_lots
                    .iter()
                    .filter(|(g, l, _)| {
                        normalize_good_slug(g) == slug || normalize_good_slug(l) == slug
                    })
                    .map(|(_, _, q)| (*q).max(0))
                    .sum();
                (qty, "u")
            }
        };
        if have >= target {
            let lbl = if need.wants_buy && need.wants_sell {
                "[LOADED -> SAIL]"
            } else {
                "[STOWED]"
            };
            Some((lbl.to_string(), Color::Green, true))
        } else if have > 0 {
            Some((format!("[{have}/{target}{unit}]"), Color::Yellow, false))
        } else {
            None
        }
    }

    /// Order room NPC quest markers by action urgency:
    /// gold turn-in (`?`) -> gold available offer (`!`) -> silver in-progress (`?`),
    /// tie-breaking Guided Captain's Tour steps ahead of optional side markers at equal urgency.
    #[must_use]
    pub fn prioritized_room_markers(&self) -> Vec<&QuestMarker> {
        let mut out: Vec<&QuestMarker> = self.room_markers.iter().collect();
        out.sort_by_key(|m| marker_sort_key(m));
        out
    }

    /// Pick the highest-priority available quest offer in the current room, preferring
    /// Guided Captain's Tour steps ahead of optional side offers.
    #[must_use]
    pub fn prioritized_available_offer(&self) -> Option<&AvailableQuest> {
        self.available
            .iter()
            .find(|a| {
                a.category.eq_ignore_ascii_case("guided")
                    || GUIDED_TOUR_KEYS.contains(&a.key.as_str())
            })
            .or_else(|| self.available.first())
    }

    /// Concise persistent status-bar badge when a quest can be turned in or accepted
    /// right here in the player's current room (`[?] Turn-In [Step n/8] (F11)` / `[!] Offer [Step n/8] (F11)`).
    #[must_use]
    pub fn status_bar_quest_badge(&self) -> Option<(String, Color)> {
        self.status_bar_quest_badge_with_stowage(None)
    }

    /// Live-stowage-aware variant of [`Self::status_bar_quest_badge`] that suppresses premature
    /// green `[?] Turn-In` badges for Step 4 (`[RECOVER RIG FIRST]`) until mined ore is stowed,
    /// rendering a bold `LightRed` `[!] Recover Rig (+tv/1 recover go) [Step 4/8] (F11)` alert instead.
    #[must_use]
    pub fn status_bar_quest_badge_with_stowage(
        &self,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Option<(String, Color)> {
        let step6_blocked_quest = stowage.and_then(|st| {
            self.active.iter().find(|q| {
                Self::hold_readiness_line_for(q, st)
                    .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
            })
        });
        let is_blocked_step6_marker = |m: &QuestMarker| -> bool {
            let Some(q) = step6_blocked_quest else {
                return false;
            };
            m.quest_key.eq_ignore_ascii_case(&q.key)
                || m.quest_key.to_ascii_lowercase().contains("surface_mining")
                || (m.quest_key.is_empty()
                    && (q.turn_in_name.is_empty()
                        || m.npc_name.eq_ignore_ascii_case(&q.turn_in_name)))
        };
        let is_blocked_active = |q: &ActiveQuest| -> bool {
            stowage
                .and_then(|st| Self::hold_readiness_line_for(q, st))
                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
        };

        let prioritized = self.prioritized_room_markers();
        if let Some(m) = prioritized
            .iter()
            .find(|m| m.marker == "turn_in" && !is_blocked_step6_marker(m))
        {
            let step = guided_step_badge(&m.quest_key);
            let text = if m.npc_name.is_empty() {
                format!("[?] Turn-In{step} (F11)")
            } else {
                format!("[?] {}: Turn-In{step} (F11)", m.npc_name)
            };
            return Some((text, Color::Green));
        }
        if let Some(q) = self
            .active
            .iter()
            .find(|q| {
                q.can_finish_now && !is_blocked_active(q) && is_guided_quest(&q.key, &q.category)
            })
            .or_else(|| {
                self.active
                    .iter()
                    .find(|q| q.can_finish_now && !is_blocked_active(q))
            })
        {
            let step = guided_step_badge(&q.key);
            let text = if q.turn_in_name.is_empty() {
                format!("[?] Turn-In{step} (F11)")
            } else {
                format!("[?] {}: Turn-In{step} (F11)", q.turn_in_name)
            };
            return Some((text, Color::Green));
        }
        if let Some(q) = step6_blocked_quest {
            let step = guided_step_badge(&q.key);
            return Some((
                format!(
                    "[!] Recover Rig ({}){step} (F11)",
                    recover_rig_command(q.rig_out)
                ),
                Color::LightRed,
            ));
        }
        if self.available.len() > 1 {
            let step = self
                .prioritized_available_offer()
                .map(|offer| guided_step_badge(&offer.key))
                .unwrap_or_default();
            return Some((
                format!("[!] {} offers{step} (F11)", self.available.len()),
                Color::Yellow,
            ));
        }
        if let Some(m) = prioritized.iter().find(|m| m.marker == "available") {
            let step = guided_step_badge(&m.quest_key);
            let text = if m.npc_name.is_empty() {
                format!("[!] Offer{step} (F11)")
            } else {
                format!("[!] {}: Offer{step} (F11)", m.npc_name)
            };
            return Some((text, Color::Yellow));
        }
        if let Some(offer) = self.prioritized_available_offer() {
            let step = guided_step_badge(&offer.key);
            let text = if offer.giver_name.is_empty() {
                format!("[!] Offer{step} (F11)")
            } else {
                format!("[!] {}: Offer{step} (F11)", offer.giver_name)
            };
            return Some((text, Color::Yellow));
        }
        if self.active.is_empty() {
            if let Some(next) = self.next_guided_offer() {
                return Some((
                    format!(
                        "[!] Next Step {}/{}: {} ({}) (F11)",
                        next.step,
                        GUIDED_TOUR_KEYS.len(),
                        next.giver_label,
                        next.giver_room_name
                    ),
                    Color::Yellow,
                ));
            }
            if self.guided_tour_progress().is_some_and(|p| p.all_done) {
                return Some((
                    format!(
                        "[*] Corridor Captain ({}/{}) (F11)",
                        GUIDED_TOUR_KEYS.len(),
                        GUIDED_TOUR_KEYS.len()
                    ),
                    Color::Green,
                ));
            }
        }
        None
    }
}

fn str_field(v: &Value, key: &str) -> String {
    v.get(key)
        .and_then(Value::as_str)
        .map(clean)
        .unwrap_or_default()
}

fn bool_field(v: &Value, key: &str) -> bool {
    v.get(key).and_then(Value::as_bool).unwrap_or(false)
}

/// A [`MARKS_FEED`] keyframe: the room that it is about, and the marks over the people there.
#[must_use]
pub fn parse_marks_frame(data: &Value) -> (String, Vec<QuestMarker>) {
    (
        str_field(data, "room_id"),
        parse_markers_value(data.get("marks")),
    )
}

fn parse_markers_value(raw: Option<&Value>) -> Vec<QuestMarker> {
    let Some(arr) = raw.and_then(Value::as_array) else {
        return Vec::new();
    };
    let mut out = Vec::with_capacity(arr.len());
    for item in arr {
        let npc_id = str_field(item, "npc_id");
        let npc_name = str_field(item, "npc_name");
        let marker = str_field(item, "marker");
        if npc_id.is_empty() || npc_name.is_empty() {
            continue;
        }
        if !matches!(
            marker.as_str(),
            "turn_in" | "available" | "in_progress" | "passenger" | "crew_hire"
        ) {
            continue;
        }
        let symbol = match marker.as_str() {
            "available" => "!",
            "passenger" => "$",
            "crew_hire" => "#",
            _ => "?",
        }
        .to_owned();
        out.push(QuestMarker {
            npc_id,
            npc_name,
            marker,
            symbol,
            quest_key: str_field(item, "quest_key"),
            quest_title: str_field(item, "title"),
            category: str_field(item, "category"),
            command: str_field(item, "command"),
        });
    }
    out
}

fn parse_checkpoints(raw: Option<&Value>) -> Vec<QuestCheckpoint> {
    let Some(arr) = raw.and_then(Value::as_array) else {
        return Vec::new();
    };
    arr.iter()
        .map(|cp| QuestCheckpoint {
            id: str_field(cp, "id"),
            title: str_field(cp, "title"),
            instructions: str_field(cp, "instructions"),
            room_entry: str_field(cp, "room_entry"),
            room_name: str_field(cp, "room_name"),
            checked: bool_field(cp, "checked"),
            live_ready: bool_field(cp, "live_ready"),
            detail_text: cp.get("detail_text").and_then(Value::as_str).map(clean),
            objective: cp
                .get("objective")
                .map(|it| QuestObjective {
                    kind: str_field(it, "kind"),
                    mode: str_field(it, "mode"),
                    commodity: normalize_good_slug(&str_field(it, "commodity")),
                    quantity: it.get("quantity").and_then(Value::as_i64).unwrap_or(0),
                })
                .filter(|it| !it.kind.is_empty()),
        })
        .collect()
}

fn marker_priority(marker: &str) -> u8 {
    match marker {
        "turn_in" => 0,
        "available" => 1,
        "in_progress" => 2,
        "passenger" => 3,
        "crew_hire" => 4,
        _ => 5,
    }
}

/// A compact colored badge for an NPC (`" [!]"`, `" [?]"`, `" [$]"`, `" [#]"`), from their most
/// urgent mark, with ` xN` when several quests apply. It holds back a Step 4 `turn_in` while the
/// mined ore is not yet in the ship's hold (`0t` stowed).
#[must_use]
pub fn marker_badge_with_count_for_npc_guarded(
    markers: &[QuestMarker],
    npc_id: &str,
    step6_rig_recovery_blocked: bool,
) -> Option<(String, Style)> {
    let mut best: Option<&QuestMarker> = None;
    let mut keys: Vec<String> = Vec::new();
    for m in markers {
        if m.npc_id != npc_id {
            continue;
        }
        let k = if m.quest_key.is_empty() {
            format!("{}:{}", m.marker, m.quest_title)
        } else {
            m.quest_key.clone()
        };
        if !keys.contains(&k) {
            keys.push(k);
        }
        if best.is_none_or(|cur| marker_priority(&m.marker) < marker_priority(&cur.marker)) {
            best = Some(m);
        }
    }
    let found = best?;
    let count = keys.len();
    let count_suffix = if count > 1 {
        format!(" x{count}")
    } else {
        String::new()
    };
    let is_recover_rig = step6_rig_recovery_blocked
        && found.marker == "turn_in"
        && (found.quest_key.is_empty() || found.quest_key.contains("surface_mining"));
    match found.marker.as_str() {
        "turn_in" if is_recover_rig => Some((
            format!(" [! Recover Rig{count_suffix}]"),
            Style::default()
                .fg(Color::LightRed)
                .add_modifier(Modifier::BOLD),
        )),
        "turn_in" => Some((
            format!(" [?{count_suffix}]"),
            Style::default()
                .fg(Color::Yellow)
                .add_modifier(Modifier::BOLD),
        )),
        "available" => Some((
            format!(" [!{count_suffix}]"),
            Style::default()
                .fg(Color::Yellow)
                .add_modifier(Modifier::BOLD),
        )),
        "in_progress" => Some((
            format!(" [?{count_suffix}]"),
            Style::default()
                .fg(Color::DarkGray)
                .add_modifier(Modifier::BOLD),
        )),
        "passenger" => Some((
            " [$]".to_owned(),
            Style::default()
                .fg(Color::Green)
                .add_modifier(Modifier::BOLD),
        )),
        "crew_hire" => Some((
            " [#]".to_owned(),
            Style::default()
                .fg(Color::Cyan)
                .add_modifier(Modifier::BOLD),
        )),
        _ => None,
    }
}

/// Parse a `"tacsim.quests"` panel keyframe defensively.
#[must_use]
pub fn parse_frame(data: &Value) -> QuestsSnapshot {
    let active = data
        .get("active")
        .and_then(Value::as_array)
        .map(|arr| {
            arr.iter()
                .filter_map(|item| {
                    let key = str_field(item, "key");
                    if key.is_empty() {
                        return None;
                    }
                    Some(ActiveQuest {
                        key,
                        title: str_field(item, "title"),
                        category: str_field(item, "category"),
                        introduction: str_field(item, "introduction"),
                        reward_summary: str_field(item, "reward_summary"),
                        giver_name: str_field(item, "giver_name"),
                        turn_in_name: str_field(item, "turn_in_name"),
                        turn_in_here: bool_field(item, "turn_in_here"),
                        allow_restart: bool_field(item, "allow_restart"),
                        ready_to_finish: bool_field(item, "ready_to_finish"),
                        next_step: str_field(item, "next_step"),
                        next_room_entry: str_field(item, "next_room_entry"),
                        next_room_name: str_field(item, "next_room_name"),
                        can_check_now: bool_field(item, "can_check_now"),
                        can_finish_now: bool_field(item, "can_finish_now"),
                        rig_out: None,
                        ship: Arc::default(),
                        check_cmd: str_field(item, "check_cmd"),
                        finish_cmd: str_field(item, "finish_cmd"),
                        abandon_cmd: str_field(item, "abandon_cmd"),
                        checkpoints: parse_checkpoints(item.get("checkpoints")),
                    })
                })
                .collect()
        })
        .unwrap_or_default();

    let available = data
        .get("available")
        .and_then(Value::as_array)
        .map(|arr| {
            arr.iter()
                .filter_map(|item| {
                    let key = str_field(item, "key");
                    if key.is_empty() {
                        return None;
                    }
                    Some(AvailableQuest {
                        key,
                        title: str_field(item, "title"),
                        category: str_field(item, "category"),
                        introduction: str_field(item, "introduction"),
                        reward_summary: str_field(item, "reward_summary"),
                        giver_name: str_field(item, "giver_name"),
                        turn_in_name: str_field(item, "turn_in_name"),
                        allow_restart: bool_field(item, "allow_restart"),
                        accept_cmd: str_field(item, "accept_cmd"),
                        decline_cmd: str_field(item, "decline_cmd"),
                        checkpoints: parse_checkpoints(item.get("checkpoints")),
                    })
                })
                .collect()
        })
        .unwrap_or_default();

    let completed = data
        .get("completed")
        .and_then(Value::as_array)
        .map(|arr| {
            arr.iter()
                .filter_map(|item| {
                    let key = str_field(item, "key");
                    if key.is_empty() {
                        return None;
                    }
                    Some(CompletedQuest {
                        key,
                        title: str_field(item, "title"),
                        category: str_field(item, "category"),
                        giver_name: str_field(item, "giver_name"),
                        turn_in_name: str_field(item, "turn_in_name"),
                        completion: str_field(item, "completion"),
                        reward_summary: str_field(item, "reward_summary"),
                    })
                })
                .collect()
        })
        .unwrap_or_default();

    QuestsSnapshot {
        room_name: str_field(data, "room_name"),
        room_markers: Vec::new(),
        active,
        ship: Arc::default(),
        available,
        completed,
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum QuestTab {
    #[default]
    Active,
    Available,
    Completed,
}

impl QuestTab {
    fn next(self) -> Self {
        match self {
            Self::Active => Self::Available,
            Self::Available => Self::Completed,
            Self::Completed => Self::Active,
        }
    }

    fn prev(self) -> Self {
        match self {
            Self::Active => Self::Completed,
            Self::Available => Self::Active,
            Self::Completed => Self::Available,
        }
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub enum QuestOverlayAction {
    None,
    Close,
    Prefill(String),
    Submit(String),
}

#[derive(Clone, Debug, Default)]
pub struct QuestOverlayState {
    pub open: bool,
    pub tab: QuestTab,
    pub selected: usize,
    pub tracked_key: Option<String>,
    /// The `abandon` or `decline` command that waits for its second press.
    twice: SecondPress<String, Instant>,
    /// The key that asked for a second press.
    key: HeldKey,
}

impl QuestOverlayState {
    pub fn open_for(&mut self, snap: &QuestsSnapshot) {
        self.open = true;
        self.twice.disarm();
        self.tab = if !snap.available.is_empty() && snap.active.is_empty() {
            QuestTab::Available
        } else if !snap.active.is_empty() {
            QuestTab::Active
        } else if !snap.available.is_empty() {
            QuestTab::Available
        } else {
            QuestTab::Completed
        };
        self.selected = match self.tab {
            QuestTab::Active => snap
                .active
                .iter()
                .position(|q| q.can_finish_now)
                .or_else(|| {
                    snap.active
                        .iter()
                        .position(|q| q.can_check_now || q.ready_to_finish)
                })
                .or_else(|| {
                    self.tracked_key
                        .as_deref()
                        .and_then(|tk| snap.active.iter().position(|q| q.key == tk))
                })
                .unwrap_or(0),
            QuestTab::Available => snap
                .available
                .iter()
                .position(|q| {
                    q.category.eq_ignore_ascii_case("guided")
                        || GUIDED_TOUR_KEYS.contains(&q.key.as_str())
                })
                .unwrap_or(0),
            QuestTab::Completed => 0,
        };
    }

    /// An act that ends something goes out on its second press. A key that is held down is none.
    fn ends(
        &mut self,
        command: String,
        twice: &mut SecondPress<String, Instant>,
        held: bool,
        now: Instant,
    ) -> QuestOverlayAction {
        if held {
            self.twice = std::mem::take(twice);
            return QuestOverlayAction::None;
        }
        if twice.is_second(&command, now) {
            return QuestOverlayAction::Submit(command);
        }
        self.key.press(now);
        self.twice.wait(command, now);
        QuestOverlayAction::None
    }

    /// Whether this act waits for its second press.
    fn asks(&self, command: &str) -> bool {
        self.twice.is_armed(&command.to_owned(), Instant::now())
    }

    /// The key is let go, for a test whose clock is its own.
    #[cfg(test)]
    pub fn let_go(&mut self) {
        self.key.let_go();
    }

    /// Open the quest dialog directly on a specific tab and list index (used by Command Palette).
    pub fn open_tab_index(&mut self, tab: QuestTab, index: usize) {
        self.open = true;
        self.twice.disarm();
        self.tab = tab;
        self.selected = index;
    }

    /// Open the quest dialog focused directly on the highest-priority quest offered by
    /// or turn-in ready at `npc_id` / `npc_name` (`turn_in` -> `available` -> `in_progress`).
    pub fn open_for_npc(&mut self, snap: &QuestsSnapshot, npc_id: &str, npc_name: &str) {
        self.open = true;
        self.twice.disarm();

        let prioritized = snap.prioritized_room_markers();
        let marker = prioritized.into_iter().find(|m| {
            (!npc_id.is_empty() && m.npc_id == npc_id)
                || (!npc_name.is_empty() && m.npc_name.eq_ignore_ascii_case(npc_name))
        });

        if let Some(m) = marker {
            if m.marker == "available" {
                if let Some(idx) = snap
                    .available
                    .iter()
                    .position(|q| !m.quest_key.is_empty() && q.key == m.quest_key)
                    .or_else(|| {
                        snap.available
                            .iter()
                            .position(|q| q.giver_name.eq_ignore_ascii_case(&m.npc_name))
                    })
                {
                    self.tab = QuestTab::Available;
                    self.selected = idx;
                    return;
                }
            } else if let Some(idx) = snap
                .active
                .iter()
                .position(|q| !m.quest_key.is_empty() && q.key == m.quest_key)
                .or_else(|| {
                    snap.active.iter().position(|q| {
                        q.turn_in_name.eq_ignore_ascii_case(&m.npc_name)
                            || q.giver_name.eq_ignore_ascii_case(&m.npc_name)
                    })
                })
            {
                self.tab = QuestTab::Active;
                self.selected = idx;
                return;
            }
        }

        if !npc_name.is_empty() {
            if let Some(idx) = snap.active.iter().position(|q| {
                (q.can_finish_now || q.ready_to_finish || q.can_check_now)
                    && (q.turn_in_name.eq_ignore_ascii_case(npc_name)
                        || q.giver_name.eq_ignore_ascii_case(npc_name))
            }) {
                self.tab = QuestTab::Active;
                self.selected = idx;
                return;
            }
            if let Some(idx) = snap
                .available
                .iter()
                .position(|q| q.giver_name.eq_ignore_ascii_case(npc_name))
            {
                self.tab = QuestTab::Available;
                self.selected = idx;
                return;
            }
            if let Some(idx) = snap.active.iter().position(|q| {
                q.turn_in_name.eq_ignore_ascii_case(npc_name)
                    || q.giver_name.eq_ignore_ascii_case(npc_name)
            }) {
                self.tab = QuestTab::Active;
                self.selected = idx;
                return;
            }
        }

        self.open_for(snap);
    }

    pub fn close(&mut self) {
        self.open = false;
        self.twice.disarm();
    }

    /// Ensure `tracked_key` points at an active quest, preferring the active Guided Tour
    /// quest whenever no manual selection is active (or after the tracked quest completes).
    pub fn sync_tracked_for(&mut self, snap: &QuestsSnapshot) {
        let still_active = self
            .tracked_key
            .as_deref()
            .is_some_and(|k| snap.active.iter().any(|q| q.key == k));
        if !still_active {
            self.tracked_key = snap.default_tracked_key().map(ToOwned::to_owned);
        }
    }

    /// Cycle the HUD-tracked active quest across `snap.active` in a single action.
    pub fn cycle_tracked(&mut self, snap: &QuestsSnapshot) -> Option<&str> {
        if snap.active.is_empty() {
            self.tracked_key = None;
            return None;
        }
        if snap.active.len() == 1 {
            self.tracked_key = Some(snap.active[0].key.clone());
            return self.tracked_key.as_deref();
        }
        let cur = self
            .tracked_key
            .as_deref()
            .and_then(|k| snap.active.iter().position(|q| q.key == k));
        let next_idx = cur.map_or(1, |i| (i + 1) % snap.active.len());
        self.tracked_key = Some(snap.active[next_idx].key.clone());
        self.tracked_key.as_deref()
    }

    pub fn tab_len(&self, snap: &QuestsSnapshot) -> usize {
        match self.tab {
            QuestTab::Active => snap.active.len(),
            QuestTab::Available => snap.available.len(),
            QuestTab::Completed => snap.completed.len(),
        }
    }

    pub fn clamp_selection(&mut self, snap: &QuestsSnapshot) {
        let len = self.tab_len(snap);
        if len == 0 {
            self.selected = 0;
        } else if self.selected >= len {
            self.selected = len - 1;
        }
    }

    pub fn handle_key(&mut self, key: Key, snap: &QuestsSnapshot) -> QuestOverlayAction {
        self.handle_key_with_port(key, snap, None)
    }

    pub fn handle_key_with_port(
        &mut self,
        key: Key,
        snap: &QuestsSnapshot,
        current_port: Option<&str>,
    ) -> QuestOverlayAction {
        self.handle_key_full(key, snap, current_port, None)
    }

    pub fn handle_key_full(
        &mut self,
        key: Key,
        snap: &QuestsSnapshot,
        current_port: Option<&str>,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> QuestOverlayAction {
        self.clamp_selection(snap);
        let now = Instant::now();
        // Every key but the second press of the same act drops what waits.
        let mut twice = std::mem::take(&mut self.twice);
        let ends = matches!(key, Key::Char('x' | 'd'));
        if !ends {
            self.key.let_go();
        }
        let held = ends && self.key.repeats(now);
        match key {
            Key::Esc | Key::Char('q') => {
                self.close();
                QuestOverlayAction::Close
            }
            Key::Tab | Key::Right => {
                self.tab = self.tab.next();
                self.selected = 0;
                QuestOverlayAction::None
            }
            Key::BackTab | Key::Left => {
                self.tab = self.tab.prev();
                self.selected = 0;
                QuestOverlayAction::None
            }
            Key::Up | Key::Char('k') => {
                self.selected = self.selected.saturating_sub(1);
                QuestOverlayAction::None
            }
            Key::Down | Key::Char('j') => {
                let len = self.tab_len(snap);
                if len > 0 && self.selected + 1 < len {
                    self.selected += 1;
                }
                QuestOverlayAction::None
            }
            Key::Char('a') | Key::Enter if self.tab == QuestTab::Available => {
                if let Some(offer) = snap.available.get(self.selected)
                    && !offer.accept_cmd.is_empty()
                {
                    let cmd = offer.accept_cmd.clone();
                    self.tracked_key = Some(offer.key.clone());
                    self.tab = QuestTab::Active;
                    self.selected = 0;
                    return QuestOverlayAction::Submit(cmd);
                }
                QuestOverlayAction::None
            }
            Key::Char('d') if self.tab == QuestTab::Available => {
                if let Some(offer) = snap.available.get(self.selected)
                    && !offer.allow_restart
                    && !offer.decline_cmd.is_empty()
                {
                    return self.ends(offer.decline_cmd.clone(), &mut twice, held, now);
                }
                QuestOverlayAction::None
            }
            Key::Enter | Key::Char('c') | Key::Char('f') if self.tab == QuestTab::Active => {
                if let Some(item) = snap.active.get(self.selected) {
                    let needs_rig_recovery = stowage
                        .and_then(|st| QuestsSnapshot::hold_readiness_line_for(item, st))
                        .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
                    if needs_rig_recovery {
                        self.close();
                        return QuestOverlayAction::Prefill(
                            recover_rig_command(item.rig_out).into(),
                        );
                    }
                    if item.can_finish_now && !item.finish_cmd.is_empty() {
                        return QuestOverlayAction::Submit(item.finish_cmd.clone());
                    }
                    if item.can_check_now && !item.check_cmd.is_empty() {
                        return QuestOverlayAction::Submit(item.check_cmd.clone());
                    }
                }
                QuestOverlayAction::None
            }
            Key::Char('t') if self.tab == QuestTab::Active => {
                if let Some(item) = snap.active.get(self.selected) {
                    self.tracked_key = Some(item.key.clone());
                }
                QuestOverlayAction::None
            }
            Key::Char('p') if self.tab == QuestTab::Active => {
                if let Some(item) = snap.active.get(self.selected)
                    && let Some(act) = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                        item,
                        stowage,
                        current_port,
                    )
                {
                    self.close();
                    return QuestOverlayAction::Prefill(act.command);
                }
                if snap.active.is_empty()
                    && current_port.is_some()
                    && let Some(dest) = snap.next_guided_offer_destination(current_port)
                {
                    self.close();
                    return QuestOverlayAction::Prefill(format!("+ship/plan {}", dest.port_id));
                }
                if snap.active.is_empty() && snap.guided_tour_progress().is_some_and(|t| t.all_done)
                {
                    self.close();
                    return QuestOverlayAction::Prefill("+market/jobs".into());
                }
                QuestOverlayAction::None
            }
            Key::Char('p') if self.tab == QuestTab::Completed => {
                if snap.guided_tour_progress().is_some_and(|t| t.all_done) {
                    self.close();
                    return QuestOverlayAction::Prefill("+market/jobs".into());
                }
                if snap.active.is_empty()
                    && current_port.is_some()
                    && let Some(dest) = snap.next_guided_offer_destination(current_port)
                {
                    self.close();
                    return QuestOverlayAction::Prefill(format!("+ship/plan {}", dest.port_id));
                }
                QuestOverlayAction::None
            }
            Key::Char('x') if self.tab == QuestTab::Active => {
                if let Some(item) = snap.active.get(self.selected)
                    && !item.abandon_cmd.is_empty()
                {
                    return self.ends(item.abandon_cmd.clone(), &mut twice, held, now);
                }
                QuestOverlayAction::None
            }
            _ => QuestOverlayAction::None,
        }
    }
}

/// The server's word on what the quest needs next. It is the first line of the rail and stands under
/// the title in the dialog, because a pane too low for the whole quest cuts the last lines.
fn next_step_line(q: &ActiveQuest) -> Option<Line<'static>> {
    (!q.next_step.is_empty()).then(|| {
        Line::from(vec![
            Span::styled("Next: ", Style::default().fg(Color::Cyan)),
            Span::raw(q.next_step.clone()),
        ])
    })
}

/// Build compact tracker lines for the Scene screen right rail.
#[must_use]
pub fn render_quest_tracker_lines(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
) -> Vec<Line<'static>> {
    render_quest_tracker_lines_with_route(snap, tracked_key, None)
}

/// Build compact tracker lines for the Scene screen right rail, including the
/// Guided Tour progress bar, next-hop station route breadcrumb, and
/// contextual F11 action cue.
#[must_use]
pub fn render_quest_tracker_lines_with_route(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
    route_hop: Option<&QuestExitBreadcrumb>,
) -> Vec<Line<'static>> {
    render_quest_tracker_lines_with_route_and_stowage(snap, tracked_key, route_hop, None)
}

/// Build compact tracker lines for the Scene screen right rail, including live
/// ship hold & Step 2 refit readiness telemetry alongside route breadcrumbs.
#[must_use]
pub fn render_quest_tracker_lines_with_route_and_stowage(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
    route_hop: Option<&QuestExitBreadcrumb>,
    stowage: Option<&QuestStowageTelemetry>,
) -> Vec<Line<'static>> {
    render_quest_tracker_lines_full(snap, tracked_key, route_hop, stowage, None)
}

/// Build compact tracker lines for the Scene screen right rail, including live
/// ship hold readiness, secondary room turn-in alerts, guided offer priority,
/// and off-port sail hints for between-steps Guided Tour offers.
#[must_use]
pub fn render_quest_tracker_lines_full(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
    route_hop: Option<&QuestExitBreadcrumb>,
    stowage: Option<&QuestStowageTelemetry>,
    current_port: Option<&str>,
) -> Vec<Line<'static>> {
    let mut lines = Vec::new();
    let tour = snap.guided_tour_progress();
    let tracked = snap.ordered_active(tracked_key).into_iter().next();

    if let Some(q) = tracked {
        lines.extend(next_step_line(q));
        let step_badge = guided_step_badge(&q.key);
        let hold_info = stowage.and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st));
        let needs_rig_recovery = hold_info
            .as_ref()
            .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
        let done = q.checkpoints.iter().filter(|c| c.checked).count();
        let (sym, sym_col) = if needs_rig_recovery {
            ("[!]", Color::LightRed)
        } else if q.can_finish_now || q.ready_to_finish {
            ("[?]", Color::Yellow)
        } else {
            ("[*]", Color::Yellow)
        };
        let multi_tag = if snap.active.len() > 1 {
            let pos = snap
                .active
                .iter()
                .position(|item| item.key == q.key)
                .unwrap_or(0);
            format!(" [{}/{}]", pos + 1, snap.active.len())
        } else {
            String::new()
        };
        lines.push(Line::from(vec![
            Span::styled(
                format!("{sym} "),
                Style::default().fg(sym_col).add_modifier(Modifier::BOLD),
            ),
            Span::styled(
                q.title.clone(),
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            ),
            Span::styled(
                format!(" ({done}/{}){step_badge}{multi_tag}", q.checkpoints.len()),
                Style::default().add_modifier(Modifier::DIM),
            ),
        ]));
        // A side quest does not wear the count of the tour.
        if let Some(ref t) = tour
            && !step_badge.is_empty()
        {
            lines.push(Line::from(Span::styled(
                format!("Tour {} {}/{}", t.progress_bar(), t.completed, t.total),
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            )));
        }
        for cp in &q.checkpoints {
            let live_badge = stowage.and_then(|st| QuestsSnapshot::checkpoint_live_badge(cp, st));
            let (mark, style) = if cp.checked {
                ("[x] ", Style::default().fg(Color::Green))
            } else if cp.live_ready || live_badge.as_ref().is_some_and(|(_, _, ready)| *ready) {
                ("[*] ", Style::default().fg(Color::Yellow))
            } else {
                ("[ ] ", Style::default())
            };
            let mut spans = vec![
                Span::styled(mark, style),
                Span::styled(cp.title.clone(), style),
            ];
            if let Some((badge, col, _)) = live_badge {
                spans.push(Span::styled(
                    format!(" {badge}"),
                    Style::default().fg(col).add_modifier(Modifier::BOLD),
                ));
            }
            lines.push(Line::from(spans));
        }
        if let Some((hold_txt, hold_ready)) = hold_info {
            let style = hold_readiness_style(&hold_txt, hold_ready);
            lines.push(Line::from(Span::styled(hold_txt, style)));
        }
        if let Some(st) = stowage
            && let Some((pf_txt, _)) =
                QuestsSnapshot::preflight_readiness_line_for_port(q, st, current_port)
        {
            lines.push(Line::styled(pf_txt.clone(), departure_style(&pf_txt)));
        }
        if ((!q.can_finish_now && !q.ready_to_finish) || needs_rig_recovery)
            && let Some(mine) = snap
                .tracked_only(tracked_key)
                .and_then(|s| s.surface_mining_status(Some(q.key.as_str())))
            && (!mine.mine_done || needs_rig_recovery)
        {
            lines.push(Line::from(Span::styled(
                mine.prep_hint_line(),
                Style::default().fg(Color::Cyan),
            )));
        }
        if ((!q.can_finish_now && !q.can_check_now) || needs_rig_recovery)
            && let Some(hop) = route_hop
        {
            let route_text = if hop.next_exit_command == "+ship/board" {
                "+ship/board (Board Ship)".to_string()
            } else if hop.next_exit_command == "+ship/leave" {
                "+ship/leave (Cycle Ashore)".to_string()
            } else if hop.next_exit_command == "+tv/bay in" || hop.next_exit_command == "+tv/bay" {
                format!("{} (Vehicle Bay)", hop.next_exit_command)
            } else {
                format!("-> {} ({})", hop.next_room_name, hop.rooms_away())
            };
            let route_col = if needs_rig_recovery {
                Color::LightRed
            } else {
                Color::Yellow
            };
            lines.push(Line::from(vec![
                Span::styled(
                    "Route: ",
                    Style::default().fg(route_col).add_modifier(Modifier::BOLD),
                ),
                Span::styled(route_text, Style::default().fg(route_col)),
            ]));
        }
        let other_ready_here: Vec<&ActiveQuest> = snap
            .active
            .iter()
            .filter(|item| {
                item.key != q.key
                    && item.can_finish_now
                    && !stowage
                        .and_then(|st| QuestsSnapshot::hold_readiness_line_for(item, st))
                        .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
            })
            .collect();
        if !other_ready_here.is_empty() {
            let ready_txt = if other_ready_here.len() == 1 {
                format!("[?] Ready here: {} (F11)", other_ready_here[0].title)
            } else {
                format!("[?] {} ready to turn in here (F11)", other_ready_here.len())
            };
            lines.push(Line::from(Span::styled(
                ready_txt,
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD),
            )));
        }
        if !snap.available.is_empty() {
            let offer_txt = if snap.available.len() == 1 {
                "[!] 1 offer here (F11 -> a)".to_string()
            } else {
                format!("[!] {} offers here (F11 -> a)", snap.available.len())
            };
            lines.push(Line::from(Span::styled(
                offer_txt,
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            )));
        }
        let pad = snap.pad_step(tracked_key);
        let hint_line = if let Some(command) = pad.as_ref().and_then(|it| it.command.as_ref()) {
            Line::from(Span::styled(
                format!("F11 -> p: {command}"),
                Style::default().fg(Color::Cyan),
            ))
        } else if needs_rig_recovery && pad.is_none() {
            Line::from(Span::styled(
                format!(
                    "F11 -> p: {} [RECOVER RIG FIRST]",
                    recover_rig_command(q.rig_out)
                ),
                Style::default()
                    .fg(Color::LightRed)
                    .add_modifier(Modifier::BOLD),
            ))
        } else if q.can_finish_now {
            Line::from(Span::styled(
                "F11 -> Enter: Complete [?]",
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD),
            ))
        } else if q.can_check_now {
            Line::from(Span::styled(
                "F11 -> Enter: Verify Step",
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            ))
        } else if let Some(sug) =
            QuestsSnapshot::suggested_action_for_with_stowage_and_port(q, stowage, current_port)
        {
            Line::from(Span::styled(
                format!("F11 -> p: {}", sug.command),
                Style::default().fg(Color::Cyan),
            ))
        } else {
            Line::from(Span::styled(
                "F11 or /quests for dialog",
                Style::default().add_modifier(Modifier::DIM),
            ))
        };
        lines.push(hint_line);
    } else if let Some(offer) = snap.prioritized_available_offer() {
        if let Some(ref t) = tour {
            lines.push(Line::from(Span::styled(
                format!("Tour {} {}/{}", t.progress_bar(), t.completed, t.total),
                Style::default().fg(Color::Yellow),
            )));
        }
        lines.push(Line::from(vec![
            Span::styled(
                "[!] ",
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            ),
            Span::styled(offer.giver_name.clone(), Style::default().fg(Color::Yellow)),
        ]));
        let step_badge = guided_step_badge(&offer.key);
        let offer_title = if snap.available.len() > 1 {
            format!(
                "{} (+{} more){step_badge}",
                offer.title,
                snap.available.len() - 1
            )
        } else {
            format!("{}{step_badge}", offer.title)
        };
        lines.push(Line::from(offer_title));
        lines.push(Line::from(Span::styled(
            "F11 -> a: Accept Quest",
            Style::default()
                .fg(Color::Yellow)
                .add_modifier(Modifier::BOLD),
        )));
    } else if let Some(next) = snap.next_guided_offer() {
        if let Some(ref t) = tour {
            lines.push(Line::from(Span::styled(
                format!("Tour {} {}/{}", t.progress_bar(), t.completed, t.total),
                Style::default().fg(Color::Yellow),
            )));
        }
        lines.push(Line::from(vec![
            Span::styled(
                "[!] ",
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            ),
            Span::styled(
                format!("Next ({}): {}", tour_step(next.step), next.short_label),
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            ),
        ]));
        lines.push(Line::from(vec![
            Span::styled("Speak: ", Style::default().fg(Color::Cyan)),
            Span::raw(format!("{} ({})", next.giver_label, next.giver_room_name)),
        ]));
        if let Some(hop) = route_hop {
            let route_text = if hop.next_exit_command == "+ship/board" {
                "+ship/board (Board Ship)".to_string()
            } else if hop.next_exit_command == "+ship/leave" {
                "+ship/leave (Cycle Ashore)".to_string()
            } else {
                format!("-> {} ({})", hop.next_room_name, hop.rooms_away())
            };
            lines.push(Line::from(vec![
                Span::styled(
                    "Route: ",
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                ),
                Span::styled(route_text, Style::default().fg(Color::Yellow)),
            ]));
        }
        if current_port.is_some()
            && let Some(dest) = snap.next_guided_offer_destination(current_port)
        {
            if let Some(st) = stowage
                && let Some((pf_line, _)) = snap.next_guided_offer_preflight_line(st, current_port)
            {
                lines.push(Line::styled(pf_line.clone(), departure_style(&pf_line)));
            }
            lines.push(Line::from(vec![
                Span::styled(
                    "Sail: ",
                    Style::default()
                        .fg(Color::Cyan)
                        .add_modifier(Modifier::BOLD),
                ),
                Span::styled(
                    format!("+ship/plan {} ({})", dest.port_id, dest.port_label),
                    Style::default().fg(Color::Cyan),
                ),
            ]));
        }
    } else if let Some(t) = tour
        && t.all_done
    {
        lines.push(Line::from(Span::styled(
            format!("[*] Corridor Captain ({}/{})", t.completed, t.total),
            Style::default()
                .fg(Color::Green)
                .add_modifier(Modifier::BOLD),
        )));
        lines.push(Line::from(Span::styled(
            "Guided Tour Complete",
            Style::default().fg(Color::Green),
        )));
        lines.push(Line::from(Span::styled(
            "Jobs: +market/jobs",
            Style::default().fg(Color::Cyan),
        )));
    }
    lines
}

/// Build golden Guided Quests summary lines for the TUI Character Sheet screen (`2 sheet`).
#[must_use]
pub fn render_quest_sheet_lines(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
) -> Vec<Line<'static>> {
    render_quest_sheet_lines_with_stowage(snap, tracked_key, None)
}

/// Asserts that `buf` shows the badge of a ship that the server lets go.
#[cfg(test)]
pub(super) fn assert_ready_to_leave(buf: &ratatui::buffer::Buffer) {
    let text: String = buf.content.iter().map(|cell| cell.symbol()).collect();
    assert!(
        text.contains("[READY TO LEAVE]"),
        "no ship can leave:\n{text}"
    );
}

/// The departure check of a voyage to `dest`, and whether nothing is known to be missing. `cargo_gap` names the
/// quest cargo that is still short, and is empty when there is none.
fn departure_check(
    stowage: &QuestStowageTelemetry,
    cargo_gap: &str,
    dest: &QuestDestinationHint,
    restock: Option<QuestTradeNeed>,
) -> (String, bool) {
    let passage = stowage.passages.to(&dest.port_id);
    let desk = restock
        .map(|r| format!("Restock {} at {}", r.commodity_slug, r.room_name))
        .unwrap_or_default();
    let stocked = cargo_gap.is_empty() && stowage.has_for(&passage) == (true, true);
    let line = departure_line(
        &passage,
        stowage.aboard(),
        cargo_gap,
        &dest.port_label,
        &desk,
    );
    (line, stocked)
}

fn hold_readiness_style(hold_txt: &str, ready: bool) -> Style {
    if ready {
        Style::default()
            .fg(Color::Green)
            .add_modifier(Modifier::BOLD)
    } else if hold_txt.starts_with("[RECOVER RIG FIRST]") {
        Style::default()
            .fg(Color::LightRed)
            .add_modifier(Modifier::BOLD)
    } else {
        Style::default().fg(Color::Yellow)
    }
}

/// Build golden Guided Quests summary lines for the TUI Character Sheet screen (`2 sheet`),
/// including live ship hold / Step 2 refit / cross-port pre-flight readiness and the
/// post-graduation `Corridor Captain` Jobs Board pointer.
#[must_use]
pub fn render_quest_sheet_lines_with_stowage(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
    stowage: Option<&QuestStowageTelemetry>,
) -> Vec<Line<'static>> {
    render_quest_sheet_lines_full(snap, tracked_key, stowage, None)
}

/// Full Character Sheet Guided Quests renderer with live stowage telemetry and current port
/// awareness (surfacing an off-port `Sail: +ship/plan <port>` cue between guided steps).
#[must_use]
pub fn render_quest_sheet_lines_full(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
    stowage: Option<&QuestStowageTelemetry>,
    current_port: Option<&str>,
) -> Vec<Line<'static>> {
    if snap.active.is_empty() && snap.available.is_empty() && snap.completed.is_empty() {
        return Vec::new();
    }
    let header = if let Some(tour) = snap.guided_tour_progress() {
        if tour.all_done {
            format!(
                "Guided Quests  —  Corridor Captain {} {}/{}",
                tour.progress_bar(),
                tour.completed,
                tour.total
            )
        } else {
            format!(
                "Guided Quests  —  Tour {} {}/{}",
                tour.progress_bar(),
                tour.completed,
                tour.total
            )
        }
    } else {
        "Guided Quests".to_string()
    };
    let mut lines: Vec<Line<'static>> = vec![
        Line::from(""),
        Line::from(Span::styled(
            header,
            Style::default()
                .fg(Color::Yellow)
                .add_modifier(Modifier::BOLD),
        )),
    ];
    if let Some(mut roadmap_line) = snap.render_guided_tour_roadmap_line_with_stowage(stowage) {
        roadmap_line.spans.insert(0, Span::raw("  "));
        lines.push(roadmap_line);
    }
    if let Some(q) = snap.ordered_active(tracked_key).into_iter().next() {
        let done = q.checkpoints.iter().filter(|c| c.checked).count();
        let step_badge = guided_step_badge(&q.key);
        let hold_info = stowage.and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st));
        let recover_rig_first = hold_info
            .as_ref()
            .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
        let ready = if recover_rig_first {
            " [RECOVER RIG FIRST]"
        } else if q.ready_to_finish || q.can_finish_now {
            " [READY]"
        } else {
            ""
        };
        let title_col = if recover_rig_first {
            Color::LightRed
        } else {
            Color::Yellow
        };
        lines.push(Line::from(vec![
            Span::styled("  Active: ", Style::default().fg(Color::Cyan)),
            Span::styled(
                format!(
                    "{}{step_badge} ({done}/{}){ready}",
                    q.title,
                    q.checkpoints.len()
                ),
                Style::default().fg(title_col).add_modifier(Modifier::BOLD),
            ),
        ]));
        if !q.next_step.is_empty() {
            lines.push(Line::from(vec![
                Span::styled("  Next: ", Style::default().fg(Color::Cyan)),
                Span::raw(q.next_step.clone()),
            ]));
        }
        if let Some((hold_txt, hold_ready)) = hold_info {
            let style = hold_readiness_style(&hold_txt, hold_ready);
            lines.push(Line::from(Span::styled(format!("  {hold_txt}"), style)));
        }
        if !recover_rig_first
            && let Some(st) = stowage
            && let Some((pf_txt, _)) =
                QuestsSnapshot::preflight_readiness_line_for_port(q, st, current_port)
        {
            lines.push(Line::from(Span::styled(
                format!("  {pf_txt}"),
                departure_style(&pf_txt),
            )));
        }
        if let Some(st) = stowage {
            let cargo_t = st.cargo_kg.max(0) as f64 / 1000.0;
            let tank_t = st.propellant_kg.max(0) / 1000;
            let prov_d = st.provisions_days.max(0);
            lines.push(Line::from(Span::styled(
                format!(
                    "  Ship Hold: {cargo_t:.1}t cargo | {tank_t}t propellant | {prov_d}d provisions"
                ),
                Style::default().fg(Color::DarkGray),
            )));
        }
        if recover_rig_first {
            lines.push(Line::from(vec![
                Span::styled(
                    "  Next Cmd: ",
                    Style::default()
                        .fg(Color::LightRed)
                        .add_modifier(Modifier::BOLD),
                ),
                Span::styled(
                    format!(
                        "Recover Rig ({}) [F11 -> p]",
                        recover_rig_command(q.rig_out)
                    ),
                    Style::default()
                        .fg(Color::LightRed)
                        .add_modifier(Modifier::BOLD),
                ),
            ]));
        } else if q.can_finish_now {
            lines.push(Line::from(Span::styled(
                "  [?] Ready to turn in here (F11 -> Enter)",
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD),
            )));
        } else if let Some(suggested) =
            QuestsSnapshot::suggested_action_for_with_stowage_and_port(q, stowage, current_port)
        {
            let cmd = suggested.command.trim();
            let action_label = if suggested.label.contains(cmd) {
                suggested.label
            } else {
                format!("{} ({cmd})", suggested.label)
            };
            lines.push(Line::from(vec![
                Span::styled("  Next Cmd: ", Style::default().fg(Color::Cyan)),
                Span::styled(
                    format!("{action_label} [F11 -> p]"),
                    Style::default().fg(Color::LightCyan),
                ),
            ]));
        }
        let other_ready_here: Vec<&ActiveQuest> = snap
            .active
            .iter()
            .filter(|item| {
                item.key != q.key
                    && item.can_finish_now
                    && !stowage
                        .and_then(|st| QuestsSnapshot::hold_readiness_line_for(item, st))
                        .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
            })
            .collect();
        if !other_ready_here.is_empty() {
            let ready_txt = if other_ready_here.len() == 1 {
                format!("  [?] Ready here: {} (F11)", other_ready_here[0].title)
            } else {
                format!(
                    "  [?] {} ready to turn in here (F11)",
                    other_ready_here.len()
                )
            };
            lines.push(Line::from(Span::styled(
                ready_txt,
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD),
            )));
        }
        if !snap.available.is_empty() {
            let offer_txt = if snap.available.len() == 1 {
                "  [!] 1 offer here (F11 -> a)".to_string()
            } else {
                format!("  [!] {} offers here (F11 -> a)", snap.available.len())
            };
            lines.push(Line::from(Span::styled(
                offer_txt,
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            )));
        }
    } else if let Some(offer) = snap.prioritized_available_offer() {
        let extra = if snap.available.len() > 1 {
            format!(" (+{} more)", snap.available.len() - 1)
        } else {
            String::new()
        };
        let step_badge = guided_step_badge(&offer.key);
        lines.push(Line::from(vec![
            Span::styled(
                "  Available: [!] ",
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            ),
            Span::raw(format!(
                "{} ({}){extra}{step_badge}",
                offer.title, offer.giver_name
            )),
        ]));
    } else if let Some(next) = snap.next_guided_offer() {
        lines.push(Line::from(vec![
            Span::styled(
                format!("  Next Guided ({}): ", tour_step(next.step)),
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            ),
            Span::raw(format!(
                "{} — speak with {} ({})",
                next.short_label, next.giver_label, next.giver_room_name
            )),
        ]));
        if let Some(dest) = snap.next_guided_offer_destination(current_port) {
            if let Some(st) = stowage
                && let Some((pf_line, _)) = snap.next_guided_offer_preflight_line(st, current_port)
            {
                lines.push(Line::from(Span::styled(
                    format!("  {pf_line}"),
                    departure_style(&pf_line),
                )));
            }
            lines.push(Line::from(vec![
                Span::styled("  Sail: ", Style::default().fg(Color::Cyan)),
                Span::styled(
                    format!(
                        "+ship/plan {} ({}) [F11 -> p]",
                        dest.port_id, dest.port_label
                    ),
                    Style::default().fg(Color::LightCyan),
                ),
            ]));
        }
    } else if let Some(tour) = snap.guided_tour_progress()
        && tour.all_done
    {
        lines.push(Line::from(vec![
            Span::styled(
                format!(
                    "  Guided Tour Complete ({}/{}) — ",
                    tour.completed, tour.total
                ),
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD),
            ),
            Span::styled("Jobs Board: +market/jobs", Style::default().fg(Color::Cyan)),
        ]));
    }
    lines.push(Line::from(vec![
        Span::styled("  Completed: ", Style::default().fg(Color::Green)),
        Span::raw(format!("{}  |  ", snap.completed.len())),
        Span::styled(
            "F11 or /quests for Quest Log",
            Style::default().add_modifier(Modifier::DIM),
        ),
    ]));
    lines
}

/// Paint the centered Quest Dialog & Journal overlay.
pub fn render_quest_overlay(
    f: &mut Frame<'_>,
    area: Rect,
    state: &QuestOverlayState,
    snap: &QuestsSnapshot,
) {
    render_quest_overlay_with_stowage(f, area, state, snap, None);
}

pub(crate) fn guided_step_badge(key: &str) -> String {
    GUIDED_TOUR_KEYS
        .iter()
        .position(|&k| k == key)
        .map(|i| format!(" [Step {}]", tour_step(i + 1)))
        .unwrap_or_default()
}

pub(crate) fn is_guided_quest(key: &str, category: &str) -> bool {
    category.eq_ignore_ascii_case("guided") || GUIDED_TOUR_KEYS.contains(&key)
}

/// Composite ordering key for room NPC quest markers:
/// `(urgency_rank, guided_rank, guided_step_index)` so Guided Captain's Tour markers
/// win equal-urgency tie-breaks ahead of optional side quests.
pub(crate) fn marker_sort_key(m: &QuestMarker) -> (u8, u8, usize) {
    let urgency = marker_priority(&m.marker);
    let guided = if is_guided_quest(&m.quest_key, &m.category) {
        0_u8
    } else {
        1_u8
    };
    let step_idx = GUIDED_TOUR_KEYS
        .iter()
        .position(|&k| k == m.quest_key)
        .unwrap_or(usize::MAX);
    (urgency, guided, step_idx)
}

/// Paint the centered Quest Dialog & Journal overlay with live ship stowage & refit hold telemetry.
pub fn render_quest_overlay_with_stowage(
    f: &mut Frame<'_>,
    area: Rect,
    state: &QuestOverlayState,
    snap: &QuestsSnapshot,
    stowage: Option<&QuestStowageTelemetry>,
) {
    render_quest_overlay_full(f, area, state, snap, stowage, None);
}

/// Paint the centered Quest Dialog & Journal overlay with live ship stowage, refit hold telemetry,
/// and current corridor port context for between-steps off-port Sail shortcuts.
pub fn render_quest_overlay_full(
    f: &mut Frame<'_>,
    area: Rect,
    state: &QuestOverlayState,
    snap: &QuestsSnapshot,
    stowage: Option<&QuestStowageTelemetry>,
    current_port: Option<&str>,
) {
    // The longest line of keys has 102 columns.
    let w = area.width.saturating_sub(6).min(104);
    let h = area.height.saturating_sub(4).min(28);
    if w < 30 || h < 10 {
        return;
    }
    let popup = Rect {
        x: area.x + (area.width.saturating_sub(w)) / 2,
        y: area.y + (area.height.saturating_sub(h)) / 2,
        width: w,
        height: h,
    };
    f.render_widget(Clear, popup);

    let title = format!(
        " Quests — Active({}) | Available Here({}) | Completed({}) [Tab/Arrows/Esc] ",
        snap.active.len(),
        snap.available.len(),
        snap.completed.len()
    );
    let outer = Block::default()
        .title(title)
        .borders(Borders::ALL)
        .border_style(Style::default().fg(Color::Yellow));
    let inner = outer.inner(popup);
    f.render_widget(outer, popup);

    let chunks = Layout::default()
        .direction(Direction::Vertical)
        .constraints([
            Constraint::Length(1),
            Constraint::Min(5),
            Constraint::Length(1),
        ])
        .split(inner);

    // Tab bar
    let tab_span = |label: String, active: bool| {
        if active {
            Span::styled(
                format!(" [{label}] "),
                Style::default()
                    .fg(Color::Black)
                    .bg(Color::Yellow)
                    .add_modifier(Modifier::BOLD),
            )
        } else {
            Span::styled(
                format!("  {label}  "),
                Style::default().add_modifier(Modifier::DIM),
            )
        }
    };
    let mut tab_spans = vec![
        tab_span(
            format!("Active ({})", snap.active.len()),
            state.tab == QuestTab::Active,
        ),
        tab_span(
            format!("Available Here ({})", snap.available.len()),
            state.tab == QuestTab::Available,
        ),
        tab_span(
            format!("Completed ({})", snap.completed.len()),
            state.tab == QuestTab::Completed,
        ),
    ];
    if let Some(tour) = snap.guided_tour_progress() {
        let label = if tour.all_done {
            format!(
                "  Corridor Captain {} {}/{}",
                tour.progress_bar(),
                tour.completed,
                tour.total
            )
        } else {
            format!(
                "  Tour {} {}/{}",
                tour.progress_bar(),
                tour.completed,
                tour.total
            )
        };
        tab_spans.push(Span::styled(
            label,
            Style::default()
                .fg(if tour.all_done {
                    Color::Green
                } else {
                    Color::Yellow
                })
                .add_modifier(Modifier::BOLD),
        ));
    }
    f.render_widget(Paragraph::new(Line::from(tab_spans)), chunks[0]);

    let body_area = if let Some(roadmap_line) =
        snap.render_guided_tour_roadmap_line_with_stowage(stowage)
        && chunks[1].height >= 9
    {
        let body_chunks = Layout::default()
            .direction(Direction::Vertical)
            .constraints([Constraint::Length(2), Constraint::Min(5)])
            .split(chunks[1]);
        f.render_widget(
            Paragraph::new(roadmap_line).wrap(Wrap { trim: true }),
            body_chunks[0],
        );
        body_chunks[1]
    } else {
        chunks[1]
    };

    let cols = Layout::default()
        .direction(Direction::Horizontal)
        .constraints([Constraint::Percentage(36), Constraint::Percentage(64)])
        .split(body_area);

    // Left list
    let mut list_lines: Vec<Line<'static>> = Vec::new();
    match state.tab {
        QuestTab::Active => {
            if snap.active.is_empty() {
                list_lines.push(Line::from(Span::styled(
                    "No active quests.",
                    Style::default().add_modifier(Modifier::DIM),
                )));
            }
            for (idx, q) in snap.active.iter().enumerate() {
                let selected = idx == state.selected;
                let needs_rig_recovery = stowage
                    .and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st))
                    .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
                let badge = if needs_rig_recovery {
                    "[!]"
                } else if q.can_finish_now || q.ready_to_finish {
                    "[?]"
                } else {
                    "[ ]"
                };
                let star = if state.tracked_key.as_deref() == Some(q.key.as_str()) {
                    "*"
                } else {
                    " "
                };
                let step_tag = guided_step_badge(&q.key);
                let style = if selected {
                    Style::default()
                        .fg(Color::Black)
                        .bg(if needs_rig_recovery {
                            Color::LightRed
                        } else if q.can_finish_now {
                            Color::Green
                        } else {
                            Color::Yellow
                        })
                        .add_modifier(Modifier::BOLD)
                } else if needs_rig_recovery {
                    Style::default()
                        .fg(Color::LightRed)
                        .add_modifier(Modifier::BOLD)
                } else if q.can_finish_now {
                    Style::default()
                        .fg(Color::Green)
                        .add_modifier(Modifier::BOLD)
                } else {
                    Style::default().fg(Color::White)
                };
                list_lines.push(Line::from(Span::styled(
                    format!("{star}{badge} {}{step_tag}", q.title),
                    style,
                )));
            }
        }
        QuestTab::Available => {
            if snap.available.is_empty() {
                list_lines.push(Line::from(Span::styled(
                    "No quests offered here.",
                    Style::default().add_modifier(Modifier::DIM),
                )));
            }
            for (idx, q) in snap.available.iter().enumerate() {
                let selected = idx == state.selected;
                let step_tag = guided_step_badge(&q.key);
                let style = if selected {
                    Style::default()
                        .fg(Color::Black)
                        .bg(Color::Yellow)
                        .add_modifier(Modifier::BOLD)
                } else {
                    Style::default().fg(Color::Yellow)
                };
                list_lines.push(Line::from(Span::styled(
                    format!(" [!] {}{step_tag}", q.title),
                    style,
                )));
            }
        }
        QuestTab::Completed => {
            if snap.completed.is_empty() {
                list_lines.push(Line::from(Span::styled(
                    "No completed quests yet.",
                    Style::default().add_modifier(Modifier::DIM),
                )));
            }
            for (idx, q) in snap.completed.iter().enumerate() {
                let selected = idx == state.selected;
                let step_tag = guided_step_badge(&q.key);
                let style = if selected {
                    Style::default()
                        .fg(Color::Black)
                        .bg(Color::Green)
                        .add_modifier(Modifier::BOLD)
                } else {
                    Style::default().fg(Color::Green)
                };
                list_lines.push(Line::from(Span::styled(
                    format!(" [x] {}{step_tag}", q.title),
                    style,
                )));
            }
        }
    }
    f.render_widget(
        Paragraph::new(list_lines)
            .block(Block::default().borders(Borders::RIGHT))
            .wrap(Wrap { trim: true }),
        cols[0],
    );

    // Right detail / dialog pane
    let mut detail_lines: Vec<Line<'static>> = Vec::new();
    match state.tab {
        QuestTab::Active => {
            if let Some(q) = snap.active.get(state.selected) {
                let step_tag = guided_step_badge(&q.key);
                let hold_info =
                    stowage.and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st));
                let needs_rig_recovery = hold_info
                    .as_ref()
                    .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
                detail_lines.push(Line::from(Span::styled(
                    format!("{}{step_tag}", q.title),
                    Style::default()
                        .fg(if needs_rig_recovery {
                            Color::LightRed
                        } else {
                            Color::Yellow
                        })
                        .add_modifier(Modifier::BOLD),
                )));
                if needs_rig_recovery {
                    detail_lines.push(Line::from(Span::styled(
                        format!(
                            "[!] Recover Rig First — run {} before turning in [Enter/p]",
                            recover_rig_command(q.rig_out)
                        ),
                        Style::default()
                            .fg(Color::LightRed)
                            .add_modifier(Modifier::BOLD),
                    )));
                } else if q.can_finish_now {
                    detail_lines.push(Line::from(Span::styled(
                        "[?] Ready to complete here (Enter/c/f)",
                        Style::default()
                            .fg(Color::Green)
                            .add_modifier(Modifier::BOLD),
                    )));
                }
                detail_lines.push(Line::from(Span::styled(
                    format!("Giver: {}  |  Turn in: {}", q.giver_name, q.turn_in_name),
                    Style::default().fg(Color::Cyan),
                )));
                detail_lines.push(next_step_line(q).unwrap_or_default());
                detail_lines.push(Line::from(q.introduction.clone()));
                detail_lines.push(Line::from(""));
                detail_lines.push(Line::from(Span::styled(
                    "Objectives:",
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                )));
                for cp in &q.checkpoints {
                    let live_badge =
                        stowage.and_then(|st| QuestsSnapshot::checkpoint_live_badge(cp, st));
                    let (mark, style) = if cp.checked {
                        ("[x] ", Style::default().fg(Color::Green))
                    } else if cp.live_ready
                        || live_badge.as_ref().is_some_and(|(_, _, ready)| *ready)
                    {
                        ("[*] ", Style::default().fg(Color::Yellow))
                    } else {
                        ("[ ] ", Style::default())
                    };
                    let mut spans = vec![
                        Span::styled(mark, style),
                        Span::styled(cp.title.clone(), style),
                    ];
                    if let Some((badge, col, _)) = live_badge {
                        spans.push(Span::styled(
                            format!(" {badge}"),
                            Style::default().fg(col).add_modifier(Modifier::BOLD),
                        ));
                    }
                    detail_lines.push(Line::from(spans));
                    if let Some(done_text) = &cp.detail_text {
                        detail_lines.push(Line::from(Span::styled(
                            format!("    {done_text}"),
                            Style::default().fg(Color::Green),
                        )));
                    } else {
                        detail_lines.push(Line::from(Span::styled(
                            format!("    ({}) {}", cp.room_name, cp.instructions),
                            Style::default().add_modifier(Modifier::DIM),
                        )));
                    }
                }
                detail_lines.push(Line::from(""));
                detail_lines.push(Line::from(vec![
                    Span::styled(
                        "Reward: ",
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    ),
                    Span::raw(q.reward_summary.clone()),
                ]));
                if q.allow_restart {
                    detail_lines.push(Line::from(Span::styled(
                        "Optional · Restartable (abandon & restart any time without penalty)",
                        Style::default().add_modifier(Modifier::DIM),
                    )));
                }
                if let Some(act) = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                    q,
                    stowage,
                    current_port,
                ) {
                    detail_lines.push(Line::from(vec![
                        Span::styled(
                            "Suggested [p]: ",
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD),
                        ),
                        Span::styled(act.command, Style::default().fg(Color::Green)),
                        Span::styled(
                            format!("  ({})", act.label),
                            Style::default().add_modifier(Modifier::DIM),
                        ),
                    ]));
                }
                if let Some((hold_line, ready)) = hold_info {
                    let style =
                        hold_readiness_style(&hold_line, ready).add_modifier(Modifier::BOLD);
                    detail_lines.push(Line::from(Span::styled(hold_line, style)));
                }
                if !needs_rig_recovery
                    && let Some(st) = stowage
                    && let Some((pf_line, _)) =
                        QuestsSnapshot::preflight_readiness_line_for_port(q, st, current_port)
                {
                    detail_lines.push(Line::styled(pf_line.clone(), departure_style(&pf_line)));
                }
                if let Some(st) = stowage {
                    let cargo_t = st.cargo_kg.max(0) as f64 / 1000.0;
                    let tank_t = st.propellant_kg.max(0) / 1000;
                    let prov_d = st.provisions_days.max(0);
                    detail_lines.push(Line::from(Span::styled(
                        format!(
                            "Ship Hold: {cargo_t:.1}t cargo | {tank_t}t propellant | {prov_d}d provisions"
                        ),
                        Style::default().fg(Color::DarkGray),
                    )));
                }
                let single_for_mine = QuestsSnapshot {
                    active: vec![q.clone()],
                    ..Default::default()
                };
                if ((!q.can_finish_now && !q.ready_to_finish) || needs_rig_recovery)
                    && let Some(mine) = single_for_mine.surface_mining_status(Some(&q.key))
                    && (!mine.mine_done || needs_rig_recovery)
                {
                    detail_lines.push(Line::from(vec![
                        Span::styled(
                            "[PROSPECTING] ",
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD),
                        ),
                        Span::styled(mine.prep_hint_line(), Style::default().fg(Color::Cyan)),
                    ]));
                }
                if state.asks(&q.abandon_cmd) {
                    detail_lines.push(Line::from(Span::styled(
                        "Press 'x' again to confirm abandoning this quest.",
                        Style::default().fg(Color::Red).add_modifier(Modifier::BOLD),
                    )));
                }
            } else if let Some(next) = snap.next_guided_offer() {
                detail_lines.push(Line::from(Span::styled(
                    format!(
                        "Next Guided Step ({}): {}",
                        tour_step(next.step),
                        next.short_label
                    ),
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                )));
                detail_lines.push(Line::from(Span::styled(
                    format!(
                        "Speak with: {} ({})",
                        next.giver_label, next.giver_room_name
                    ),
                    Style::default().fg(Color::Cyan),
                )));
                detail_lines.push(Line::from(Span::styled(
                    format!("Route: {}", next.location_label),
                    Style::default().add_modifier(Modifier::DIM),
                )));
                if current_port.is_some()
                    && let Some(dest) = snap.next_guided_offer_destination(current_port)
                {
                    if let Some(st) = stowage
                        && let Some((pf_line, _)) =
                            snap.next_guided_offer_preflight_line(st, current_port)
                    {
                        detail_lines.push(Line::styled(pf_line.clone(), departure_style(&pf_line)));
                    }
                    detail_lines.push(Line::from(vec![
                        Span::styled(
                            "Sail [p]: ",
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD),
                        ),
                        Span::styled(
                            format!("+ship/plan {} ({})", dest.port_id, dest.port_label),
                            Style::default().fg(Color::Green),
                        ),
                    ]));
                }
                if !snap.available.is_empty() {
                    let plural = if snap.available.len() == 1 {
                        "offer"
                    } else {
                        "offers"
                    };
                    detail_lines.push(Line::from(Span::styled(
                        format!(
                            "[!] {} quest {plural} here (Tab -> Available)",
                            snap.available.len()
                        ),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                }
            } else if snap.guided_tour_progress().is_some_and(|t| t.all_done) {
                detail_lines.push(Line::from(Span::styled(
                    format!(
                        "* Corridor Captain ({}) *",
                        tour_step(GUIDED_TOUR_KEYS.len())
                    ),
                    Style::default()
                        .fg(Color::Green)
                        .add_modifier(Modifier::BOLD),
                )));
                detail_lines.push(Line::from(Span::styled(
                    "All 7 guided tour steps complete.",
                    Style::default().fg(Color::Cyan),
                )));
                detail_lines.push(Line::from(vec![
                    Span::styled(
                        "Jobs [p]: ",
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    ),
                    Span::styled("+market/jobs", Style::default().fg(Color::Green)),
                ]));
                detail_lines.push(Line::from(Span::styled(
                    format!("Log: Tab -> Completed ({})", snap.completed.len()),
                    Style::default().add_modifier(Modifier::DIM),
                )));
                if !snap.available.is_empty() {
                    let plural = if snap.available.len() == 1 {
                        "offer"
                    } else {
                        "offers"
                    };
                    detail_lines.push(Line::from(Span::styled(
                        format!(
                            "[!] {} quest {plural} here (Tab -> Available)",
                            snap.available.len()
                        ),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    )));
                }
            } else if !snap.available.is_empty() {
                let plural = if snap.available.len() == 1 {
                    "offer"
                } else {
                    "offers"
                };
                detail_lines.push(Line::from(Span::styled(
                    format!(
                        "[!] {} quest {plural} here (Tab -> Available)",
                        snap.available.len()
                    ),
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                )));
            }
        }
        QuestTab::Available => {
            if let Some(q) = snap.available.get(state.selected) {
                let step_tag = guided_step_badge(&q.key);
                detail_lines.push(Line::from(Span::styled(
                    format!("[!] {}{step_tag}", q.title),
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                )));
                detail_lines.push(Line::from(Span::styled(
                    format!(
                        "Offered by: {}  |  Turn in: {}",
                        q.giver_name, q.turn_in_name
                    ),
                    Style::default().fg(Color::Cyan),
                )));
                detail_lines.push(Line::from(""));
                detail_lines.push(Line::from(q.introduction.clone()));
                detail_lines.push(Line::from(""));
                detail_lines.push(Line::from(Span::styled(
                    "Requirements:",
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                )));
                for cp in &q.checkpoints {
                    detail_lines.push(Line::from(format!(" [ ] {} ({})", cp.title, cp.room_name)));
                    detail_lines.push(Line::from(Span::styled(
                        format!("     {}", cp.instructions),
                        Style::default().add_modifier(Modifier::DIM),
                    )));
                }
                detail_lines.push(Line::from(""));
                detail_lines.push(Line::from(vec![
                    Span::styled(
                        "Reward: ",
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    ),
                    Span::raw(q.reward_summary.clone()),
                ]));
                if q.allow_restart {
                    detail_lines.push(Line::from(Span::styled(
                        "Optional · Restartable (abandon & restart any time without penalty)",
                        Style::default().add_modifier(Modifier::DIM),
                    )));
                } else if !q.decline_cmd.is_empty() && state.asks(&q.decline_cmd) {
                    detail_lines.push(Line::from(Span::styled(
                        "Press 'd' again to permanently decline this optional quest.",
                        Style::default().fg(Color::Red).add_modifier(Modifier::BOLD),
                    )));
                }
            }
        }
        QuestTab::Completed => {
            if snap.guided_tour_progress().is_some_and(|t| t.all_done) {
                detail_lines.push(Line::from(Span::styled(
                    format!(
                        "* Guided Corridor Tour Complete ({}) — Corridor Captain *",
                        tour_step(GUIDED_TOUR_KEYS.len())
                    ),
                    Style::default()
                        .fg(Color::Green)
                        .add_modifier(Modifier::BOLD),
                )));
                detail_lines.push(Line::from(Span::styled(
                    "Jobs Board: press p (+market/jobs)",
                    Style::default().fg(Color::Green),
                )));
                detail_lines.push(Line::from(""));
            } else if snap.active.is_empty()
                && let Some(next) = snap.next_guided_offer()
            {
                detail_lines.push(Line::from(Span::styled(
                    format!(
                        "[!] Next Guided ({}): {} — {} ({})",
                        tour_step(next.step),
                        next.short_label,
                        next.giver_label,
                        next.giver_room_name
                    ),
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                )));
                if let Some(dest) = snap.next_guided_offer_destination(current_port) {
                    detail_lines.push(Line::from(Span::styled(
                        format!(
                            "Sail -> {} (p: +ship/plan {})",
                            dest.port_label, dest.port_id
                        ),
                        Style::default().fg(Color::Cyan),
                    )));
                }
                detail_lines.push(Line::from(""));
            }
            if let Some(q) = snap.completed.get(state.selected) {
                let step_tag = guided_step_badge(&q.key);
                detail_lines.push(Line::from(Span::styled(
                    format!("[x] {}{step_tag}", q.title),
                    Style::default()
                        .fg(Color::Green)
                        .add_modifier(Modifier::BOLD),
                )));
                detail_lines.push(Line::from(Span::styled(
                    format!("Completed with: {}", q.turn_in_name),
                    Style::default().fg(Color::Cyan),
                )));
                detail_lines.push(Line::from(""));
                detail_lines.push(Line::from(q.completion.clone()));
                detail_lines.push(Line::from(""));
                detail_lines.push(Line::from(vec![
                    Span::styled("Reward: ", Style::default().fg(Color::Yellow)),
                    Span::raw(q.reward_summary.clone()),
                ]));
            }
        }
    }
    f.render_widget(
        Paragraph::new(detail_lines).wrap(Wrap { trim: true }),
        cols[1],
    );

    // Footer legend
    let can_decline_selected = state.tab == QuestTab::Available
        && snap
            .available
            .get(state.selected)
            .is_some_and(|q| !q.allow_restart && !q.decline_cmd.is_empty());
    let selected_recover_rig = state.tab == QuestTab::Active
        && snap.active.get(state.selected).is_some_and(|q| {
            stowage
                .and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st))
                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
        });
    let recover_footer = format!(
        "{}  |  t: track  |  x: abandon  |  Tab: tab  |  Esc: close",
        snap.ship.recover_key(snap.recover_command())
    );
    let footer = match state.tab {
        QuestTab::Active if selected_recover_rig => recover_footer.as_str(),
        QuestTab::Active => {
            "Enter/c/f: verify/complete  |  p: prefill cmd  |  t: track  |  x: abandon  |  Tab: tab  |  Esc: close"
        }
        QuestTab::Available if can_decline_selected => {
            "Enter/a: accept quest  |  d: decline permanently  |  Tab: switch tab  |  Esc: close"
        }
        QuestTab::Available => "Enter/a: accept quest  |  Tab: switch tab  |  Esc: close",
        QuestTab::Completed if snap.guided_tour_progress().is_some_and(|t| t.all_done) => {
            "p: jobs board (+market/jobs)  |  Up/Down: browse history  |  Tab: switch tab  |  Esc: close"
        }
        QuestTab::Completed
            if snap.active.is_empty()
                && snap.next_guided_offer_destination(current_port).is_some() =>
        {
            "p: sail to next step  |  Up/Down: browse history  |  Tab: switch tab  |  Esc: close"
        }
        QuestTab::Completed => "Up/Down: browse history  |  Tab: switch tab  |  Esc: close",
    };
    let footer_style = if selected_recover_rig {
        Style::default()
            .fg(Color::LightRed)
            .add_modifier(Modifier::BOLD)
    } else {
        Style::default().add_modifier(Modifier::DIM)
    };
    let footer = fit::keys(footer, usize::from(chunks[2].width));
    f.render_widget(
        Paragraph::new(Span::styled(footer, footer_style)),
        chunks[2],
    );
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    /// A quest frame and, from its `marks`, the marks frame that came with it.
    fn frame_with_marks(data: &Value) -> QuestsSnapshot {
        let mut snap = parse_frame(data);
        (_, snap.room_markers) = parse_marks_frame(data);
        snap
    }

    /// The quest rail and the sheet say of a stocked ship that she can leave.
    fn assert_rail_and_sheet_ready(snap: &QuestsSnapshot, stowage: &QuestStowageTelemetry) {
        let port = Some("ceres");
        for lines in [
            render_quest_tracker_lines_full(snap, None, None, Some(stowage), port),
            render_quest_sheet_lines_full(snap, None, Some(stowage), port),
        ] {
            let backend = ratatui::backend::TestBackend::new(200, 60);
            let mut term = ratatui::Terminal::new(backend).expect("terminal");
            term.draw(|f| f.render_widget(Paragraph::new(lines), f.area()))
                .expect("draw");
            assert_ready_to_leave(term.backend().buffer());
        }
    }

    #[test]
    fn quest_overlay_parses_panel_and_submits_accept_and_abandon_commands() {
        let data = json!({
            "schema": 1,
            "room_name": "Port Watch Arrivals",
            "marks": [{
                "npc_id": "#42",
                "npc_name": "Maren Halvorsen",
                "marker": "available",
                "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                "title": "First Papers at the Registry",
                "category": "guided"
            }],
            "active": [{
                "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                "title": "First Papers at the Registry",
                "category": "guided",
                "introduction": "Visit Ilse.",
                "reward_summary": "Step 1/8",
                "giver_name": "Maren Halvorsen",
                "turn_in_name": "Ilse Oduya-Brandt",
                "allow_restart": true,
                "ready_to_finish": true,
                "next_step": "Turn in to Ilse",
                "next_room_name": "Registry",
                "can_check_now": false,
                "can_finish_now": true,
                "check_cmd": "+quest/check #18=k1",
                "finish_cmd": "+quest/finish #18=k1",
                "abandon_cmd": "+quest/abandon #42=k1",
                "checkpoints": []
            }],
            "available": [{
                "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                "title": "Stock the Locker and Tanks",
                "category": "guided",
                "introduction": "Stock up.",
                "reward_summary": "Step 6/8",
                "giver_name": "Ilse Oduya-Brandt",
                "turn_in_name": "Ilse Oduya-Brandt",
                "allow_restart": true,
                "accept_cmd": "+quest/accept #18=123.abc",
                "decline_cmd": "+quest/decline #18=123.abc",
                "checkpoints": []
            }],
            "completed": []
        });
        let snap = frame_with_marks(&data);
        assert_eq!(snap.active.len(), 1);
        assert_eq!(snap.available.len(), 1);

        let mut overlay = QuestOverlayState::default();
        overlay.open_for(&snap);
        assert_eq!(overlay.tab, QuestTab::Active);
        assert_eq!(
            overlay.handle_key(Key::Enter, &snap),
            QuestOverlayAction::Submit("+quest/finish #18=k1".into())
        );
        // Abandon requires two 'x' presses.
        assert_eq!(
            overlay.handle_key(Key::Char('x'), &snap),
            QuestOverlayAction::None
        );
        assert!(overlay.asks("+quest/abandon #42=k1"));
        // The key that is held down is no second press.
        assert_eq!(
            overlay.handle_key(Key::Char('x'), &snap),
            QuestOverlayAction::None
        );
        overlay.let_go();
        assert_eq!(
            overlay.handle_key(Key::Char('x'), &snap),
            QuestOverlayAction::Submit("+quest/abandon #42=k1".into())
        );

        // Switch to Available tab and accept.
        assert_eq!(
            overlay.handle_key(Key::Tab, &snap),
            QuestOverlayAction::None
        );
        assert_eq!(overlay.tab, QuestTab::Available);
        assert_eq!(
            overlay.handle_key(Key::Char('a'), &snap),
            QuestOverlayAction::Submit("+quest/accept #18=123.abc".into())
        );
    }

    #[test]
    fn extracts_trade_need_destination_port_and_surface_mining_status() {
        let step3 = parse_frame(&json!({
            "schema": 1,
            "room_name": "Exchange Hall",
            "active": [{
                "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                "title": "Metals Down the Corridor",
                "checkpoints": [{
                    "id": "deliver_metals",
                    "title": "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
                    "instructions": "Buy 5 metals, check +ship/plan stickney, and run +market/sell.",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let need = step3.active_trade_need(None).expect("metals trade need");
        assert_eq!(need.commodity_slug, "metals");
        assert_eq!(need.target_quantity, 5);
        assert!(need.wants_buy && need.wants_sell);
        assert!(need.matches_listing("tacsim:metals", "Metals", false));
        assert!(need.matches_listing("tacsim:metals", "Metals", true));
        assert!(!need.matches_listing("tacsim:provisions", "Provisions", false));

        let dest = step3
            .active_destination_port(None)
            .expect("stickney destination");
        assert_eq!(dest.port_id, "stickney");
        assert_eq!(dest.port_label, "Stickney Yards");
        assert!(step3.surface_mining_status(None).is_none());

        let step6 = parse_frame(&json!({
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
        }));
        assert!(step6.active_trade_need(None).is_none());
        let mine = step6
            .surface_mining_status(None)
            .expect("surface mining status");
        assert_eq!(mine.target_ore_slug, "carbon_ore");
        assert_eq!(mine.recommended_family, "carbon");
        assert!(mine.scan_done);
        assert!(!mine.sound_done);
        assert!(!mine.mine_done);
    }

    #[test]
    fn milestone_tracker_suppresses_initial_hydration_and_emits_genuine_transitions() {
        let mut tracker = QuestMilestoneTracker::default();
        let initial = parse_frame(&json!({
            "schema": 1,
            "active": [{ "key": "q1", "title": "First Papers", "ready_to_finish": false }],
            "completed": [{ "key": "q0", "title": "Arrival" }]
        }));
        assert!(
            tracker.observe(&initial).is_empty(),
            "initial login/reconnect hydration must not spam milestone notices"
        );

        let accepted_and_ready = parse_frame(&json!({
            "schema": 1,
            "active": [
                { "key": "q1", "title": "First Papers", "ready_to_finish": true },
                { "key": "q2", "title": "Stock the Locker", "ready_to_finish": false }
            ],
            "completed": [{ "key": "q0", "title": "Arrival" }]
        }));
        let m1 = tracker.observe(&accepted_and_ready);
        assert_eq!(
            m1,
            vec![
                QuestMilestone {
                    kind: QuestMilestoneKind::Ready,
                    title: "First Papers".into(),
                    detail: None,
                    step: None,
                    tour_all_done: false,
                    restartable: false,
                },
                QuestMilestone {
                    kind: QuestMilestoneKind::Accepted,
                    title: "Stock the Locker".into(),
                    detail: None,
                    step: None,
                    tour_all_done: false,
                    restartable: false,
                },
            ]
        );
        assert_eq!(
            m1[0].notice_text(),
            "[QUEST] Ready to turn in: First Papers"
        );
        assert_eq!(m1[1].notice_text(), "[QUEST] Accepted: Stock the Locker");

        let completed = parse_frame(&json!({
            "schema": 1,
            "active": [{ "key": "q2", "title": "Stock the Locker", "ready_to_finish": false }],
            "completed": [
                { "key": "q0", "title": "Arrival" },
                { "key": "q1", "title": "First Papers" }
            ]
        }));
        let m2 = tracker.observe(&completed);
        assert_eq!(
            m2,
            vec![QuestMilestone {
                kind: QuestMilestoneKind::Completed,
                title: "First Papers".into(),
                detail: None,
                step: None,
                tour_all_done: false,
                restartable: false,
            }]
        );
        assert_eq!(m2[0].notice_text(), "[QUEST] Completed: First Papers");

        // Resetting suppresses next hydration again
        tracker.reset();
        assert!(tracker.observe(&completed).is_empty());
    }

    #[test]
    fn milestone_tracker_emits_checkpoint_abandon_and_corridor_captain_mastery() {
        let mut tracker = QuestMilestoneTracker::default();
        let hydrated = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Fuel the Tank",
                "allow_restart": true,
                "ready_to_finish": false,
                "checkpoints": [
                    { "id": "buy_provisions", "title": "Buy 10 provisions", "checked": false, "live_ready": false },
                    { "id": "buy_propellant", "title": "Buy 5t propellant", "checked": false, "live_ready": false }
                ]
            }],
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }]
        }));
        assert!(tracker.observe(&hydrated).is_empty());

        // Individual objective completion emits Checkpoint milestone without Ready
        let step_one_done = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Fuel the Tank",
                "allow_restart": true,
                "ready_to_finish": false,
                "checkpoints": [
                    { "id": "buy_provisions", "title": "Buy 10 provisions", "checked": true, "live_ready": true },
                    { "id": "buy_propellant", "title": "Buy 5t propellant", "checked": false, "live_ready": false }
                ]
            }],
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }]
        }));
        let m_cp = tracker.observe(&step_one_done);
        assert_eq!(m_cp.len(), 1);
        assert_eq!(m_cp[0].kind, QuestMilestoneKind::Checkpoint);
        assert_eq!(m_cp[0].step, Some(6));
        assert_eq!(
            m_cp[0].notice_text(),
            "[QUEST] [Step 6/8] Objective Complete: Buy 10 provisions"
        );

        // Final checkpoint turning quest ready emits Ready only (no duplicate Checkpoint)
        let now_ready = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Fuel the Tank",
                "allow_restart": true,
                "ready_to_finish": true,
                "checkpoints": [
                    { "id": "buy_provisions", "title": "Buy 10 provisions", "checked": true, "live_ready": true },
                    { "id": "buy_propellant", "title": "Buy 5t propellant", "checked": true, "live_ready": true }
                ]
            }],
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }]
        }));
        let m_ready = tracker.observe(&now_ready);
        assert_eq!(m_ready.len(), 1);
        assert_eq!(m_ready[0].kind, QuestMilestoneKind::Ready);
        assert_eq!(m_ready[0].step, Some(6));

        // Abandoning a guided quest names the exact giver & room to re-accept it
        let abandoned = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }]
        }));
        let m_ab = tracker.observe(&abandoned);
        assert_eq!(m_ab.len(), 1);
        assert_eq!(m_ab[0].kind, QuestMilestoneKind::Abandoned);
        assert_eq!(m_ab[0].step, Some(6));
        assert!(m_ab[0].restartable);
        assert_eq!(
            m_ab[0].notice_text(),
            "[QUEST] [Step 6/8] Abandoned (restart with Ilse Oduya-Brandt in Registry & Co-op Desk): Stock the Locker and Fuel the Tank"
        );

        // Re-accepting Step 5 emits [Step 6/8] Accepted notice
        let reaccepted = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Fuel the Tank",
                "allow_restart": true,
                "ready_to_finish": false
            }],
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }]
        }));
        let m_acc = tracker.observe(&reaccepted);
        assert_eq!(m_acc.len(), 1);
        assert_eq!(m_acc[0].kind, QuestMilestoneKind::Accepted);
        assert_eq!(m_acc[0].step, Some(6));
        assert_eq!(
            m_acc[0].notice_text(),
            "[QUEST] [Step 6/8] Accepted: Stock the Locker and Fuel the Tank"
        );

        // Ready with turn-in NPC & room names the destination; Step 2 completion announces Next (4/8)
        tracker.reset();
        let s5_start = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[1],
                "title": "Refit the Dray for Surface Mining",
                "turn_in_name": "Rosalind Qureshi-Mbeki",
                "next_room_name": "Exchange Hall",
                "ready_to_finish": false
            }],
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }
            ]
        }));
        assert!(tracker.observe(&s5_start).is_empty());
        let s5_ready = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[1],
                "title": "Refit the Dray for Surface Mining",
                "turn_in_name": "Rosalind Qureshi-Mbeki",
                "next_room_name": "Exchange Hall",
                "ready_to_finish": true
            }],
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }
            ]
        }));
        let m_s5_ready = tracker.observe(&s5_ready);
        assert_eq!(m_s5_ready[0].step, Some(2));
        assert_eq!(
            m_s5_ready[0].notice_text(),
            "[QUEST] [Step 2/8] Ready to turn in: Refit the Dray for Surface Mining -> Rosalind Qureshi-Mbeki (Exchange Hall)"
        );
        let s5_done = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [{
                "key": GUIDED_TOUR_KEYS[2],
                "title": "Fit Out for the Surface",
                "giver_name": "Rosalind Qureshi-Mbeki"
            }],
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Refit the Dray for Surface Mining" }
            ]
        }));
        let m_s5_done = tracker.observe(&s5_done);
        assert_eq!(m_s5_done[0].step, Some(2));
        assert_eq!(
            m_s5_done[0].notice_text(),
            "[QUEST] [Step 2/8] Completed: Refit the Dray for Surface Mining · Next (3/8): Speak with Rosalind Qureshi-Mbeki here"
        );

        // Completing the last guided quest emits Corridor Captain mastery celebration + Jobs Board hint
        tracker.reset();
        let before_7th = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[7],
                "title": "A Return Load for Ceres",
                "ready_to_finish": true
            }],
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "Step 5" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "Step 6" }
            ]
        }));
        assert!(tracker.observe(&before_7th).is_empty());

        let all_7_done = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "Step 5" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "Step 6" },
                { "key": GUIDED_TOUR_KEYS[7], "title": "A Return Load for Ceres" }
            ]
        }));
        let m_master = tracker.observe(&all_7_done);
        assert_eq!(m_master.len(), 1);
        assert_eq!(m_master[0].kind, QuestMilestoneKind::Completed);
        assert_eq!(m_master[0].step, Some(8));
        assert!(m_master[0].tour_all_done);
        assert!(m_master[0].notice_text().contains("Corridor Captain (8/8)"));
        assert!(!m_master[0].notice_text().contains("[Step 8/8]"));
        assert!(m_master[0].notice_text().contains("+market/jobs"));
    }

    #[test]
    fn active_objective_room_and_open_tab_index() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": "q1",
                "title": "First Papers",
                "ready_to_finish": false,
                "next_room_entry": "room.c04_coop_registry",
                "checkpoints": [
                    { "id": "cp1", "title": "Enroll", "room_entry": "room.c04_coop_registry", "checked": false, "live_ready": false }
                ]
            }]
        }));
        assert_eq!(
            snap.active_objective_room(None),
            Some(("room.c04_coop_registry".to_string(), false))
        );

        let fallback = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": "q2",
                "title": "Return Report",
                "ready_to_finish": true,
                "checkpoints": [
                    { "id": "cp1", "title": "Report back", "room_entry": "room.c03_arrivals", "checked": false, "live_ready": false }
                ]
            }]
        }));
        assert_eq!(
            fallback.active_objective_room(None),
            Some(("room.c03_arrivals".to_string(), true))
        );

        let mut overlay = QuestOverlayState::default();
        overlay
            .twice
            .wait("+quest/abandon #1=k".into(), Instant::now());
        overlay.open_tab_index(QuestTab::Available, 2);
        assert!(overlay.open);
        assert!(overlay.twice.waiting().is_none());
        assert_eq!(overlay.tab, QuestTab::Available);
        assert_eq!(overlay.selected, 2);

        let empty_lines = render_quest_sheet_lines(&QuestsSnapshot::default(), None);
        assert!(empty_lines.is_empty());

        let sheet_lines = render_quest_sheet_lines(&snap, None);
        let sheet_text: String = sheet_lines
            .iter()
            .map(|l| {
                l.spans
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(sheet_text.contains("Guided Quests"));
        assert!(sheet_text.contains("First Papers (0/1)"));
        assert!(sheet_text.contains("Completed: 0"));

        // Completing all 7 guided tour quests surfaces Corridor Captain (8/8) mastery
        let mastered = parse_frame(&json!({
            "schema": 1,
            "completed": GUIDED_TOUR_KEYS
                .iter()
                .map(|k| json!({ "key": k, "title": "Done" }))
                .collect::<Vec<_>>()
        }));
        let m_tour = mastered.guided_tour_progress().expect("mastered tour");
        assert!(m_tour.all_done);
        let m_text: String = render_quest_sheet_lines(&mastered, None)
            .iter()
            .map(|l| {
                l.spans
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(m_text.contains("Corridor Captain [########] 8/8"));
    }

    #[test]
    fn tracker_lines_show_tour_progress_route_hop_action_cues_and_mastery() {
        let join = |lines: Vec<Line<'static>>| -> String {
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

        // 1. Active guided quest with route hop + suggested command cue
        let active_snap = parse_frame(&json!({
            "schema": 1,
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }],
            "active": [{
                "key": GUIDED_TOUR_KEYS[1],
                "title": "Refit the Dray for Surface Mining",
                "next_step": "Run +coop/refit prospector",
                "checkpoints": [{
                    "id": "refit_dray_p",
                    "title": "Refit Dray-P",
                    "instructions": "Run +coop/refit prospector.",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let hop = QuestExitBreadcrumb {
            next_room_entry: "room.c02_pressure".into(),
            next_room_name: "Pressure Lobby".into(),
            next_exit_command: "goto n".into(),
            target_room_name: "Registry & Co-op Desk".into(),
            hops: 3,
        };
        let active_text = join(render_quest_tracker_lines_with_route(
            &active_snap,
            None,
            Some(&hop),
        ));
        assert!(active_text.contains("Tour [#>------] 1/8"), "{active_text}");
        assert!(
            active_text.contains("Route: -> Pressure Lobby (3 rooms)"),
            "{active_text}"
        );
        assert!(
            active_text.contains("F11 -> p: +coop/refit prospector"),
            "{active_text}"
        );

        // 2. Room offer without active quest shows quick-accept hint
        let offer_snap = parse_frame(&json!({
            "schema": 1,
            "available": [{
                "key": GUIDED_TOUR_KEYS[0],
                "title": "First Papers",
                "giver_name": "Maren Halvorsen",
                "accept_cmd": "+quest/accept #99 tok"
            }]
        }));
        let offer_text = join(render_quest_tracker_lines_with_route(
            &offer_snap,
            None,
            None,
        ));
        assert!(offer_text.contains("Tour [>-------] 0/8"), "{offer_text}");
        assert!(
            offer_text.contains("F11 -> a: Accept Quest"),
            "{offer_text}"
        );

        // 3. 8/8 mastered tour with no active/available quest shows emerald completion crest
        let mastered_snap = parse_frame(&json!({
            "schema": 1,
            "completed": GUIDED_TOUR_KEYS
                .iter()
                .map(|k| json!({ "key": k, "title": "Done" }))
                .collect::<Vec<_>>()
        }));
        let mastered_text = join(render_quest_tracker_lines_with_route(
            &mastered_snap,
            None,
            None,
        ));
        assert!(
            mastered_text.contains("[*] Corridor Captain (8/8)"),
            "{mastered_text}"
        );
        assert!(
            mastered_text.contains("Guided Tour Complete"),
            "{mastered_text}"
        );
    }

    #[test]
    fn surface_mining_prep_hints_and_post_mine_recover_action() {
        let before_scan = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Surface scan", "instructions": "Run +tv/1 scan go.", "checked": false, "live_ready": false },
                    { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "Run +tv/1 sound go.", "checked": false, "live_ready": false },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "Run +tv/1 mine go.", "checked": false, "live_ready": false }
                ]
            }]
        }));
        let m0 = before_scan
            .surface_mining_status(None)
            .expect("mining status");
        assert_eq!(
            m0.prep_hint_line(),
            "Prep: +license | +tv/lease | +chart/ground"
        );

        let mut after_mine = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "ready_to_finish": false,
                "can_check_now": false,
                "can_finish_now": false,
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Surface scan", "instructions": "Run +tv/1 scan go.", "checked": true, "live_ready": true },
                    { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "Run +tv/1 sound go.", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "Run +tv/1 mine go.", "checked": true, "live_ready": true }
                ]
            }]
        }));
        after_mine.set_rig_out(true);
        let m1 = after_mine
            .surface_mining_status(None)
            .expect("mining status");
        assert!(m1.prep_hint_line().contains("+tv/1 recover go"));
        assert!(m1.prep_hint_line().contains("carbon_ore"));
        let act = QuestsSnapshot::suggested_action_for(&after_mine.active[0])
            .expect("recover rig suggested action");
        assert_eq!(act.command, "+tv/1 recover go");

        // Pressing 'p' in overlay prefills +tv/1 recover go
        let mut overlay = QuestOverlayState::default();
        overlay.open_for(&after_mine);
        assert_eq!(
            overlay.handle_key(Key::Char('p'), &after_mine),
            QuestOverlayAction::Prefill("+tv/1 recover go".into())
        );
    }

    #[test]
    fn infers_station_port_from_room_prefix_and_routes_docked_ship_to_airlock() {
        assert_eq!(
            infer_station_port_from_room_entry("room.c08_chandlery"),
            Some("ceres")
        );
        assert_eq!(
            infer_station_port_from_room_entry("room.p07_receiving"),
            Some("stickney")
        );
        assert_eq!(
            infer_station_port_from_room_entry("room.l01_berth_gallery"),
            Some("luna")
        );
        assert_eq!(
            infer_station_port_from_room_entry("room.d02_concourse"),
            Some("deimos")
        );
        assert_eq!(
            infer_station_port_from_room_entry("room.t04_deck"),
            Some("titan")
        );
        assert_eq!(
            infer_station_port_from_room_entry("room.welcome_hall"),
            None
        );

        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[6],
                "title": "Metals Down the Corridor",
                "next_room_entry": "room.p07_receiving",
                "checkpoints": [{
                    "id": "deliver_metals",
                    "title": "Deliver 5t metals to Stickney Yards",
                    "instructions": "Run +ship/plan stickney and sell at Receiving.",
                    "room_entry": "room.p07_receiving",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        assert_eq!(
            snap.active_ship_target_compartment_for_port(None, Some("ceres")),
            Some("bridge")
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_port(None, Some("stickney")),
            Some("airlock")
        );
    }

    #[test]
    fn tracker_cycles_multiple_active_quests_and_shows_simultaneous_room_offers_and_boarding_route()
    {
        let join = |lines: Vec<Line<'static>>| -> String {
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

        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [
                { "key": "q.first", "title": "First Quest", "next_step": "Do A", "checkpoints": [] },
                { "key": "q.second", "title": "Second Quest", "next_step": "Do B", "checkpoints": [] }
            ],
            "available": [
                { "key": "q.offer", "title": "New Room Offer", "giver_name": "Ilse", "accept_cmd": "+quest/accept #18 tok" }
            ]
        }));
        let mut overlay = QuestOverlayState::default();
        let board_hop = QuestExitBreadcrumb {
            next_room_entry: "ship".into(),
            next_room_name: "Board Ship".into(),
            next_exit_command: "+ship/board".into(),
            target_room_name: "Board Ship".into(),
            hops: 1,
        };
        let first_txt = join(render_quest_tracker_lines_with_route(
            &snap,
            overlay.tracked_key.as_deref(),
            Some(&board_hop),
        ));
        assert!(first_txt.contains("First Quest (0/0) [1/2]"), "{first_txt}");
        assert!(
            first_txt.contains("Route: +ship/board (Board Ship)"),
            "{first_txt}"
        );
        assert!(
            first_txt.contains("[!] 1 offer here (F11 -> a)"),
            "{first_txt}"
        );

        assert_eq!(overlay.cycle_tracked(&snap), Some("q.second"));
        let second_txt = join(render_quest_tracker_lines_with_route(
            &snap,
            overlay.tracked_key.as_deref(),
            None,
        ));
        assert!(
            second_txt.contains("Second Quest (0/0) [2/2]"),
            "{second_txt}"
        );
        assert_eq!(overlay.cycle_tracked(&snap), Some("q.first"));
    }

    #[test]
    fn active_destination_port_falls_back_to_turn_in_station_when_objectives_complete() {
        let ready_off_world = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                "title": "Scan, Sound, and Mine a Landing Site",
                "next_room_entry": "room.c07_exchange",
                "turn_in_here": false,
                "ready_to_finish": true,
                "can_finish_now": false,
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Surface scan", "room_entry": "room.c07_exchange", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine carbon_ore", "room_entry": "room.c07_exchange", "checked": true, "live_ready": true }
                ]
            }]
        }));
        let dest = ready_off_world
            .active_destination_port(None)
            .expect("expected Ceres Freeport turn-in destination");
        assert_eq!(dest.port_id, "ceres");
        assert_eq!(dest.port_label, "Ceres Freeport");

        // Standing in Rosalind's room (turn_in_here: true) clears corridor destination
        let at_turn_in = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                "title": "Scan, Sound, and Mine a Landing Site",
                "next_room_entry": "room.c07_exchange",
                "turn_in_here": true,
                "ready_to_finish": true,
                "can_finish_now": true,
                "checkpoints": [
                    { "id": "mine_carbon_ore", "title": "Mine carbon_ore", "room_entry": "room.c07_exchange", "checked": true, "live_ready": true }
                ]
            }]
        }));
        assert!(at_turn_in.active_destination_port(None).is_none());
    }

    #[test]
    fn guided_tour_roadmap_tracks_all_seven_steps_and_renders_overlay_line() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "First Papers" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "Stock Locker" }
            ],
            "active": [{
                "key": GUIDED_TOUR_KEYS[6],
                "title": "Metals Down the Corridor",
                "ready_to_finish": true,
                "checkpoints": []
            }],
            "available": [{
                "key": GUIDED_TOUR_KEYS[7],
                "title": "Return Load",
                "checkpoints": []
            }]
        }));
        let roadmap = snap.guided_tour_roadmap();
        assert_eq!(roadmap.len(), 8);
        assert_eq!(roadmap[0].status, GuidedTourStepStatus::Completed);
        assert_eq!(roadmap[1].status, GuidedTourStepStatus::Completed);
        assert_eq!(roadmap[2].short_label, "Pre-flight");
        assert_eq!(roadmap[2].status, GuidedTourStepStatus::Completed);
        assert_eq!(roadmap[4].status, GuidedTourStepStatus::Upcoming);
        assert_eq!(roadmap[4].short_label, "Sell Mined Ore");
        assert_eq!(roadmap[6].status, GuidedTourStepStatus::Active);
        assert!(roadmap[6].ready_to_turn_in);
        assert_eq!(roadmap[7].status, GuidedTourStepStatus::Available);

        let line = snap
            .render_guided_tour_roadmap_line()
            .expect("expected rendered roadmap line");
        let text: String = line.spans.iter().map(|s| s.content.as_ref()).collect();
        assert!(text.contains("[x] 1. Co-op Charter"), "{text}");
        assert!(text.contains("[x] 2. Dray-P Refit"), "{text}");
        assert!(text.contains("[ ] 5. Sell Mined Ore"), "{text}");
        assert!(text.contains("[x] 6. Locker & Tanks"), "{text}");
        assert!(text.contains("[?] 7. Metals Haul"), "{text}");
        assert!(text.contains("[!] 8. Return Load"), "{text}");
    }

    #[test]
    fn next_guided_offer_locates_giver_and_routes_tracker_and_ship_between_steps() {
        let between = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "Step 5" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "Step 6" }
            ],
            "active": [],
            "available": []
        }));
        let next = between
            .next_guided_offer()
            .expect("expected Step 7 next guided offer");
        assert_eq!(next.step, 8);
        assert_eq!(next.giver_label, "Jonas Achterberg-Nkemelu");
        assert_eq!(next.giver_room_entry, "room.p07_receiving");
        assert_eq!(
            between.active_objective_room(None),
            Some(("room.p07_receiving".to_string(), false))
        );
        // Docked at Stickney -> airlock (+ship/leave); docked at Ceres -> bridge
        assert_eq!(
            between.active_ship_target_compartment_for_location(None, Some("stickney"), false),
            Some("airlock")
        );
        assert_eq!(
            between.active_ship_target_compartment_for_location(None, Some("ceres"), false),
            Some("bridge")
        );

        let hop = QuestExitBreadcrumb {
            next_room_entry: "room.p07_receiving".into(),
            next_room_name: "Receiving Counter".into(),
            next_exit_command: "goto receiving".into(),
            target_room_name: "Receiving Counter".into(),
            hops: 1,
        };
        let tracker_txt: String = render_quest_tracker_lines_with_route(&between, None, Some(&hop))
            .iter()
            .map(|l| {
                l.spans
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            tracker_txt.contains("Next (8/8): Return Load"),
            "{tracker_txt}"
        );
        assert!(
            tracker_txt.contains("Jonas Achterberg-Nkemelu (Receiving Counter)"),
            "{tracker_txt}"
        );
        assert!(
            tracker_txt.contains("Route: -> Receiving Counter (1 room)"),
            "{tracker_txt}"
        );

        // Fresh player (0 completed) -> None
        let empty =
            parse_frame(&json!({ "schema": 1, "completed": [], "active": [], "available": [] }));
        assert!(empty.next_guided_offer().is_none());
        assert!(empty.active_objective_room(None).is_none());
    }

    #[test]
    fn recommended_ground_site_prefers_matching_ore_then_open_starter_site() {
        let qm = QuestSurfaceMiningStatus {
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
        };

        // 1. Explicit carbon_ore reading wins over commons fallback
        let scanned_ground = json!({
            "ground": {
                "sites": [
                    { "venue": "commons", "site": "Freeport Commons", "here": false, "open_block_count": 16, "best_family": null },
                    { "venue": "ahuna", "site": "Ahuna Flank", "here": false, "open_block_count": 16, "best_family": "carbon" }
                ]
            }
        });
        let rec = qm
            .recommended_ground_site(&scanned_ground)
            .expect("expected Ahuna Flank carbon match");
        assert_eq!(rec.venue, "ahuna");
        assert_eq!(rec.site_name, "Ahuna Flank");
        assert!(!rec.here);

        // 2. Unscanned ground chart falls back to open starter site Freeport Commons
        let unscanned_ground = json!({
            "ground": {
                "sites": [
                    { "venue": "occator", "site": "Occator Rim", "here": false, "open_block_count": 16, "best_family": null },
                    { "venue": "commons", "site": "Freeport Commons", "here": false, "open_block_count": 16, "best_family": null }
                ]
            }
        });
        let starter = qm
            .recommended_ground_site(&unscanned_ground)
            .expect("expected Freeport Commons starter site");
        assert_eq!(starter.venue, "commons");
        assert_eq!(starter.site_name, "Freeport Commons");

        // 3. Without a starter site it is the first that has a block nobody claims
        let site = |venue: &str, open: u64, commons: u64| {
            json!({
                "venue": venue, "site": venue, "here": false, "best_family": "metals",
                "open_block_count": open, "commons_block_count": commons,
            })
        };
        let first = |sites: Value| {
            qm.recommended_ground_site(&json!({ "ground": { "sites": sites } }))
                .map(|site| site.venue)
        };
        let full = site("occator", 0, 0);
        assert_eq!(
            first(json!([full, site("kerwan", 3, 0)])).as_deref(),
            Some("kerwan")
        );
        assert_eq!(
            first(json!([full, site("juling", 0, 1)])).as_deref(),
            Some("juling")
        );
        assert_eq!(first(json!([full])), None);
    }

    #[test]
    fn hold_readiness_line_formats_trade_and_refit_progress() {
        let trade_snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[6],
                "title": "Metals Down the Corridor",
                "checkpoints": [{
                    "id": "deliver_metals",
                    "title": "Buy 5 tonnes of metals at Ceres and deliver to Stickney",
                    "instructions": "Buy 5t metals and +market/sell at Stickney.",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let partial = QuestStowageTelemetry {
            cargo_kg: 2000,
            propellant_kg: 10000,
            provisions_days: 8,
            passages: Passages::hops(10000, 8),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 2)],
        };
        let (txt, ready) = QuestsSnapshot::hold_readiness_line_for(&trade_snap.active[0], &partial)
            .expect("expected trade hold progress");
        assert!(!ready);
        assert_eq!(txt, "[HOLD] METALS: 2/5 u");

        let full = QuestStowageTelemetry {
            cargo_kg: 5000,
            propellant_kg: 10000,
            provisions_days: 8,
            passages: Passages::hops(10000, 8),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 5)],
        };
        let (txt_ok, ready_ok) =
            QuestsSnapshot::hold_readiness_line_for(&trade_snap.active[0], &full)
                .expect("expected full trade hold progress");
        assert!(ready_ok);
        assert_eq!(txt_ok, "[HOLD READY] METALS: 5/5 u");

        let refit_snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[1],
                "title": "Refit the Dray for Surface Mining",
                "checkpoints": [{
                    "id": "refit_dray_p",
                    "title": "Refit Dray-P",
                    "instructions": "Run +coop/refit prospector.",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let (refit_warn, refit_rdy) =
            QuestsSnapshot::hold_readiness_line_for(&refit_snap.active[0], &partial)
                .expect("expected refit hold check");
        assert!(!refit_rdy);
        assert!(refit_warn.contains("[REFIT CHECK]"), "{refit_warn}");
        assert!(refit_warn.contains("Stores 8d OK"), "{refit_warn}");

        let empty_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 6000,
            provisions_days: 8,
            passages: Passages::hops(6000, 8),
            cargo_lots: Vec::new(),
        };
        let (refit_ok, refit_ok_flag) =
            QuestsSnapshot::hold_readiness_line_for(&refit_snap.active[0], &empty_hold)
                .expect("expected refit ready");
        assert!(refit_ok_flag);
        assert_eq!(refit_ok, "[READY] Cargo empty | Stores 8d OK | Tank 6t OK");
    }

    #[test]
    fn render_quest_sheet_lines_includes_roadmap_and_between_steps_next_guided_offer() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "S1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "S2" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "S3" }
            ],
            "active": [],
            "available": []
        }));
        let txt: String = render_quest_sheet_lines(&snap, None)
            .iter()
            .map(|l| {
                l.spans
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(txt.contains("Tour [#######-] 7/8"), "{txt}");
        assert!(txt.contains("[x] 1. Co-op Charter"), "{txt}");
        assert!(txt.contains("[ ] 8. Return Load"), "{txt}");
        assert!(
            txt.contains("Next Guided (8/8): Return Load — speak with Jonas Achterberg-Nkemelu (Receiving Counter)"),
            "{txt}"
        );
    }

    #[test]
    fn next_guided_offer_destination_routes_off_station_and_clears_when_already_at_port() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "S1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "S2" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "S3" }
            ],
            "active": [],
            "available": []
        }));
        // Viewing sky chart from Ceres -> Step 7 giver (Jonas) is at Stickney Yards
        let dest = snap
            .next_guided_offer_destination(Some("Ceres Freeport"))
            .expect("expected off-station destination hint");
        assert_eq!(dest.port_id, "stickney");
        assert_eq!(dest.port_label, "Stickney Yards");
        assert!(
            dest.quest_title.contains("Next Guided (8/8)"),
            "{}",
            dest.quest_title
        );
        // Viewing sky chart already at Stickney Yards -> clears
        assert!(
            snap.next_guided_offer_destination(Some("Stickney Yards"))
                .is_none()
        );
        assert!(
            snap.next_guided_offer_destination(Some("stickney"))
                .is_none()
        );
    }

    #[test]
    fn overlay_shows_optional_restartable_and_completed_tour_mastery() {
        let mut completed_json = Vec::new();
        for (idx, key) in GUIDED_TOUR_KEYS.iter().enumerate() {
            completed_json.push(json!({
                "key": key,
                "title": format!("Guided Step {}", idx + 1),
                "turn_in_name": "Corridor Host",
                "completion": format!("Finished step {}.", idx + 1),
                "reward_summary": format!("Tour Step {}", tour_step(idx + 1))
            }));
        }
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[0],
                "title": "First Papers at the Registry",
                "giver_name": "Maren Halvorsen",
                "turn_in_name": "Ilse Oduya-Brandt",
                "allow_restart": true,
                "reward_summary": "Guided Tour Step 1/8",
                "next_step": "Enroll with Ilse"
            }],
            "available": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Tanks",
                "giver_name": "Ilse Oduya-Brandt",
                "turn_in_name": "Ilse Oduya-Brandt",
                "allow_restart": true,
                "reward_summary": "Guided Tour Step 6/8"
            }],
            "completed": completed_json
        }));

        let render_tab = |tab: QuestTab| -> String {
            let mut st = QuestOverlayState::default();
            st.open_tab_index(tab, 0);
            let backend = ratatui::backend::TestBackend::new(100, 28);
            let mut term = ratatui::Terminal::new(backend).expect("test terminal");
            term.draw(|f| render_quest_overlay(f, f.area(), &st, &snap))
                .expect("render overlay");
            term.backend()
                .buffer()
                .content
                .iter()
                .map(|c| c.symbol())
                .collect()
        };

        let active_txt = render_tab(QuestTab::Active);
        assert!(
            active_txt.contains("Optional · Restartable"),
            "{active_txt}"
        );
        let avail_txt = render_tab(QuestTab::Available);
        assert!(avail_txt.contains("Optional · Restartable"), "{avail_txt}");
        let done_txt = render_tab(QuestTab::Completed);
        assert!(
            done_txt.contains("Guided Corridor Tour Complete (8/8) — Corridor Captain"),
            "{done_txt}"
        );
        assert!(done_txt.contains("[Step 1/8]"), "{done_txt}");
        assert!(done_txt.contains("Tour Step 1/8"), "{done_txt}");
    }

    #[test]
    fn active_trade_needs_extracts_both_step2_items_and_advances_hold_readiness() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Tanks",
                "checkpoints": [
                    {
                        "id": "buy_provisions",
                        "title": "Buy at least 10 provisions at Ceres Co-op Chandlery",
                        "instructions": "Buy 10 provisions.",
                        "checked": false,
                        "live_ready": false
                    },
                    {
                        "id": "buy_propellant",
                        "title": "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
                        "instructions": "Buy 5 propellant.",
                        "checked": false,
                        "live_ready": false
                    }
                ]
            }]
        }));
        let needs = snap.active_trade_needs(None);
        assert_eq!(needs.len(), 2);
        assert_eq!(needs[0].commodity_slug, "provisions");
        assert_eq!(needs[1].commodity_slug, "propellant");

        let (line, ready) = QuestsSnapshot::hold_readiness_line_for(
            &snap.active[0],
            &QuestStowageTelemetry {
                cargo_kg: 0,
                propellant_kg: 0,
                provisions_days: 10,
                passages: Passages::hops(0, 10),
                cargo_lots: Vec::new(),
            },
        )
        .expect("hold readiness");
        assert!(!ready);
        assert!(line.contains("[HOLD] PROPELLANT: 0/5 t"), "{line}");
        assert!(line.contains("PROVISIONS 10/10d OK"), "{line}");
    }

    #[test]
    fn scene_quest_tracker_renders_live_step2_hold_and_step5_refit_readiness() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [
                {
                    "key": GUIDED_TOUR_KEYS[5],
                    "title": "Stock the Locker and Tanks",
                    "next_step": "Buy 5t propellant at Exchange",
                    "checkpoints": [
                        {
                            "id": "buy_provisions",
                            "title": "Buy 10 provisions",
                            "instructions": "Buy 10 provisions.",
                            "checked": false,
                            "live_ready": false
                        },
                        {
                            "id": "buy_propellant",
                            "title": "Buy 5t propellant",
                            "instructions": "Buy 5 tonnes of propellant.",
                            "checked": false,
                            "live_ready": false
                        }
                    ]
                },
                {
                    "key": GUIDED_TOUR_KEYS[1],
                    "title": "Refit the Dray for Surface Mining",
                    "next_step": "Run +coop/refit prospector",
                    "checkpoints": [
                        {
                            "id": "refit_dray_p",
                            "title": "Refit Dray into Dray-P",
                            "instructions": "Empty hold and run +coop/refit prospector.",
                            "checked": false,
                            "live_ready": false
                        }
                    ]
                }
            ]
        }));
        let stowage = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 2000,
            provisions_days: 10,
            passages: Passages::hops(2000, 10),
            cargo_lots: Vec::new(),
        };

        let step2_lines = render_quest_tracker_lines_with_route_and_stowage(
            &snap,
            Some(GUIDED_TOUR_KEYS[5]),
            None,
            Some(&stowage),
        );
        let step2_text: String = step2_lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            step2_text.contains("[HOLD] PROPELLANT: 2/5 t | PROVISIONS 10/10d OK"),
            "{step2_text}"
        );

        let step5_lines = render_quest_tracker_lines_with_route_and_stowage(
            &snap,
            Some(GUIDED_TOUR_KEYS[1]),
            None,
            Some(&stowage),
        );
        let step5_text: String = step5_lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            step5_text.contains("[READY] Cargo empty | Stores 10d OK | Tank 2t OK"),
            "{step5_text}"
        );
        let cargo_stowage = QuestStowageTelemetry {
            cargo_kg: 2000,
            propellant_kg: 2000,
            provisions_days: 10,
            passages: Passages::hops(2000, 10),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 2)],
        };
        let step5_blocked_lines = render_quest_tracker_lines_with_route_and_stowage(
            &snap,
            Some(GUIDED_TOUR_KEYS[1]),
            None,
            Some(&cargo_stowage),
        );
        let step5_blocked_text: String = step5_blocked_lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            step5_blocked_text.contains("[REFIT CHECK] Cargo 2.0t | Stores 10d OK | Tank 2t OK"),
            "{step5_blocked_text}"
        );
    }

    #[test]
    fn passenger_and_crew_hire_markers_parse_with_distinct_symbols_below_quest_priority() {
        let snap = frame_with_marks(&json!({
            "schema": 1,
            "marks": [
                { "npc_id": "#4", "npc_name": "Tomas Lindholm", "marker": "crew_hire", "title": "Available for crew (mining)" },
                { "npc_id": "#5", "npc_name": "Nadia Okafor-Sato", "marker": "passenger", "title": "Seeking paid passage to Stickney Yards" },
                { "npc_id": "#1", "npc_name": "Silver Clerk", "marker": "in_progress", "quest_key": "q1" },
                { "npc_id": "#2", "npc_name": "Maren Halvorsen", "marker": "available", "quest_key": "q2" },
                { "npc_id": "#3", "npc_name": "Ilse Oduya-Brandt", "marker": "turn_in", "quest_key": "q3" }
            ],
            "active": [],
            "available": [],
            "completed": []
        }));
        let ordered: Vec<(&str, &str)> = snap
            .prioritized_room_markers()
            .into_iter()
            .map(|m| (m.marker.as_str(), m.symbol.as_str()))
            .collect();
        assert_eq!(
            ordered,
            vec![
                ("turn_in", "?"),
                ("available", "!"),
                ("in_progress", "?"),
                ("passenger", "$"),
                ("crew_hire", "#"),
            ]
        );
    }

    #[test]
    fn prioritized_room_markers_and_status_bar_quest_badge() {
        let snap = frame_with_marks(&json!({
            "schema": 1,
            "marks": [
                { "npc_id": "#1", "npc_name": "Silver Clerk", "marker": "in_progress", "quest_key": "q1" },
                { "npc_id": "#2", "npc_name": "Maren Halvorsen", "marker": "available", "quest_key": "q2" },
                { "npc_id": "#3", "npc_name": "Ilse Oduya-Brandt", "marker": "turn_in", "quest_key": "q3" }
            ],
            "active": [],
            "available": [{ "key": "q2", "title": "First Papers", "giver_name": "Maren Halvorsen" }],
            "completed": []
        }));
        let ordered: Vec<&str> = snap
            .prioritized_room_markers()
            .iter()
            .map(|m| m.marker.as_str())
            .collect();
        assert_eq!(ordered, vec!["turn_in", "available", "in_progress"]);
        let (badge, color) = snap.status_bar_quest_badge().expect("turn-in badge");
        assert_eq!(badge, "[?] Ilse Oduya-Brandt: Turn-In (F11)");
        assert_eq!(color, Color::Green);

        let offer_only = frame_with_marks(&json!({
            "schema": 1,
            "marks": [
                { "npc_id": "#2", "npc_name": "Maren Halvorsen", "marker": "available", "quest_key": "q2" }
            ],
            "available": [{ "key": "q2", "title": "First Papers", "giver_name": "Maren Halvorsen" }]
        }));
        let (offer_badge, offer_color) = offer_only.status_bar_quest_badge().expect("offer badge");
        assert_eq!(offer_badge, "[!] Maren Halvorsen: Offer (F11)");
        assert_eq!(offer_color, Color::Yellow);

        // Between guided steps (Step 1 done, standing in an unrelated room with no room markers)
        let between = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "First Papers at the Registry" }]
        }));
        let (next_badge, next_color) = between
            .status_bar_quest_badge()
            .expect("between-steps badge");
        assert_eq!(
            next_badge,
            "[!] Next Step 2/8: Ilse Oduya-Brandt (Registry & Co-op Desk) (F11)"
        );
        assert_eq!(next_color, Color::Yellow);

        // All 7 guided steps completed -> Corridor Captain mastery badge
        let mastered = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": GUIDED_TOUR_KEYS.iter().map(|k| json!({ "key": k, "title": k })).collect::<Vec<_>>()
        }));
        let (master_badge, master_color) =
            mastered.status_bar_quest_badge().expect("mastery badge");
        assert_eq!(master_badge, "[*] Corridor Captain (8/8) (F11)");
        assert_eq!(master_color, Color::Green);

        // Clean room with no quest markers, no completed guided steps -> None (opt-out friendly)
        let clean =
            parse_frame(&json!({ "schema": 1, "active": [], "available": [], "completed": [] }));
        assert!(clean.status_bar_quest_badge().is_none());
    }

    #[test]
    fn guided_auto_track_priority_and_tracked_scope_ship_routing_isolation() {
        let snap = parse_frame(&json!({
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
                    "key": GUIDED_TOUR_KEYS[3],
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "category": "guided",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": false, "live_ready": false },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": false, "live_ready": false }
                    ]
                }
            ]
        }));

        let mut overlay = QuestOverlayState::default();
        overlay.sync_tracked_for(&snap);
        assert_eq!(overlay.tracked_key.as_deref(), Some(GUIDED_TOUR_KEYS[3]));
        // Tracking Step 3 on settled pad -> Vehicle Bay
        assert_eq!(
            snap.active_ship_target_compartment_for_location(
                overlay.tracked_key.as_deref(),
                None,
                true
            ),
            Some("bay")
        );

        // Tracking side Deimos delivery -> Bridge (never leaks Step 3 bay routing!), Airlock when docked at Deimos
        assert_eq!(
            snap.active_ship_target_compartment_for_location(
                Some("q.side_deimos"),
                Some("ceres"),
                false
            ),
            Some("bridge")
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location(
                Some("q.side_deimos"),
                Some("deimos"),
                false
            ),
            Some("airlock")
        );
    }

    #[test]
    fn full_seven_step_guided_onboarding_walkthrough_to_corridor_captain() {
        let mut completed: Vec<Value> = Vec::new();
        let mut milestones = QuestMilestoneTracker::default();

        // Step 1: Maren offer -> enroll Co-op -> Ilse turn-in
        let s1_offer = frame_with_marks(&json!({
            "schema": 1,
            "marks": [{ "npc_id": "#11", "npc_name": "Maren Halvorsen", "marker": "available", "quest_key": GUIDED_TOUR_KEYS[0] }],
            "available": [{ "key": GUIDED_TOUR_KEYS[0], "title": "First Papers at the Registry", "giver_name": "Maren Halvorsen", "accept_cmd": "+quest/accept #11 tok1" }],
            "completed": completed
        }));
        let _ = milestones.observe(&s1_offer);
        assert_eq!(
            s1_offer.status_bar_quest_badge().map(|(b, _)| b).as_deref(),
            Some("[!] Maren Halvorsen: Offer [Step 1/8] (F11)")
        );

        let s1_active = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[0],
                "title": "First Papers at the Registry",
                "category": "guided",
                "next_room_entry": "room.c05_registry",
                "checkpoints": [{ "id": "enroll_coop", "title": "Enroll Co-op", "instructions": "+coop/enroll", "room_entry": "room.c05_registry", "checked": false, "live_ready": false }]
            }],
            "completed": completed
        }));
        assert!(
            milestones
                .observe(&s1_active)
                .iter()
                .any(|m| m.kind == QuestMilestoneKind::Accepted)
        );
        assert_eq!(
            QuestsSnapshot::suggested_action_for(&s1_active.active[0])
                .map(|a| a.command)
                .as_deref(),
            Some("+coop/enroll ")
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" }));

        // Between Step 1 and Step 2 -> Next Guided points to Ilse at Registry
        let between12 = parse_frame(&json!({ "schema": 1, "completed": completed }));
        assert_eq!(between12.next_guided_offer().map(|n| n.step), Some(2));

        // Step 2: Refit Dray to Dray-P prospector
        let s5 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[1],
                "title": "Refit the Dray for Surface Mining",
                "checkpoints": [{ "id": "refit_dray_p", "title": "Refit Dray-P", "instructions": "+coop/refit prospector", "checked": false, "live_ready": false }]
            }],
            "completed": completed
        }));
        assert_eq!(
            QuestsSnapshot::suggested_action_for(&s5.active[0])
                .map(|a| a.command)
                .as_deref(),
            Some("+coop/refit prospector")
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" }));

        // Step 3: Surface scan/sound/mine carbon_ore -> return to Ceres
        let s6 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "next_room_entry": "room.c07_exchange",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": false, "live_ready": false },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": false, "live_ready": false }
                ]
            }],
            "completed": completed
        }));
        assert_eq!(
            s6.surface_mining_status(None).map(|m| m.recommended_family),
            Some("carbon".to_string())
        );
        assert_eq!(
            s6.active_ship_target_compartment_for_location(None, None, true),
            Some("bay")
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" }));

        // Step 4: Sell mined carbon_ore at the Ceres Exchange
        let s7 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[4],
                "title": "Deliver Your Mined Ore to Market",
                "next_room_entry": "room.c07_exchange",
                "checkpoints": [{ "id": "sell_carbon_ore", "title": "Sell 1t carbon_ore at Ceres", "instructions": "At Ceres Freeport, +market/sell carbon_ore.", "room_entry": "room.c07_exchange", "checked": false, "live_ready": false }]
            }],
            "completed": completed
        }));
        assert_eq!(
            s7.active_destination_port(None).map(|d| d.port_id),
            Some("ceres".to_string())
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" }));

        // Step 5: Buy 10 provisions & 5t propellant
        let s2 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Tanks",
                "checkpoints": [
                    { "id": "buy_provisions", "title": "Buy 10 provisions", "instructions": "Buy 10 provisions.", "checked": false, "live_ready": false },
                    { "id": "buy_propellant", "title": "Buy 5t propellant", "instructions": "Buy 5t propellant.", "checked": false, "live_ready": false }
                ]
            }],
            "completed": completed
        }));
        assert_eq!(s2.active_trade_needs(None).len(), 2);
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[5], "title": "Step 5" }));

        // Step 6: Metals to Stickney Yards
        let s3 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[6],
                "title": "Metals Down the Corridor",
                "next_room_entry": "room.p07_receiving",
                "checkpoints": [{ "id": "deliver_metals", "title": "Deliver 5t metals to Stickney", "instructions": "Buy 5t metals, +ship/plan stickney, +market/sell.", "room_entry": "room.p07_receiving", "checked": false, "live_ready": false }]
            }],
            "completed": completed
        }));
        assert_eq!(
            s3.active_destination_port(None).map(|d| d.port_id),
            Some("stickney".to_string())
        );
        assert_eq!(
            s3.active_ship_target_compartment_for_location(None, Some("stickney"), false),
            Some("airlock")
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[6], "title": "Step 6" }));

        // Step 7: Return 2t industrial_parts to Ceres
        let s4 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[7],
                "title": "A Return Load for Ceres",
                "next_room_entry": "room.c08_chandlery",
                "checkpoints": [{ "id": "return_industrial_parts", "title": "Return 2t industrial parts to Ceres", "instructions": "Buy 2t industrial_parts, +ship/plan ceres, +market/sell.", "room_entry": "room.c08_chandlery", "checked": false, "live_ready": false }]
            }],
            "completed": completed
        }));
        assert_eq!(
            s4.active_destination_port(None).map(|d| d.port_id),
            Some("ceres".to_string())
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[7], "title": "Step 7" }));

        let mastered = parse_frame(&json!({ "schema": 1, "completed": completed }));
        let prog = mastered
            .guided_tour_progress()
            .expect("guided tour progress");
        assert!(prog.all_done);
        assert_eq!(prog.completed, 8);
        assert!(mastered.next_guided_offer().is_none());
    }

    #[test]
    fn quest_overlay_prioritizes_npc_turn_in_and_confirms_permanent_decline() {
        let snap = frame_with_marks(&json!({
            "schema": 1,
            "room_name": "Registry & Co-op Desk",
            "marks": [
                {
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "available",
                    "quest_key": "side.one_shot",
                    "title": "One-Shot Audit",
                    "category": "optional"
                },
                {
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "turn_in",
                    "quest_key": GUIDED_TOUR_KEYS[0],
                    "title": "First Papers at the Registry",
                    "category": "guided"
                }
            ],
            "active": [
                {
                    "key": GUIDED_TOUR_KEYS[0],
                    "title": "First Papers at the Registry",
                    "giver_name": "Maren Halvorsen",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "ready_to_finish": true,
                    "can_finish_now": true,
                    "finish_cmd": "+quest/finish #18 tok1"
                }
            ],
            "available": [
                {
                    "key": GUIDED_TOUR_KEYS[5],
                    "title": "Stock the Locker and Tanks",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "allow_restart": true,
                    "accept_cmd": "+quest/accept #18 tok_g2",
                    "decline_cmd": "+quest/decline #18 tok_g2"
                },
                {
                    "key": "side.one_shot",
                    "title": "One-Shot Audit",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "allow_restart": false,
                    "accept_cmd": "+quest/accept #18 tok_side",
                    "decline_cmd": "+quest/decline #18 tok_side"
                }
            ]
        }));

        // 1. Opening for Ilse picks turn-in [?] even when available [!] appears first in room_markers
        let mut st = QuestOverlayState::default();
        st.open_for_npc(&snap, "#18", "Ilse Oduya-Brandt");
        assert_eq!(st.tab, QuestTab::Active);
        assert_eq!(st.selected, 0);

        // 2. Switch to Available tab: 'd' on restartable guided quest does NOT arm decline
        st.handle_key(Key::Tab, &snap);
        assert_eq!(st.tab, QuestTab::Available);
        assert_eq!(
            st.handle_key(Key::Char('d'), &snap),
            QuestOverlayAction::None
        );
        assert!(st.twice.waiting().is_none());

        // 3. Move to non-restartable offer: first 'd' arms confirm_decline, moving cancels it,
        //    then two 'd' presses submit +quest/decline
        st.handle_key(Key::Down, &snap);
        assert_eq!(st.selected, 1);
        assert_eq!(
            st.handle_key(Key::Char('d'), &snap),
            QuestOverlayAction::None
        );
        assert!(st.asks("+quest/decline #18 tok_side"));

        st.handle_key(Key::Up, &snap);
        assert!(st.twice.waiting().is_none());
        st.handle_key(Key::Down, &snap);
        assert_eq!(
            st.handle_key(Key::Char('d'), &snap),
            QuestOverlayAction::None
        );
        assert!(st.asks("+quest/decline #18 tok_side"));
        st.let_go();
        assert_eq!(
            st.handle_key(Key::Char('d'), &snap),
            QuestOverlayAction::Submit("+quest/decline #18 tok_side".to_string())
        );
        assert!(st.twice.waiting().is_none());
    }

    #[test]
    fn tracker_surfaces_secondary_turn_in_guided_offer_priority_and_off_port_sail_hint() {
        let join = |lines: Vec<Line<'static>>| -> String {
            lines
                .into_iter()
                .map(|l| {
                    l.spans
                        .into_iter()
                        .map(|s| s.content.into_owned())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. Secondary non-tracked active quest ready to turn in here
        let secondary_snap = parse_frame(&json!({
            "schema": 1,
            "active": [
                {
                    "key": GUIDED_TOUR_KEYS[6],
                    "title": "Metals Down the Corridor",
                    "next_step": "Buy 5t metals",
                    "can_finish_now": false
                },
                {
                    "key": GUIDED_TOUR_KEYS[5],
                    "title": "Stock the Locker and Tanks",
                    "next_step": "Turn in to Ilse",
                    "can_finish_now": true
                }
            ]
        }));
        let tracked_txt = join(render_quest_tracker_lines_full(
            &secondary_snap,
            Some(GUIDED_TOUR_KEYS[6]),
            None,
            None,
            Some("ceres"),
        ));
        assert!(
            tracked_txt.contains("[?] Ready here: Stock the Locker and Tanks (F11)"),
            "expected secondary turn-in alert, got:\n{tracked_txt}"
        );

        // 2. Guided offer prioritized ahead of optional offer + (+1 more)
        let offers_snap = parse_frame(&json!({
            "schema": 1,
            "available": [
                {
                    "key": "quest.side_patrol",
                    "title": "Optional Dock Sweep",
                    "category": "optional",
                    "giver_name": "Harbor Clerk"
                },
                {
                    "key": GUIDED_TOUR_KEYS[0],
                    "title": "First Papers at the Registry",
                    "category": "guided",
                    "giver_name": "Maren Halvorsen"
                }
            ]
        }));
        let offers_txt = join(render_quest_tracker_lines_full(
            &offers_snap,
            None,
            None,
            None,
            Some("ceres"),
        ));
        assert!(
            offers_txt.contains("Maren Halvorsen")
                && offers_txt.contains("First Papers at the Registry (+1 more)"),
            "expected guided offer first with (+1 more), got:\n{offers_txt}"
        );
        let sheet_txt = join(render_quest_sheet_lines(&offers_snap, None));
        assert!(
            sheet_txt.contains("First Papers at the Registry (Maren Halvorsen) (+1 more)"),
            "expected guided offer first on sheet, got:\n{sheet_txt}"
        );

        // 3. Between-steps off-port Sail hint at Ceres for Step 7 (Jonas at Stickney Yards)
        let between_snap = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "Step 5" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "Step 6" }
            ]
        }));
        let ceres_txt = join(render_quest_tracker_lines_full(
            &between_snap,
            None,
            None,
            None,
            Some("ceres"),
        ));
        assert!(
            ceres_txt.contains("Sail: +ship/plan stickney (Stickney Yards)"),
            "expected off-port Sail hint at Ceres, got:\n{ceres_txt}"
        );
        let stickney_txt = join(render_quest_tracker_lines_full(
            &between_snap,
            None,
            None,
            None,
            Some("stickney"),
        ));
        assert!(
            !stickney_txt.contains("Sail: +ship/plan"),
            "expected no Sail hint when already at Stickney, got:\n{stickney_txt}"
        );
    }

    #[test]
    fn overlay_focuses_ready_turn_in_and_guided_offers_and_renders_step_badges() {
        let render_text = |st: &QuestOverlayState, snap: &QuestsSnapshot| -> String {
            let backend = ratatui::backend::TestBackend::new(100, 26);
            let mut terminal = ratatui::Terminal::new(backend).expect("terminal");
            terminal
                .draw(|f| render_quest_overlay(f, f.area(), st, snap))
                .expect("draw");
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

        // 1. Active tab: ready turn-in Step 6/8 at index 1 auto-focused on open_for
        let active_snap = parse_frame(&json!({
            "schema": 1,
            "active": [
                {
                    "key": "side.delivery",
                    "title": "Side Parcel",
                    "can_finish_now": false
                },
                {
                    "key": GUIDED_TOUR_KEYS[5],
                    "title": "Stock the Locker",
                    "category": "guided",
                    "can_finish_now": true,
                    "ready_to_finish": true
                }
            ],
            "completed": [
                {
                    "key": GUIDED_TOUR_KEYS[0],
                    "title": "First Papers",
                    "turn_in_name": "Ilse"
                }
            ]
        }));
        let mut st = QuestOverlayState::default();
        st.open_for(&active_snap);
        assert_eq!(st.tab, QuestTab::Active);
        assert_eq!(st.selected, 1);
        let active_txt = render_text(&st, &active_snap);
        assert!(
            active_txt.contains("Stock the Locker [Step 6/8]"),
            "expected [Step 6/8] in Active overlay:\n{active_txt}"
        );
        assert!(
            active_txt.contains("[?] Ready to complete here"),
            "expected ready-to-complete cue:\n{active_txt}"
        );

        // Switch to Completed tab -> left list shows [Step 1/8]
        st.tab = QuestTab::Completed;
        st.selected = 0;
        let done_txt = render_text(&st, &active_snap);
        assert!(
            done_txt.contains("[x] First Papers [Step 1/8]"),
            "expected [Step 1/8] in Completed list:\n{done_txt}"
        );

        // 2. Available-only snapshot: guided Step 7/8 at index 1 auto-focused on open_for
        let avail_snap = parse_frame(&json!({
            "schema": 1,
            "available": [
                {
                    "key": "side.audit",
                    "title": "Side Audit",
                    "category": "optional",
                    "giver_name": "Clerk"
                },
                {
                    "key": GUIDED_TOUR_KEYS[6],
                    "title": "Metals Haul",
                    "category": "guided",
                    "giver_name": "Ilse"
                }
            ]
        }));
        let mut st_avail = QuestOverlayState::default();
        st_avail.open_for(&avail_snap);
        assert_eq!(st_avail.tab, QuestTab::Available);
        assert_eq!(st_avail.selected, 1);
        let avail_txt = render_text(&st_avail, &avail_snap);
        assert!(
            avail_txt.contains("[!] Metals Haul [Step 7/8]"),
            "expected [Step 7/8] in Available overlay:\n{avail_txt}"
        );
    }

    #[test]
    fn sheet_renders_step_badges_secondary_turnin_and_room_offer_alerts() {
        let join = |lines: Vec<Line<'static>>| -> String {
            lines
                .into_iter()
                .map(|l| {
                    l.spans
                        .into_iter()
                        .map(|s| s.content.into_owned())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        let snap = parse_frame(&json!({
            "schema": 1,
            "completed": [{ "key": GUIDED_TOUR_KEYS[0], "title": "First Papers" }],
            "active": [
                {
                    "key": GUIDED_TOUR_KEYS[5],
                    "title": "Stock the Locker",
                    "next_step": "Buy 10 provisions at Chandlery",
                    "can_finish_now": false,
                    "checkpoints": [{ "id": "buy_prov", "title": "Buy 10 provisions", "checked": false }]
                },
                {
                    "key": "quest.side_ready",
                    "title": "Dockside Ledger Check",
                    "can_finish_now": true,
                    "ready_to_finish": true
                }
            ],
            "available": [
                {
                    "key": "quest.side_offer",
                    "title": "Barge Sweeping",
                    "category": "optional",
                    "giver_name": "Dock Clerk"
                },
                {
                    "key": GUIDED_TOUR_KEYS[6],
                    "title": "Metals Haul",
                    "category": "guided",
                    "giver_name": "Ilse"
                }
            ]
        }));
        let active_txt = join(render_quest_sheet_lines(&snap, Some(GUIDED_TOUR_KEYS[5])));
        assert!(
            active_txt.contains("Stock the Locker [Step 6/8] (0/1)"),
            "expected [Step 6/8] on active sheet row:\n{active_txt}"
        );
        assert!(
            active_txt.contains("[?] Ready here: Dockside Ledger Check (F11)"),
            "expected secondary ready turn-in on sheet:\n{active_txt}"
        );
        assert!(
            active_txt.contains("[!] 2 offers here (F11 -> a)"),
            "expected room offers alert on sheet:\n{active_txt}"
        );

        let idle_snap = parse_frame(&json!({
            "schema": 1,
            "available": [
                {
                    "key": "quest.side_offer",
                    "title": "Barge Sweeping",
                    "category": "optional",
                    "giver_name": "Dock Clerk"
                },
                {
                    "key": GUIDED_TOUR_KEYS[6],
                    "title": "Metals Haul",
                    "category": "guided",
                    "giver_name": "Ilse"
                }
            ]
        }));
        let idle_txt = join(render_quest_sheet_lines(&idle_snap, None));
        assert!(
            idle_txt.contains("Metals Haul (Ilse) (+1 more) [Step 7/8]"),
            "expected prioritized guided offer with [Step 7/8] on idle sheet:\n{idle_txt}"
        );

        // Tracker also renders [Step n/8] on active & idle guided offers plus +tv/bay route label
        let bay_hop = QuestExitBreadcrumb {
            next_room_entry: "bay".into(),
            next_room_name: "Vehicle Bay".into(),
            target_room_name: "Vehicle Bay".into(),
            next_exit_command: "+tv/bay".into(),
            hops: 1,
        };
        let tracker_active = join(render_quest_tracker_lines_full(
            &snap,
            Some(GUIDED_TOUR_KEYS[5]),
            Some(&bay_hop),
            None,
            Some("ceres"),
        ));
        assert!(
            tracker_active.contains("Stock the Locker (0/1) [Step 6/8]"),
            "expected [Step 6/8] on tracker active header:\n{tracker_active}"
        );
        assert!(
            tracker_active.contains("Route: +tv/bay (Vehicle Bay)"),
            "expected +tv/bay route label on tracker:\n{tracker_active}"
        );
        let tracker_idle = join(render_quest_tracker_lines_full(
            &idle_snap,
            None,
            None,
            None,
            Some("ceres"),
        ));
        assert!(
            tracker_idle.contains("Metals Haul (+1 more) [Step 7/8]"),
            "expected [Step 7/8] on idle tracker offer:\n{tracker_idle}"
        );
    }

    #[test]
    fn overlay_empty_active_shows_off_port_sail_shortcut_and_available_tab_hint() {
        let render_full = |st: &QuestOverlayState, snap: &QuestsSnapshot, port: Option<&str>| {
            let backend = ratatui::backend::TestBackend::new(100, 26);
            let mut terminal = ratatui::Terminal::new(backend).expect("terminal");
            terminal
                .draw(|f| render_quest_overlay_full(f, f.area(), st, snap, None, port))
                .expect("draw");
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

        let between = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "S1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "S2" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "S3" }
            ],
            "active": [],
            "available": []
        }));
        let mut st = QuestOverlayState {
            open: true,
            tab: QuestTab::Active,
            ..Default::default()
        };
        let ceres_txt = render_full(&st, &between, Some("ceres"));
        assert!(
            ceres_txt.contains("Sail [p]: +ship/plan stickney (Stickney Yards)"),
            "expected off-port Sail [p] hint:\n{ceres_txt}"
        );
        assert_eq!(
            st.handle_key_with_port(Key::Char('p'), &between, Some("ceres")),
            QuestOverlayAction::Prefill("+ship/plan stickney".into())
        );

        let with_offer = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [{
                "key": GUIDED_TOUR_KEYS[0],
                "title": "First Papers",
                "giver_name": "Maren Halvorsen"
            }],
            "completed": []
        }));
        st.open = true;
        st.tab = QuestTab::Active;
        let offer_txt = render_full(&st, &with_offer, Some("ceres"));
        assert!(
            offer_txt.contains("1 quest offer here (Tab -> Available)"),
            "expected Available Here Tab hint:\n{offer_txt}"
        );

        let completed_all: Vec<serde_json::Value> = GUIDED_TOUR_KEYS
            .iter()
            .enumerate()
            .map(|(i, k)| json!({ "key": k, "title": format!("Step {}", i + 1) }))
            .collect();
        let mastered = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": completed_all
        }));
        st.open = true;
        st.tab = QuestTab::Active;
        let master_txt = render_full(&st, &mastered, Some("stickney"));
        assert!(
            master_txt.contains("* Corridor Captain (8/8) *"),
            "expected Corridor Captain mastery card in empty Active tab:\n{master_txt}"
        );
        assert!(
            master_txt.contains("Jobs [p]: +market/jobs"),
            "expected Jobs [p] shortcut in empty Active tab:\n{master_txt}"
        );
        assert_eq!(
            st.handle_key_with_port(Key::Char('p'), &mastered, Some("stickney")),
            QuestOverlayAction::Prefill("+market/jobs".into())
        );
    }

    #[test]
    fn quest_overlay_shows_step6_ore_hold_and_step7_preflight_checks() {
        use ratatui::Terminal;
        use ratatui::backend::TestBackend;

        let step6 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Scan site", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": false, "live_ready": false }
                ]
            }],
            "available": [],
            "completed": []
        }));
        let stow_missing_stores = QuestStowageTelemetry {
            cargo_kg: 2000,
            propellant_kg: 12_000,
            provisions_days: 0,
            passages: Passages::hops(12_000, 0),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 2)],
        };
        let (ore_txt, ore_ready) =
            QuestsSnapshot::hold_readiness_line_for(&step6.active[0], &stow_missing_stores)
                .expect("expected Step 3 ore hold readiness");
        assert!(ore_ready);
        assert_eq!(ore_txt, "[ORE HOLD READY] CARBON ORE: 2/1 t");

        let step7 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[4],
                "title": "Deliver Your Mined Ore to Market",
                "checkpoints": [{
                    "id": "sell_carbon_ore",
                    "title": "Sell 1t carbon_ore at Stickney Yards",
                    "instructions": "Fly to Stickney Yards (+ship/plan stickney) and +market/sell carbon_ore.",
                    "checked": false,
                    "live_ready": false
                }]
            }],
            "available": [],
            "completed": []
        }));
        let st = QuestOverlayState {
            open: true,
            tab: QuestTab::Active,
            ..Default::default()
        };
        let render_with = |snap: &QuestsSnapshot, stow: &QuestStowageTelemetry| -> String {
            let backend = TestBackend::new(120, 28);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| render_quest_overlay_with_stowage(f, f.area(), &st, snap, Some(stow)))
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

        let txt_missing = render_with(&step7, &stow_missing_stores);
        assert!(
            txt_missing.contains("[PROVISIONS SHORT] Fuel 12/1 t · Provisions 0/1 d"),
            "expected Step 4 missing provisions warning in overlay:\n{txt_missing}"
        );
        assert!(
            txt_missing.contains("Stickney Yards"),
            "expected Stickney Yards destination in overlay:\n{txt_missing}"
        );

        let stow_ready = QuestStowageTelemetry {
            provisions_days: 15,
            passages: Passages::hops(12_000, 15),
            ..stow_missing_stores
        };
        let txt_ok = render_with(&step7, &stow_ready);
        assert!(
            txt_ok.contains("[READY TO LEAVE] Fuel 12/1 t · Provisions 15/1 d"),
            "expected Step 4 pre-flight line in overlay:\n{txt_ok}"
        );

        // The overlay, the rail and the sheet show the badge, and none of them in green.
        let mut term = Terminal::new(TestBackend::new(120, 28)).expect("terminal");
        let ready = Some(&stow_ready);
        term.draw(|f| render_quest_overlay_with_stowage(f, f.area(), &st, &step7, ready))
            .expect("draw");
        assert_ready_to_leave(term.backend().buffer());
        assert_rail_and_sheet_ready(&step7, &stow_ready);
    }

    #[test]
    fn quest_tracker_shows_cross_port_preflight_and_mastery_jobs_hint() {
        let step7 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[4],
                "title": "Deliver Your Mined Ore to Market",
                "checkpoints": [{
                    "id": "sell_carbon_ore",
                    "title": "Sell 1t carbon_ore at Stickney Yards",
                    "instructions": "Fly to Stickney Yards (+ship/plan stickney) and +market/sell carbon_ore.",
                    "checked": false,
                    "live_ready": false
                }]
            }],
            "available": [],
            "completed": []
        }));
        let stow_missing = QuestStowageTelemetry {
            cargo_kg: 2000,
            propellant_kg: 12_000,
            provisions_days: 0,
            passages: Passages::hops(12_000, 0),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 2)],
        };
        let lines =
            render_quest_tracker_lines_full(&step7, None, None, Some(&stow_missing), Some("ceres"));
        let joined = lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            joined.contains(
                "[PROVISIONS SHORT] Fuel 12/1 t · Provisions 0/1 d (1 d short) → Stickney Yards"
            ),
            "expected tracker pre-flight warning:\n{joined}"
        );

        let completed_all: Vec<serde_json::Value> = GUIDED_TOUR_KEYS
            .iter()
            .enumerate()
            .map(|(i, k)| json!({ "key": k, "title": format!("Step {}", i + 1) }))
            .collect();
        let mastered = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": completed_all
        }));
        let m_lines =
            render_quest_tracker_lines_full(&mastered, None, None, None, Some("stickney"));
        let m_joined = m_lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            m_joined.contains("Corridor Captain (8/8)"),
            "expected mastery tracker header:\n{m_joined}"
        );
        assert!(
            m_joined.contains("Jobs: +market/jobs"),
            "expected mastery tracker Jobs hint:\n{m_joined}"
        );
    }

    #[test]
    fn quest_sheet_shows_hold_preflight_and_mastery_jobs_hint() {
        let step7 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[4],
                "title": "Deliver Your Mined Ore to Market",
                "next_step": "Restock fuel and provisions, then sail to Stickney Yards.",
                "checkpoints": [{
                    "id": "sell_carbon_ore",
                    "title": "Sell 1t carbon_ore at Stickney Yards",
                    "instructions": "Fly to Stickney Yards (+ship/plan stickney) and +market/sell carbon_ore.",
                    "checked": false,
                    "live_ready": false
                }]
            }],
            "available": [],
            "completed": []
        }));
        let stow_missing = QuestStowageTelemetry {
            cargo_kg: 2000,
            propellant_kg: 12_000,
            provisions_days: 0,
            passages: Passages::hops(12_000, 0),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 2)],
        };
        let sheet_lines = render_quest_sheet_lines_with_stowage(&step7, None, Some(&stow_missing));
        let joined = sheet_lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            joined.contains("[HOLD READY] CARBON ORE: 2/1 u"),
            "expected hold readiness on sheet:\n{joined}"
        );
        assert!(
            joined.contains(
                "[PROVISIONS SHORT] Fuel 12/1 t · Provisions 0/1 d (1 d short) → Stickney Yards"
            ),
            "expected pre-flight readiness on sheet:\n{joined}"
        );

        let completed_all: Vec<serde_json::Value> = GUIDED_TOUR_KEYS
            .iter()
            .enumerate()
            .map(|(i, k)| json!({ "key": k, "title": format!("Step {}", i + 1) }))
            .collect();
        let mastered = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": completed_all
        }));
        let m_lines = render_quest_sheet_lines_with_stowage(&mastered, None, None);
        let m_joined = m_lines
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            m_joined.contains("Corridor Captain"),
            "expected Corridor Captain header on sheet:\n{m_joined}"
        );
        assert!(
            m_joined.contains("Guided Tour Complete (8/8)"),
            "expected Guided Tour Complete line on sheet:\n{m_joined}"
        );
        assert!(
            m_joined.contains("Jobs Board: +market/jobs"),
            "expected Jobs Board pointer on sheet:\n{m_joined}"
        );
    }

    #[test]
    fn quest_tracker_shows_step6_prospecting_prep_and_hides_when_ready() {
        let pre_scan = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Complete a surface scan", "checked": false, "live_ready": false },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon ore", "checked": false, "live_ready": false }
                ]
            }],
            "available": [],
            "completed": []
        }));
        let pre_txt = render_quest_tracker_lines_full(&pre_scan, None, None, None, None)
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            pre_txt.contains("Prep: +license | +tv/lease | +chart/ground"),
            "expected Step 3 pre-scan prep hint in tracker:\n{pre_txt}"
        );

        let mid_mine = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Complete a surface scan", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon ore", "checked": false, "live_ready": false }
                ]
            }],
            "available": [],
            "completed": []
        }));
        let mid_txt = render_quest_tracker_lines_full(&mid_mine, None, None, None, None)
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            mid_txt.contains("Prep: +chart/ground | Recover: +tv/1 recover go"),
            "expected Step 3 mid-mining recover hint in tracker:\n{mid_txt}"
        );

        let ready = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "ready_to_finish": true,
                "can_finish_now": true,
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Complete a surface scan", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon ore", "checked": true, "live_ready": true }
                ]
            }],
            "available": [],
            "completed": []
        }));
        let ready_txt = render_quest_tracker_lines_full(&ready, None, None, None, None)
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(
            !ready_txt.contains("Prep: +license"),
            "prep hint must hide once ready to turn in:\n{ready_txt}"
        );
    }

    #[test]
    fn canonical_guided_onboarding_pack_e2e_walkthrough() {
        let raw_pack: serde_json::Value = serde_json::from_str(include_str!(
            "../../../tacsim/content/quests/guided_onboarding.json"
        ))
        .expect("parse canonical guided_onboarding.json");
        let pack_id = raw_pack["manifest"]["id"].as_str().expect("pack id");
        assert_eq!(pack_id, "tacsim.quests.guided_onboarding");

        let maren = &raw_pack["entries"]["npc.maren_halvorsen"]["def"];
        assert_eq!(maren["name"].as_str(), Some("Maren Halvorsen"));
        assert_eq!(maren["room"].as_str(), Some("room.c03_arrivals"));

        let entry_names = [
            "quest.guide_01_coop_enroll",
            "quest.guide_05_refit_prospector",
            "quest.guide_08_preflight",
            "quest.guide_06_surface_mining",
            "quest.guide_07_sell_mined_ore",
            "quest.guide_02_provisions_fuel",
            "quest.guide_03_metals_delivery",
            "quest.guide_04_return_haul",
        ];

        for (idx, name) in entry_names.iter().enumerate() {
            let full_key = format!("{pack_id}/{name}");
            assert_eq!(GUIDED_TOUR_KEYS[idx], full_key);
            let def = &raw_pack["entries"][name]["def"];
            assert_eq!(def["category"].as_str(), Some("guided"));
            assert_eq!(def["allow_restart"].as_bool(), Some(true));
        }

        let make_active = |name: &str,
                           giver: &str,
                           turn_in: &str,
                           checked_ids: &[&str],
                           ready: bool,
                           can_finish: bool|
         -> serde_json::Value {
            let def = &raw_pack["entries"][name]["def"];
            let cps_raw = def["checkpoints"].as_array().expect("checkpoints");
            let cps: Vec<serde_json::Value> = cps_raw
                .iter()
                .map(|cp| {
                    let id = cp["id"].as_str().unwrap_or("");
                    let done = checked_ids.contains(&id);
                    json!({
                        "id": id,
                        "title": cp["title"].as_str().unwrap_or(""),
                        "instructions": cp["instructions"].as_str().unwrap_or(""),
                        "room_entry": cp["room_entry"].as_str().unwrap_or(""),
                        "checked": done,
                        "live_ready": done,
                        "objective": cp["objective"]
                    })
                })
                .collect();
            let next_room = cps
                .iter()
                .find(|c| !c["checked"].as_bool().unwrap_or(false))
                .or_else(|| cps.last())
                .and_then(|c| c["room_entry"].as_str())
                .unwrap_or("");
            json!({
                "key": format!("{pack_id}/{name}"),
                "title": def["title"].as_str().unwrap_or(""),
                "category": "guided",
                "introduction": def["introduction"].as_str().unwrap_or(""),
                "reward_summary": def["reward_summary"].as_str().unwrap_or(""),
                "giver_name": giver,
                "turn_in_name": turn_in,
                "allow_restart": true,
                "ready_to_finish": ready,
                "can_finish_now": can_finish,
                "turn_in_here": can_finish,
                "next_room_entry": next_room,
                "checkpoints": cps
            })
        };

        let mut milestones = QuestMilestoneTracker::default();
        let mut completed: Vec<serde_json::Value> = Vec::new();

        // 0. Spawn hydration at Ceres Arrivals -> Maren Halvorsen [!] offer, 0 milestones
        let spawn = frame_with_marks(&json!({
            "schema": 1,
            "room_name": "Port Watch Arrivals",
            "marks": [{
                "npc_id": "#42",
                "npc_name": "Maren Halvorsen",
                "marker": "available",
                "quest_key": GUIDED_TOUR_KEYS[0],
                "title": raw_pack["entries"][entry_names[0]]["def"]["title"]
            }],
            "available": [{
                "key": GUIDED_TOUR_KEYS[0],
                "title": raw_pack["entries"][entry_names[0]]["def"]["title"],
                "category": "guided",
                "giver_name": "Maren Halvorsen",
                "allow_restart": true,
                "accept_cmd": "+quest/accept #42=tok1"
            }],
            "active": [],
            "completed": []
        }));
        assert!(milestones.observe(&spawn).is_empty());
        assert_eq!(
            spawn.guided_tour_progress().map(|p| (p.completed, p.total)),
            Some((0, 8))
        );

        // 1. Step 1: accept -> abandon (opt-out clean, restartable) -> re-accept -> complete
        let s1 = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[0], "Maren Halvorsen", "Ilse Oduya-Brandt", &[], false, false)],
            "available": [],
            "completed": completed
        }));
        let m1 = milestones.observe(&s1);
        assert_eq!(m1.len(), 1);
        assert_eq!(m1[0].kind, QuestMilestoneKind::Accepted);
        assert_eq!(
            QuestsSnapshot::suggested_action_for(&s1.active[0]).map(|a| a.command),
            Some("+coop/enroll ".to_string())
        );

        let s1_abandoned = parse_frame(
            &json!({ "schema": 1, "active": [], "available": [], "completed": completed }),
        );
        let m_ab = milestones.observe(&s1_abandoned);
        assert_eq!(m_ab.len(), 1);
        assert_eq!(m_ab[0].kind, QuestMilestoneKind::Abandoned);
        assert!(m_ab[0].restartable);
        assert!(s1_abandoned.next_guided_offer().is_none());

        milestones.observe(&s1);
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[0], "title": s1.active[0].title }));
        let after_s1 = parse_frame(
            &json!({ "schema": 1, "active": [], "available": [], "completed": completed }),
        );
        let m_s1_done = milestones.observe(&after_s1);
        assert_eq!(m_s1_done[0].kind, QuestMilestoneKind::Completed);
        assert!(!m_s1_done[0].tour_all_done);
        assert_eq!(after_s1.next_guided_offer().map(|o| o.step), Some(2));

        // 2. Step 2: Dray-P refit empty-hold check (propellant OK)
        let s5 = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[1], "Ilse Oduya-Brandt", "Rosalind Qureshi-Mbeki", &[], false, false)],
            "available": [],
            "completed": completed
        }));
        milestones.observe(&s5);
        assert_eq!(
            QuestsSnapshot::suggested_action_for(&s5.active[0]).map(|a| a.command),
            Some("+coop/refit prospector".to_string())
        );
        let s5_blocked = QuestStowageTelemetry {
            cargo_kg: 2000,
            propellant_kg: 15_000,
            provisions_days: 8,
            passages: Passages::hops(15_000, 8),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 2)],
        };
        assert_eq!(
            QuestsSnapshot::hold_readiness_line_for(&s5.active[0], &s5_blocked).map(|(_, ok)| ok),
            Some(false)
        );
        let s5_clear = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 15_000,
            provisions_days: 0,
            passages: Passages::hops(15_000, 0),
            cargo_lots: vec![],
        };
        assert_eq!(
            QuestsSnapshot::hold_readiness_line_for(&s5.active[0], &s5_clear).map(|(_, ok)| ok),
            Some(true)
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[1], "title": s5.active[0].title }));

        // 3. Step 3: Surface mining prep -> bay/bridge routing -> [ORE HOLD READY] -> Ceres return
        let s6_pre = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[3], "Rosalind Qureshi-Mbeki", "Rosalind Qureshi-Mbeki", &[], false, false)],
            "available": [],
            "completed": completed
        }));
        milestones.observe(&s6_pre);
        let m6 = s6_pre.surface_mining_status(None).expect("step 6 mining");
        assert_eq!(m6.target_ore_slug, "carbon_ore");
        assert_eq!(m6.recommended_family, "carbon");
        assert_eq!(
            m6.prep_hint_line(),
            "Prep: +license | +tv/lease | +chart/ground"
        );
        assert_eq!(
            s6_pre.active_ship_target_compartment_for_location(None, Some("ceres"), false),
            Some("bridge")
        );
        assert_eq!(
            s6_pre.active_ship_target_compartment_for_location(None, None, true),
            Some("bay")
        );

        let s6_post = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(
                entry_names[3],
                "Rosalind Qureshi-Mbeki",
                "Rosalind Qureshi-Mbeki",
                &["scan_landing_site", "sound_mineral_pocket", "mine_carbon_ore"],
                true,
                false
            )],
            "available": [],
            "completed": completed
        }));
        assert_eq!(
            s6_post.active_ship_target_compartment_for_location(None, None, true),
            Some("bridge")
        );
        assert_eq!(
            s6_post.active_destination_port(None).map(|d| d.port_id),
            Some("ceres".to_string())
        );
        let ore_stow = QuestStowageTelemetry {
            cargo_kg: 1000,
            propellant_kg: 10_000,
            provisions_days: 6,
            passages: Passages::hops(10_000, 6),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        let (ore_line, ore_ok) =
            QuestsSnapshot::hold_readiness_line_for(&s6_post.active[0], &ore_stow)
                .expect("step 6 ore hold");
        assert!(ore_ok && ore_line.contains("[ORE HOLD READY]"));
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[3], "title": s6_pre.active[0].title }));

        // 4. Step 4: Sell carbon_ore at Ceres, where the ship already is
        let s7 = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[4], "Rosalind Qureshi-Mbeki", "Ilse Oduya-Brandt", &[], false, false)],
            "available": [],
            "completed": completed
        }));
        milestones.observe(&s7);
        let s7_need = s7.active_trade_need(None).expect("step 7 trade need");
        assert_eq!(s7_need.commodity_slug, "carbon_ore");
        assert!(!s7_need.wants_buy && s7_need.wants_sell);
        assert_eq!(
            s7.active_destination_port(None).map(|d| d.port_id),
            Some("ceres".to_string())
        );
        assert_eq!(
            QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                &s7.active[0],
                Some(&ore_stow),
                Some("ceres")
            )
            .map(|a| a.label),
            Some("Sell Cargo (+market/list)".to_string())
        );
        assert!(
            QuestsSnapshot::preflight_readiness_line_for_port(
                &s7.active[0],
                &ore_stow,
                Some("ceres")
            )
            .is_none()
        );
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[4], "title": s7.active[0].title }));

        // 5. Step 5: provisions (10) & propellant (5t) hold readiness
        let s2 = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[5], "Ilse Oduya-Brandt", "Ilse Oduya-Brandt", &[], false, false)],
            "available": [],
            "completed": completed
        }));
        milestones.observe(&s2);
        let s2_slugs: Vec<String> = s2
            .active_trade_needs(None)
            .into_iter()
            .map(|n| n.commodity_slug)
            .collect();
        assert_eq!(s2_slugs, vec!["provisions", "propellant"]);
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[5], "title": s2.active[0].title }));

        // 6. Step 6: the metals are bought first, and then delivered
        let s3 = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[6], "Ilse Oduya-Brandt", "Jonas Achterberg-Nkemelu", &[], false, false)],
            "available": [],
            "completed": completed
        }));
        milestones.observe(&s3);
        let s3_need = s3.active_trade_need(None).expect("step 3 trade need");
        assert_eq!(s3_need.commodity_slug, "metals");
        assert_eq!(s3_need.target_quantity, 60);
        assert!(s3_need.wants_buy && !s3_need.wants_sell);
        let s3_empty = QuestStowageTelemetry {
            cargo_kg: 0,
            cargo_lots: vec![],
            ..ore_stow.clone()
        };
        assert_eq!(
            QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                &s3.active[0],
                Some(&s3_empty),
                Some("ceres")
            )
            .map(|a| a.label),
            Some("Buy Cargo (+market/list)".to_string())
        );
        assert_eq!(
            QuestsSnapshot::hold_readiness_line_for(&s3.active[0], &s3_empty),
            Some(("[HOLD] METALS: 0/60 u".to_string(), false))
        );
        let s3_bought = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[6], "Ilse Oduya-Brandt", "Jonas Achterberg-Nkemelu", &["buy_metals"], false, false)],
            "available": [],
            "completed": completed
        }));
        let s3_sale = s3_bought.active_trade_need(None).expect("metals to sell");
        assert_eq!(s3_sale.commodity_slug, "metals");
        assert_eq!(s3_sale.target_quantity, 60);
        assert!(s3_sale.wants_sell);
        assert_eq!(
            s3.active_destination_port(None).map(|d| d.port_id),
            Some("stickney".to_string())
        );
        let s3_dry = QuestStowageTelemetry {
            cargo_kg: 60_000,
            propellant_kg: 12_000,
            provisions_days: 0,
            passages: Passages::hops(12_000, 0),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 60)],
        };
        assert_eq!(
            QuestsSnapshot::preflight_readiness_line_for(&s3_bought.active[0], &s3_dry)
                .map(|(_, ok)| ok),
            Some(false)
        );
        let s3_ok = QuestStowageTelemetry {
            provisions_days: 15,
            passages: Passages::hops(12_000, 15),
            ..s3_dry
        };
        assert_eq!(
            QuestsSnapshot::preflight_readiness_line_for(&s3_bought.active[0], &s3_ok)
                .map(|(_, ok)| ok),
            Some(true)
        );

        completed.push(json!({ "key": GUIDED_TOUR_KEYS[6], "title": s3.active[0].title }));

        // 7. Step 7: industrial_parts Stickney -> Ceres
        let s4 = parse_frame(&json!({
            "schema": 1,
            "active": [make_active(entry_names[7], "Jonas Achterberg-Nkemelu", "Ilse Oduya-Brandt", &[], false, false)],
            "available": [],
            "completed": completed
        }));
        milestones.observe(&s4);
        assert_eq!(
            s4.active_trade_need(None).map(|n| n.commodity_slug),
            Some("industrial_parts".to_string())
        );
        assert_eq!(
            s4.active_destination_port(None).map(|d| d.port_id),
            Some("ceres".to_string())
        );
        // Complete Step 7 -> 8/8 Corridor Captain graduation milestone + Jobs Board pointer
        completed.push(json!({ "key": GUIDED_TOUR_KEYS[7], "title": s4.active[0].title }));
        let done_all = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": completed
        }));
        let m_final = milestones.observe(&done_all);
        assert_eq!(m_final.len(), 1);
        assert_eq!(m_final[0].kind, QuestMilestoneKind::Completed);
        assert!(m_final[0].tour_all_done);
        assert!(done_all.guided_tour_progress().is_some_and(|p| p.all_done));
        assert!(done_all.next_guided_offer().is_none());
        let sheet_txt = render_quest_sheet_lines_with_stowage(&done_all, None, None)
            .iter()
            .map(ToString::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        assert!(sheet_txt.contains("Corridor Captain") && sheet_txt.contains("+market/jobs"));
    }

    #[test]
    fn step5_active_objective_room_with_stowage_routes_exchange_chandlery_then_registry() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": "quest.guide_05_refit_prospector",
                "title": "Refit the Dray-P",
                "category": "onboarding",
                "next_room_entry": "room.c05_registry",
                "next_room_name": "Co-op Registry",
                "next_step": "Empty hold and run +coop/refit prospector",
                "checkpoints": [{
                    "id": "refit",
                    "title": "Refit Dray-P at Registry",
                    "instructions": "Empty cargo and provisions, then run +coop/refit prospector",
                    "room_entry": "room.c05_registry",
                    "checked": false
                }]
            }],
            "available": [],
            "completed": []
        }));

        let with_cargo_and_stores = QuestStowageTelemetry {
            cargo_kg: 2000,
            propellant_kg: 5000,
            provisions_days: 10,
            passages: Passages::hops(5000, 10),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 2)],
        };
        assert_eq!(
            snap.active_objective_room_with_stowage(None, Some(&with_cargo_and_stores)),
            Some(("room.c07_exchange".to_string(), false))
        );

        let stores_only = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 5000,
            provisions_days: 6,
            passages: Passages::hops(5000, 6),
            cargo_lots: vec![],
        };
        assert_eq!(
            snap.active_objective_room_with_stowage(None, Some(&stores_only)),
            Some(("room.c05_registry".to_string(), false))
        );

        let cleared_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 5000,
            provisions_days: 0,
            passages: Passages::hops(5000, 0),
            cargo_lots: vec![],
        };
        assert_eq!(
            snap.active_objective_room_with_stowage(None, Some(&cleared_hold)),
            Some(("room.c05_registry".to_string(), false))
        );
    }

    #[test]
    fn step2_active_objective_room_with_stowage_routes_chandlery_exchange_then_registry() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Tanks",
                "category": "guided",
                "next_room_entry": "room.c08_chandlery",
                "next_room_name": "Co-op Chandlery",
                "checkpoints": [
                    {
                        "id": "buy_provisions",
                        "title": "Buy at least 10 provisions at Ceres Co-op Chandlery",
                        "instructions": "Buy 10 provisions.",
                        "room_entry": "room.c08_chandlery",
                        "room_name": "Co-op Chandlery",
                        "checked": false
                    },
                    {
                        "id": "buy_propellant",
                        "title": "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
                        "instructions": "Buy 5 tonnes of propellant.",
                        "room_entry": "room.c07_exchange",
                        "room_name": "Exchange Hall",
                        "checked": false
                    }
                ]
            }],
            "available": [],
            "completed": []
        }));

        let empty = QuestStowageTelemetry::default();
        assert_eq!(
            snap.active_objective_room_with_stowage(None, Some(&empty)),
            Some(("room.c08_chandlery".to_string(), false))
        );

        let prov_done = QuestStowageTelemetry {
            provisions_days: 10,
            passages: Passages::hops(0, 10),
            propellant_kg: 0,
            ..Default::default()
        };
        assert_eq!(
            snap.active_objective_room_with_stowage(None, Some(&prov_done)),
            Some(("room.c07_exchange".to_string(), false))
        );

        let both_done = QuestStowageTelemetry {
            provisions_days: 10,
            passages: Passages::hops(5_000, 10),
            propellant_kg: 5_000,
            ..Default::default()
        };
        assert_eq!(
            snap.active_objective_room_with_stowage(None, Some(&both_done)),
            Some(("room.c05_registry".to_string(), false))
        );
    }

    #[test]
    fn completed_tab_shows_next_guided_step_and_7of7_jobs_board_p_shortcut() {
        use ratatui::{Terminal, backend::TestBackend};
        let render_completed =
            |st: &QuestOverlayState, snap: &QuestsSnapshot, port: Option<&str>| -> String {
                let backend = TestBackend::new(110, 24);
                let mut term = Terminal::new(backend).expect("terminal");
                term.draw(|f| {
                    render_quest_overlay_full(f, f.area(), st, snap, None, port);
                })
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

        // 1. Mid-tour (Steps 1-6 completed, 0 active, at Ceres -> Next Guided Step 8/8 at Stickney)
        let mid_snap = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "First Papers", "turn_in_name": "Ilse", "completion": "Done 1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Refit" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Mine" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Sell Ore" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "Locker & Tanks", "turn_in_name": "Ilse", "completion": "Done 2" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "Metals Run", "turn_in_name": "Jonas", "completion": "Done 3" }
            ]
        }));
        let mut st = QuestOverlayState::default();
        st.open_tab_index(QuestTab::Completed, 0);
        let mid_txt = render_completed(&st, &mid_snap, Some("ceres"));
        assert!(
            mid_txt.contains("Next Guided (8/8)") && mid_txt.contains("Sail -> Stickney Yards"),
            "expected Step 8/8 continuation on Completed tab:\n{mid_txt}"
        );
        let act_sail = st.handle_key_with_port(Key::Char('p'), &mid_snap, Some("ceres"));
        assert_eq!(
            act_sail,
            QuestOverlayAction::Prefill("+ship/plan stickney".into())
        );
        assert!(!st.open);

        // 2. Full 8/8 completion -> Corridor Captain Jobs Board `p` shortcut
        let done_snap = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": GUIDED_TOUR_KEYS.iter().enumerate().map(|(i, k)| json!({
                "key": k,
                "title": format!("Step {}", i + 1),
                "turn_in_name": "Contact",
                "completion": "Done"
            })).collect::<Vec<_>>()
        }));
        st.open_tab_index(QuestTab::Completed, 0);
        let done_txt = render_completed(&st, &done_snap, Some("stickney"));
        assert!(
            done_txt.contains("Jobs Board: press p (+market/jobs)"),
            "expected Jobs Board prompt on Completed tab:\n{done_txt}"
        );
        let act_jobs = st.handle_key_with_port(Key::Char('p'), &done_snap, Some("stickney"));
        assert_eq!(act_jobs, QuestOverlayAction::Prefill("+market/jobs".into()));
        assert!(!st.open);
    }

    #[test]
    fn tracker_and_overlay_render_live_per_checkpoint_stowage_and_refit_badges() {
        use ratatui::{Terminal, backend::TestBackend};
        let render_overlay = |st: &QuestOverlayState,
                              snap: &QuestsSnapshot,
                              stowage: &QuestStowageTelemetry|
         -> String {
            let backend = TestBackend::new(110, 26);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| {
                render_quest_overlay_full(f, f.area(), st, snap, Some(stowage), Some("ceres"));
            })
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

        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [
                {
                    "key": GUIDED_TOUR_KEYS[5],
                    "title": "Stock the Locker and Tanks",
                    "checkpoints": [
                        {
                            "id": "buy_provisions",
                            "title": "Buy 10 provisions",
                            "instructions": "Buy 10 provisions at Chandlery.",
                            "room_name": "Co-op Chandlery",
                            "checked": false,
                            "live_ready": false
                        },
                        {
                            "id": "buy_propellant",
                            "title": "Buy 5t propellant",
                            "instructions": "Buy 5t propellant at Exchange.",
                            "room_name": "Exchange Hall",
                            "checked": false,
                            "live_ready": false
                        }
                    ]
                },
                {
                    "key": GUIDED_TOUR_KEYS[1],
                    "title": "Refit the Dray for Surface Mining",
                    "checkpoints": [
                        {
                            "id": "refit_dray_p",
                            "title": "Refit your Dray into a Dray-P prospector",
                            "instructions": "Run +coop/refit prospector at Registry.",
                            "room_name": "Registry",
                            "checked": false,
                            "live_ready": false
                        }
                    ]
                }
            ]
        }));

        // 1. 10d provisions stowed + 2t propellant partial + 2t cargo -> Step 5 shows [STOWED] and [2/5t]; Step 2 shows [CLEAR HOLD]
        let stow_partial = QuestStowageTelemetry {
            cargo_kg: 2_000,
            propellant_kg: 2_000,
            provisions_days: 10,
            passages: Passages::hops(2_000, 10),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 2)],
        };
        let tracker_lines = render_quest_tracker_lines_with_route_and_stowage(
            &snap,
            Some(GUIDED_TOUR_KEYS[5]),
            None,
            Some(&stow_partial),
        );
        let tracker_txt: String = tracker_lines
            .iter()
            .map(|l| l.to_string())
            .collect::<Vec<_>>()
            .join("\n");
        assert!(tracker_txt.contains("[STOWED]"), "{tracker_txt}");
        assert!(tracker_txt.contains("[2/5t]"), "{tracker_txt}");

        let mut st = QuestOverlayState::default();
        st.open_tab_index(QuestTab::Active, 0);
        let ov_step2 = render_overlay(&st, &snap, &stow_partial);
        assert!(ov_step2.contains("[STOWED]"), "{ov_step2}");
        assert!(ov_step2.contains("[2/5t]"), "{ov_step2}");

        st.open_tab_index(QuestTab::Active, 1);
        let ov_step5_blocked = render_overlay(&st, &snap, &stow_partial);
        assert!(
            ov_step5_blocked.contains("[CLEAR HOLD]"),
            "{ov_step5_blocked}"
        );

        // 2. Empty cargo (provisions & propellant stay aboard) -> Step 2 flips to [HOLD CLEAR]
        let stow_clear = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 8_000,
            provisions_days: 10,
            passages: Passages::hops(8_000, 10),
            cargo_lots: vec![],
        };
        let ov_step5_clear = render_overlay(&st, &snap, &stow_clear);
        assert!(ov_step5_clear.contains("[HOLD CLEAR]"), "{ov_step5_clear}");
        assert!(!ov_step5_clear.contains("[CLEAR HOLD]"), "{ov_step5_clear}");
    }

    #[test]
    fn suggested_action_adapts_to_live_stowage_on_steps_3_5_and_6() {
        let mut snap = parse_frame(&json!({
            "schema": 1,
            "active": [
                {
                    "key": GUIDED_TOUR_KEYS[6],
                    "title": "Metals Down the Corridor",
                    "next_room_entry": "room.p07_receiving",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Buy 5t metals and deliver to Stickney Yards",
                        "instructions": "Buy 5t metals then +ship/plan stickney and sell.",
                        "checked": false,
                        "live_ready": false
                    }]
                },
                {
                    "key": GUIDED_TOUR_KEYS[1],
                    "title": "Refit the Dray for Surface Mining",
                    "next_room_entry": "room.c05_registry",
                    "checkpoints": [{
                        "id": "refit_dray_p",
                        "title": "Refit Dray to Dray-P",
                        "instructions": "Run +coop/refit prospector.",
                        "checked": false,
                        "live_ready": false
                    }]
                },
                {
                    "key": GUIDED_TOUR_KEYS[3],
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_pocket", "title": "Sound", "instructions": "+tv/1 sound go", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": true, "live_ready": true }
                    ]
                }
            ]
        }));
        snap.set_rig_out(true);

        let empty_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 8_000,
            provisions_days: 10,
            passages: Passages::hops(8_000, 10),
            cargo_lots: vec![],
        };
        let loaded_metals = QuestStowageTelemetry {
            cargo_kg: 5_000,
            propellant_kg: 8_000,
            provisions_days: 10,
            passages: Passages::hops(8_000, 10),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 5)],
        };
        let clear_refit = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 8_000,
            provisions_days: 0,
            passages: Passages::hops(8_000, 0),
            cargo_lots: vec![],
        };
        let stowed_ore = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 8_000,
            provisions_days: 10,
            passages: Passages::hops(8_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };

        // Step 6: 0t metals -> +market/list; 5t metals -> +ship/plan stickney
        let mut st = QuestOverlayState::default();
        st.open_tab_index(QuestTab::Active, 0);
        assert_eq!(
            st.handle_key_full(Key::Char('p'), &snap, Some("ceres"), Some(&empty_hold)),
            QuestOverlayAction::Prefill("+market/list".into())
        );
        st.open_tab_index(QuestTab::Active, 0);
        assert_eq!(
            st.handle_key_full(Key::Char('p'), &snap, Some("ceres"), Some(&loaded_metals)),
            QuestOverlayAction::Prefill("+ship/plan stickney".into())
        );

        // Step 2: 5t cargo -> +market/list; empty cargo (even with 10d stores) -> +coop/refit prospector
        st.open_tab_index(QuestTab::Active, 1);
        assert_eq!(
            st.handle_key_full(Key::Char('p'), &snap, Some("ceres"), Some(&loaded_metals)),
            QuestOverlayAction::Prefill("+market/list".into())
        );
        st.open_tab_index(QuestTab::Active, 1);
        assert_eq!(
            st.handle_key_full(Key::Char('p'), &snap, Some("ceres"), Some(&empty_hold)),
            QuestOverlayAction::Prefill("+coop/refit prospector".into())
        );
        st.open_tab_index(QuestTab::Active, 1);
        assert_eq!(
            st.handle_key_full(Key::Char('p'), &snap, Some("ceres"), Some(&clear_refit)),
            QuestOverlayAction::Prefill("+coop/refit prospector".into())
        );

        // Step 3 post-mine: 0t ore -> +tv/1 recover go; 1t carbon_ore stowed -> +ship/plan ceres
        st.open_tab_index(QuestTab::Active, 2);
        assert_eq!(
            st.handle_key_full(Key::Char('p'), &snap, Some("commons"), Some(&empty_hold)),
            QuestOverlayAction::Prefill("+tv/1 recover go".into())
        );
        st.open_tab_index(QuestTab::Active, 2);
        assert_eq!(
            st.handle_key_full(Key::Char('p'), &snap, Some("commons"), Some(&stowed_ore)),
            QuestOverlayAction::Prefill("+ship/plan ceres".into())
        );
    }

    #[test]
    fn guided_markers_win_equal_urgency_tiebreak_and_show_step_badge_in_status_bar() {
        let snap = frame_with_marks(&json!({
            "schema": 1,
            "marks": [
                {
                    "npc_id": "#88",
                    "npc_name": "Dockside Broker",
                    "marker": "available",
                    "quest_key": "side.errand",
                    "category": "optional"
                },
                {
                    "npc_id": "#42",
                    "npc_name": "Maren Halvorsen",
                    "marker": "available",
                    "quest_key": GUIDED_TOUR_KEYS[0],
                    "category": "guided"
                }
            ],
            "available": [
                {
                    "key": GUIDED_TOUR_KEYS[0],
                    "title": "First Papers at the Registry",
                    "giver_name": "Maren Halvorsen",
                    "category": "guided"
                }
            ]
        }));
        let ordered = snap.prioritized_room_markers();
        assert_eq!(ordered[0].npc_name, "Maren Halvorsen");
        assert_eq!(ordered[1].npc_name, "Dockside Broker");
        let (badge, color) = snap.status_bar_quest_badge().expect("guided offer badge");
        assert_eq!(badge, "[!] Maren Halvorsen: Offer [Step 1/8] (F11)");
        assert_eq!(color, Color::Yellow);

        let turn_in_snap = frame_with_marks(&json!({
            "schema": 1,
            "marks": [
                {
                    "npc_id": "#90",
                    "npc_name": "Side Clerk",
                    "marker": "turn_in",
                    "quest_key": "side.turnin",
                    "category": "optional"
                },
                {
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "turn_in",
                    "quest_key": GUIDED_TOUR_KEYS[5],
                    "category": "guided"
                }
            ]
        }));
        let (ti_badge, ti_color) = turn_in_snap
            .status_bar_quest_badge()
            .expect("guided turn-in badge");
        assert_eq!(ti_badge, "[?] Ilse Oduya-Brandt: Turn-In [Step 6/8] (F11)");
        assert_eq!(ti_color, Color::Green);
    }

    #[test]
    fn a_passage_that_is_done_and_paid_sends_the_captain_home_to_record_it() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": "tacsim.quests.safe_passage/quest.ma_safe_passage",
                "title": "See her safely there",
                "next_step": "Record this step at The Slack Line, Ceres Freeport (+quest/check)",
                "next_room_entry": "room.c10_slack_line",
                "next_room_name": "The Slack Line",
                "checkpoints": [{
                    "id": "paid_arrival",
                    "title": "Bring Nadia to Stickney and settle the fare",
                    "instructions": "Read +ship/plan stickney and prepare your ship. Then return to Ma in the Slack Line.",
                    "room_entry": "room.c10_slack_line",
                    "checked": false,
                    "live_ready": true
                }]
            }],
            "available": [],
            "completed": []
        }));
        let port = snap.active_destination_port(None).map(|dest| dest.port_id);
        assert_eq!(port.as_deref(), Some("ceres"));
        assert_eq!(
            snap.active_objective_room(None),
            Some(("room.c10_slack_line".to_owned(), false))
        );
        let action = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            &snap.active[0],
            None,
            Some("stickney"),
        );
        assert_eq!(
            action.map(|a| a.command).as_deref(),
            Some("+ship/plan ceres")
        );
    }

    #[test]
    fn render_quest_sheet_lines_shows_stowage_aware_next_cmd_cargo_preflight_and_rig_recovery() {
        let join = |lines: Vec<Line<'static>>| -> String {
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

        // 1. Step 6 with fuel & provisions OK but 0/5 metals -> [CARGO MISSING] + Buy Cargo (+market/list)
        let step3 = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "S1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "S2" }
            ],
            "active": [{
                "key": GUIDED_TOUR_KEYS[6],
                "title": "Metals Down the Corridor",
                "next_step": "Buy 5t metals at Ceres Exchange and deliver to Stickney Yards",
                "checkpoints": [{
                    "id": "deliver_metals",
                    "title": "Buy and deliver 5t metals to Stickney Yards",
                    "instructions": "Buy 5t metals (+market/buy metals 5), sail to Stickney Yards (+ship/plan stickney), and sell.",
                    "checked": false,
                    "live_ready": false
                }]
            }],
            "available": []
        }));
        let stow_empty = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![],
        };
        let txt_empty = join(render_quest_sheet_lines_with_stowage(
            &step3,
            None,
            Some(&stow_empty),
        ));
        assert!(txt_empty.contains("[CARGO MISSING]"), "{txt_empty}");
        assert!(txt_empty.contains("✗ metals 0/5"), "{txt_empty}");
        assert!(
            txt_empty.contains("Next Cmd: Buy Cargo (+market/list) [F11 -> p]"),
            "{txt_empty}"
        );

        // 2. Step 6 with 5t metals loaded -> [READY TO LEAVE] + Plan Stickney Yards (+ship/plan stickney)
        let stow_loaded = QuestStowageTelemetry {
            cargo_kg: 5_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 5)],
        };
        let txt_loaded = join(render_quest_sheet_lines_with_stowage(
            &step3,
            None,
            Some(&stow_loaded),
        ));
        assert!(txt_loaded.contains("[READY TO LEAVE]"), "{txt_loaded}");
        assert!(
            txt_loaded.contains("Next Cmd: Plan Stickney Yards (+ship/plan stickney) [F11 -> p]"),
            "{txt_loaded}"
        );

        // 3. Step 3 post-mine with 0t ore stowed -> [RECOVER RIG FIRST] + Recover Rig (+tv/1 recover go)
        let mut step6 = parse_frame(&json!({
            "schema": 1,
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "S1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "S5" }
            ],
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Prospect the Surface",
                "next_room_entry": "room.c07_exchange",
                "next_step": "Recover rig and return carbon_ore to Ceres Exchange",
                "checkpoints": [
                    { "id": "buy_license", "title": "Buy prospecting license", "checked": true, "live_ready": true },
                    { "id": "lease_rig", "title": "Lease mining rig", "checked": true, "live_ready": true },
                    { "id": "scan_site", "title": "Scan site", "checked": true, "live_ready": true },
                    { "id": "sound_pocket", "title": "Sound pocket", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true },
                    { "id": "return_exchange", "title": "Return to Ceres Exchange", "checked": false, "live_ready": false }
                ]
            }],
            "available": []
        }));
        step6.set_rig_out(true);
        let s6_recover_lines =
            render_quest_sheet_lines_with_stowage(&step6, None, Some(&stow_empty));
        let has_red_recover = s6_recover_lines.iter().any(|l| {
            l.spans.iter().any(|s| {
                s.content.contains("[RECOVER RIG FIRST]") && s.style.fg == Some(Color::LightRed)
            })
        });
        assert!(
            has_red_recover,
            "expected LightRed styling on [RECOVER RIG FIRST]"
        );
        let txt_s6_recover = join(s6_recover_lines);
        assert!(
            txt_s6_recover.contains("[RECOVER RIG FIRST] CARBON ORE: 0/1 t (run +tv/1 recover go)"),
            "{txt_s6_recover}"
        );
        assert!(
            txt_s6_recover.contains("Ship Hold: 0.0t cargo | 10t propellant | 10d provisions"),
            "{txt_s6_recover}"
        );
        assert!(
            !txt_s6_recover.contains("[READY TO LEAVE]"),
            "{txt_s6_recover}"
        );
        assert!(
            txt_s6_recover.contains("Next Cmd: Recover Rig (+tv/1 recover go) [F11 -> p]"),
            "{txt_s6_recover}"
        );

        // 4. Step 3 after rig recovery (1t carbon_ore stowed) -> [ORE HOLD READY] + [READY TO LEAVE] + Plan Ceres Freeport
        let stow_ore = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        let txt_s6_ready = join(render_quest_sheet_lines_with_stowage(
            &step6,
            None,
            Some(&stow_ore),
        ));
        assert!(
            txt_s6_ready.contains("[ORE HOLD READY] CARBON ORE: 1/1 t"),
            "{txt_s6_ready}"
        );
        assert!(
            txt_s6_ready.contains("Ship Hold: 1.0t cargo | 10t propellant | 10d provisions"),
            "{txt_s6_ready}"
        );
        assert!(txt_s6_ready.contains("[READY TO LEAVE]"), "{txt_s6_ready}");
        assert!(
            txt_s6_ready.contains("Next Cmd: Plan Ceres Freeport (+ship/plan ceres) [F11 -> p]"),
            "{txt_s6_ready}"
        );

        // 4b. Between guided steps at an off-port station (Step 6 done, standing at Ceres while Step 7 giver Jonas is at Stickney)
        let between_s4 = parse_frame(&json!({
            "schema": 1,
            "completed": GUIDED_TOUR_KEYS[..7].iter().map(|k| json!({ "key": k, "title": k })).collect::<Vec<_>>(),
            "active": [],
            "available": []
        }));
        let txt_offport = join(render_quest_sheet_lines_full(
            &between_s4,
            None,
            None,
            Some("ceres"),
        ));
        assert!(
            txt_offport.contains("Sail: +ship/plan stickney (Stickney Yards) [F11 -> p]"),
            "{txt_offport}"
        );
        let txt_onport = join(render_quest_sheet_lines_full(
            &between_s4,
            None,
            None,
            Some("stickney"),
        ));
        assert!(!txt_onport.contains("Sail: +ship/plan"), "{txt_onport}");

        // 5. Ready-to-turn-in quest here -> shows [?] Ready to turn in here (F11 -> Enter)
        let ready_here = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[5],
                "title": "Stock the Locker and Tanks",
                "ready_to_finish": true,
                "can_finish_now": true,
                "finish_cmd": "+quest/finish #18=tok",
                "checkpoints": []
            }]
        }));
        let txt_ready = join(render_quest_sheet_lines_with_stowage(
            &ready_here,
            None,
            None,
        ));
        assert!(
            txt_ready.contains("[?] Ready to turn in here (F11 -> Enter)"),
            "{txt_ready}"
        );
    }

    #[test]
    fn quest_tracker_and_overlay_guard_step6_preflight_and_hide_stowed_recover_prep() {
        use ratatui::{Terminal, backend::TestBackend};

        let mut snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "ready_to_finish": true,
                "next_room_entry": "room.c07_exchange",
                "next_step": "Recover rig and return carbon_ore to Ceres Exchange",
                "checkpoints": [
                    { "id": "scan_site", "title": "Scan site", "checked": true, "live_ready": true },
                    { "id": "sound_pocket", "title": "Sound pocket", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true },
                    { "id": "return_exchange", "title": "Return to Ceres Freeport", "instructions": "+ship/plan ceres", "room_entry": "room.c07_exchange", "checked": false, "live_ready": false }
                ]
            }],
            "available": [],
            "completed": []
        }));
        snap.set_rig_out(true);

        let stow_unrecovered = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![],
        };
        let stow_stowed = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };

        let render_overlay = |st: &QuestStowageTelemetry| -> String {
            let mut ov = QuestOverlayState::default();
            ov.open_for(&snap);
            let backend = TestBackend::new(110, 36);
            let mut term = Terminal::new(backend).expect("terminal");
            term.draw(|f| render_quest_overlay_full(f, f.area(), &ov, &snap, Some(st), None))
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

        let join_lines = |lines: Vec<Line<'static>>| -> String {
            lines
                .into_iter()
                .map(|l| l.to_string())
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. Post-mine with 0t ore stowed -> suppresses premature [?] & [READY TO LEAVE], keeps [!] + [RECOVER RIG FIRST] + Prep: +tv/1 recover go + live Ship Hold
        assert!(
            QuestsSnapshot::preflight_readiness_line_for(&snap.active[0], &stow_unrecovered)
                .is_none()
        );
        let trk_rec = join_lines(render_quest_tracker_lines_full(
            &snap,
            None,
            None,
            Some(&stow_unrecovered),
            None,
        ));
        assert!(trk_rec.contains("[!] Scan, Sound, and Mine"), "{trk_rec}");
        assert!(!trk_rec.contains("[?] Scan, Sound, and Mine"), "{trk_rec}");
        assert!(trk_rec.contains("[RECOVER RIG FIRST]"), "{trk_rec}");
        assert!(!trk_rec.contains("[READY TO LEAVE]"), "{trk_rec}");
        assert!(trk_rec.contains("+tv/1 recover go"), "{trk_rec}");

        let ov_rec = render_overlay(&stow_unrecovered);
        assert!(ov_rec.contains("[!] Scan, Sound"), "{ov_rec}");
        assert!(ov_rec.contains("[RECOVER RIG FIRST]"), "{ov_rec}");
        assert!(
            ov_rec.contains("Ship Hold: 0.0t cargo | 10t propellant | 10d provisions"),
            "{ov_rec}"
        );
        assert!(!ov_rec.contains("[READY TO LEAVE]"), "{ov_rec}");
        assert!(ov_rec.contains("[PROSPECTING]"), "{ov_rec}");

        // 2. Rig recovered (1t carbon_ore stowed) -> flips to [?] + [ORE HOLD READY] + [READY TO LEAVE] -> Ceres Freeport + updated Ship Hold and hides redundant Recover Rig prep
        let trk_ready = join_lines(render_quest_tracker_lines_full(
            &snap,
            None,
            None,
            Some(&stow_stowed),
            None,
        ));
        assert!(
            trk_ready.contains("[?] Scan, Sound, and Mine"),
            "{trk_ready}"
        );
        assert!(trk_ready.contains("[ORE HOLD READY]"), "{trk_ready}");
        assert!(trk_ready.contains("[READY TO LEAVE]"), "{trk_ready}");
        assert!(trk_ready.contains("Ceres Freeport"), "{trk_ready}");
        assert!(!trk_ready.contains("Prep:"), "{trk_ready}");

        let ov_ready = render_overlay(&stow_stowed);
        assert!(ov_ready.contains("[?] Scan, Sound"), "{ov_ready}");
        assert!(ov_ready.contains("[ORE HOLD READY]"), "{ov_ready}");
        assert!(ov_ready.contains("[READY TO LEAVE]"), "{ov_ready}");
        assert!(
            ov_ready.contains("Ship Hold: 1.0t cargo | 10t propellant | 10d provisions"),
            "{ov_ready}"
        );
        assert!(!ov_ready.contains("[PROSPECTING]"), "{ov_ready}");
    }

    #[test]
    fn ship_compartment_wayfinding_respects_step6_rig_recovery_and_origin_port_procurement() {
        // 1. Step 3 post-mine on surface pad: routes to "bay" while ore is unrecovered (0t in hold),
        // then flips to "bridge" once 1t carbon_ore is stowed in the hold.
        let mut s6_post = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "next_room_entry": "room.c07_exchange",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "room_entry": "room.c07_exchange", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "room_entry": "room.c07_exchange", "checked": true, "live_ready": true }
                ]
            }]
        }));
        s6_post.set_rig_out(true);
        let empty_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![],
        };
        let ore_hold = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        assert_eq!(
            s6_post.active_ship_target_compartment_for_location_with_stowage(
                None,
                None,
                true,
                Some(&empty_hold),
            ),
            Some("bay")
        );
        assert_eq!(
            s6_post.active_ship_target_compartment_for_location_with_stowage(
                None,
                None,
                true,
                Some(&ore_hold),
            ),
            Some("bridge")
        );
        assert_eq!(
            s6_post.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&ore_hold),
            ),
            Some("airlock")
        );

        // 2. Step 6 (buy 5t metals at Ceres -> Stickney): docked at Ceres without metals -> "airlock",
        // docked at unrelated Deimos -> "bridge", docked at Ceres with 5t metals -> "bridge".
        let s3 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[6],
                "title": "Metals Down the Corridor",
                "next_room_entry": "room.p07_receiving",
                "checkpoints": [{
                    "id": "deliver_metals",
                    "title": "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
                    "instructions": "At Ceres Exchange Hall, buy at least 5 tonnes of metals, then fly to Stickney and +market/sell.",
                    "room_entry": "room.p07_receiving",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let partial_metals = QuestStowageTelemetry {
            cargo_kg: 2_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 2)],
        };
        let full_metals = QuestStowageTelemetry {
            cargo_kg: 5_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 5)],
        };
        assert_eq!(
            s3.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&partial_metals),
            ),
            Some("airlock")
        );
        assert_eq!(
            s3.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("deimos"),
                false,
                Some(&partial_metals),
            ),
            Some("bridge")
        );
        assert_eq!(
            s3.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&full_metals),
            ),
            Some("bridge")
        );
    }

    #[test]
    fn quest_sheet_guards_premature_step6_ready_turn_in_until_ore_stowed() {
        let mut step6 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "turn_in_name": "Rosalind Qureshi-Mbeki",
                "next_room_entry": "room.c07_exchange",
                "next_step": "Recover rig and return to Ceres Exchange",
                "ready_to_finish": true,
                "can_finish_now": false,
                "finish_cmd": "+quest/finish #31=tok6",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                    { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                ]
            }],
            "available": [],
            "completed": []
        }));
        step6.set_rig_out(true);
        let empty_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![],
        };
        let ore_hold = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };

        let blocked_lines =
            render_quest_sheet_lines_full(&step6, None, Some(&empty_hold), Some("ceres"));
        let blocked_txt = blocked_lines
            .iter()
            .map(|l| {
                l.spans
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(blocked_txt.contains("[RECOVER RIG FIRST]"), "{blocked_txt}");
        assert!(
            blocked_txt.contains("Next Cmd: Recover Rig (+tv/1 recover go) [F11 -> p]"),
            "{blocked_txt}"
        );
        assert!(
            !blocked_txt.contains(" [READY]"),
            "must suppress premature [READY]:\n{blocked_txt}"
        );
        assert!(
            !blocked_txt.contains("[?] Ready to turn in here"),
            "must suppress premature Ready to turn in here:\n{blocked_txt}"
        );
        assert!(
            !blocked_txt.contains("[READY TO LEAVE]"),
            "must suppress premature [READY TO LEAVE]:\n{blocked_txt}"
        );
        assert!(
            blocked_lines
                .iter()
                .flat_map(|l| l.spans.iter())
                .any(|s| s.content.contains("Recover Rig (+tv/1 recover go)")
                    && s.style.fg == Some(Color::LightRed))
        );

        step6.active[0].can_finish_now = true;
        let ready_lines =
            render_quest_sheet_lines_full(&step6, None, Some(&ore_hold), Some("ceres"));
        let ready_txt = ready_lines
            .iter()
            .map(|l| {
                l.spans
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .collect::<Vec<_>>()
            .join("\n");
        assert!(ready_txt.contains(" [READY]"), "{ready_txt}");
        assert!(
            ready_txt.contains("[?] Ready to turn in here (F11 -> Enter)"),
            "{ready_txt}"
        );
        assert!(!ready_txt.contains("[RECOVER RIG FIRST]"), "{ready_txt}");
    }

    #[test]
    fn milestone_tracker_defers_step6_ready_until_ore_stowed_and_roadmap_guards_badge() {
        let mut tracker = QuestMilestoneTracker::default();
        let empty_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![],
        };
        let ore_hold = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        let pre_mine = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "turn_in_name": "Rosalind Qureshi-Mbeki",
                "next_room_name": "Exchange Hall",
                "ready_to_finish": false,
                "can_finish_now": false,
                "checkpoints": [
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": false, "live_ready": false }
                ]
            }],
            "available": [],
            "completed": []
        }));
        assert!(
            tracker
                .observe_with_stowage(&pre_mine, Some(&empty_hold))
                .is_empty()
        );

        let mut mined_unrecovered = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "turn_in_name": "Rosalind Qureshi-Mbeki",
                "next_room_name": "Exchange Hall",
                "ready_to_finish": true,
                "can_finish_now": false,
                "checkpoints": [
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                ]
            }],
            "available": [],
            "completed": []
        }));
        mined_unrecovered.set_rig_out(true);
        let m1 = tracker.observe_with_stowage(&mined_unrecovered, Some(&empty_hold));
        assert_eq!(m1.len(), 1);
        assert_eq!(m1[0].kind, QuestMilestoneKind::RecoverRig);
        assert!(
            m1[0]
                .notice_text()
                .contains("[QUEST] [Step 4/8] Recover Rig First [!]:"),
            "{}",
            m1[0].notice_text()
        );

        // Roadmap renders bold LightRed [!] 4. Surface Mining instead of premature green [?]
        let roadmap_blocked = mined_unrecovered
            .render_guided_tour_roadmap_line_with_stowage(Some(&empty_hold))
            .expect("roadmap");
        assert!(
            roadmap_blocked.spans.iter().any(|s| {
                s.content.contains("[!] 4. Surface Mining") && s.style.fg == Some(Color::LightRed)
            }),
            "{roadmap_blocked:?}"
        );

        // Once 1t carbon_ore enters hold -> observe_stowage fires deferred Ready & roadmap flips to green [?]
        let m2 = tracker.observe_stowage(&mined_unrecovered, Some(&ore_hold));
        assert_eq!(m2.len(), 1);
        assert_eq!(m2[0].kind, QuestMilestoneKind::Ready);
        assert!(
            m2[0].notice_text().contains("Ready to turn in:"),
            "{}",
            m2[0].notice_text()
        );
        let roadmap_ready = mined_unrecovered
            .render_guided_tour_roadmap_line_with_stowage(Some(&ore_hold))
            .expect("roadmap");
        assert!(
            roadmap_ready.spans.iter().any(|s| {
                s.content.contains("[?] 4. Surface Mining") && s.style.fg == Some(Color::Green)
            }),
            "{roadmap_ready:?}"
        );
    }

    #[test]
    fn quest_tracker_and_overlay_guard_premature_step6_can_finish_now_and_enter_key() {
        let mut snap = parse_frame(&json!({
            "schema": 1,
            "active": [
                {
                    "key": GUIDED_TOUR_KEYS[3],
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "giver_name": "Rosalind Qureshi-Mbeki",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "next_step": "Recover rig and report back",
                    "ready_to_finish": true,
                    "can_finish_now": false,
                    "finish_cmd": "+quest/finish #31=tok6",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                    ]
                },
                {
                    "key": "quest.side_patrol",
                    "title": "Dockside Patrol",
                    "next_room_entry": "room.c03_arrivals",
                    "next_step": "Walk Arrivals",
                    "ready_to_finish": false,
                    "can_finish_now": false,
                    "checkpoints": [
                        { "id": "walk", "title": "Walk", "checked": false, "live_ready": false }
                    ]
                }
            ],
            "available": [],
            "completed": []
        }));
        snap.set_rig_out(true);
        let empty_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![],
        };
        let ore_hold = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        let join = |lines: Vec<Line<'static>>| -> String {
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

        // 1. Tracker with Step 3 tracked & 0t ore stowed -> LightRed Recover Rig cue (NO Complete [?])
        let trk_blocked = render_quest_tracker_lines_full(
            &snap,
            Some(GUIDED_TOUR_KEYS[3]),
            None,
            Some(&empty_hold),
            Some("ceres"),
        );
        let trk_txt = join(trk_blocked);
        assert!(
            trk_txt.contains("F11 -> p: +tv/1 recover go [RECOVER RIG FIRST]"),
            "{trk_txt}"
        );
        assert!(!trk_txt.contains("F11 -> Enter: Complete [?]"), "{trk_txt}");

        // 2. When another quest is tracked, Step 3 with 0t ore stowed must NOT leak into secondary Ready here
        let trk_other = join(render_quest_tracker_lines_full(
            &snap,
            Some("quest.side_patrol"),
            None,
            Some(&empty_hold),
            Some("ceres"),
        ));
        assert!(!trk_other.contains("[?] Ready here:"), "{trk_other}");

        // 3. F11 Overlay detail + footer with 0t ore stowed -> LightRed Recover Rig First, NOT Ready to complete here
        let mut st = QuestOverlayState::default();
        st.open_for(&snap);
        let backend = ratatui::backend::TestBackend::new(100, 28);
        let mut terminal = ratatui::Terminal::new(backend).expect("term");
        terminal
            .draw(|f| {
                render_quest_overlay_full(f, f.area(), &st, &snap, Some(&empty_hold), Some("ceres"))
            })
            .expect("draw overlay");
        let ov_txt: String = terminal
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(ov_txt.contains("[!] Recover Rig First"), "{ov_txt}");
        assert!(
            ov_txt.contains("Enter/p: recover rig (+tv/1 recover go)"),
            "{ov_txt}"
        );
        assert!(!ov_txt.contains("[?] Ready to complete here"), "{ov_txt}");

        // 4. Pressing Enter in F11 Overlay with 0t ore stowed prefills +tv/1 recover go instead of submitting +quest/finish
        let act_blocked = st.handle_key_full(Key::Enter, &snap, Some("ceres"), Some(&empty_hold));
        assert_eq!(
            act_blocked,
            QuestOverlayAction::Prefill("+tv/1 recover go".into())
        );

        // 5. Once 1t carbon_ore is stowed -> Enter submits +quest/finish #31=tok6
        snap.active[0].can_finish_now = true;
        st.open_for(&snap);
        let act_ready = st.handle_key_full(Key::Enter, &snap, Some("ceres"), Some(&ore_hold));
        assert_eq!(
            act_ready,
            QuestOverlayAction::Submit("+quest/finish #31=tok6".into())
        );
    }

    #[test]
    fn status_bar_quest_badge_guards_step6_rig_recovery_until_ore_stowed() {
        let mut snap = frame_with_marks(&json!({
            "schema": 1,
            "room_id": "#19",
            "room_name": "Exchange Hall",
            "marks": [{
                "npc_id": "#31",
                "npc_name": "Rosalind Qureshi-Mbeki",
                "marker": "turn_in",
                "quest_key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "category": "guided"
            }],
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
                "title": "Scan, Sound, and Mine a Landing Site",
                "category": "guided",
                "turn_in_id": "#31",
                "turn_in_name": "Rosalind Qureshi-Mbeki",
                "next_room_entry": "room.c07_exchange",
                "ready_to_finish": true,
                "can_finish_now": false,
                "finish_cmd": "+quest/finish #31=tok6",
                "checkpoints": [
                    { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                    { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                ]
            }],
            "available": [],
            "completed": []
        }));
        snap.set_rig_out(true);

        let empty_hold = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![],
        };
        let ore_hold = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };

        let (blocked_badge, blocked_col) = snap
            .status_bar_quest_badge_with_stowage(Some(&empty_hold))
            .expect("recover rig status bar badge");
        assert_eq!(
            blocked_badge,
            "[!] Recover Rig (+tv/1 recover go) [Step 4/8] (F11)"
        );
        assert_eq!(blocked_col, Color::LightRed);

        snap.active[0].can_finish_now = true;
        let (ready_badge, ready_col) = snap
            .status_bar_quest_badge_with_stowage(Some(&ore_hold))
            .expect("ready turn-in status bar badge");
        assert_eq!(
            ready_badge,
            "[?] Rosalind Qureshi-Mbeki: Turn-In [Step 4/8] (F11)"
        );
        assert_eq!(ready_col, Color::Green);
    }

    #[test]
    fn origin_port_restock_need_and_suggested_action_guide_provisions_and_propellant() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[4],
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
            }],
            "available": [],
            "completed": []
        }));
        let q = &snap.active[0];
        let no_stores = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 0,
            passages: Passages::hops(10_000, 0),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        let no_fuel = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 0,
            provisions_days: 10,
            passages: Passages::hops(0, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        let stocked = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 10,
            passages: Passages::hops(10_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };

        let r_stores = QuestsSnapshot::origin_port_restock_need(q, &no_stores, "ceres")
            .expect("stores restock");
        assert_eq!(r_stores.commodity_slug, "provisions");
        assert_eq!(r_stores.room_entry, "room.c08_chandlery");
        assert_eq!(r_stores.room_name, "Co-op Chandlery");
        let act_stores = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q,
            Some(&no_stores),
            Some("ceres"),
        )
        .expect("stock provisions action");
        assert_eq!(act_stores.label, "Stock Provisions (+market/list)");
        assert_eq!(act_stores.command, "+market/list");

        let r_fuel =
            QuestsSnapshot::origin_port_restock_need(q, &no_fuel, "ceres").expect("fuel restock");
        assert_eq!(r_fuel.commodity_slug, "propellant");
        assert_eq!(r_fuel.room_entry, "room.c07_exchange");
        let act_fuel = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q,
            Some(&no_fuel),
            Some("ceres"),
        )
        .expect("stock propellant action");
        assert_eq!(act_fuel.label, "Stock Propellant (+market/list)");

        // Once stocked -> Plan Stickney Yards
        assert!(QuestsSnapshot::origin_port_restock_need(q, &stocked, "ceres").is_none());
        let act_sail = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q,
            Some(&stocked),
            Some("ceres"),
        )
        .expect("plan stickney");
        assert_eq!(act_sail.command, "+ship/plan stickney");

        // At destination port Stickney -> never interrupts selling even with 0d stores
        assert!(QuestsSnapshot::origin_port_restock_need(q, &no_stores, "stickney").is_none());

        // Aboard ship docked at origin port Ceres with empty stores or fuel -> airlock (+ship/leave);
        // flips cleanly to bridge once stocked (and stays bridge on surface pad or unrelated port Deimos).
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&no_stores),
            ),
            Some("airlock")
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&no_fuel),
            ),
            Some("airlock")
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                true,
                Some(&no_stores),
            ),
            Some("bridge")
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("deimos"),
                false,
                Some(&no_stores),
            ),
            Some("bridge")
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&stocked),
            ),
            Some("bridge")
        );
    }

    #[test]
    fn step6_pre_expedition_restock_guides_provisions_propellant_and_airlock_after_refit() {
        let snap = parse_frame(&json!({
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
        }));
        let q = &snap.active[0];
        let dry_stores = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 12_000,
            provisions_days: 0,
            passages: Passages::hops(12_000, 0),
            cargo_lots: vec![],
        };
        let dry_fuel = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 0,
            provisions_days: 10,
            passages: Passages::hops(0, 10),
            cargo_lots: vec![],
        };
        let stocked = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 12_000,
            provisions_days: 10,
            passages: Passages::hops(12_000, 10),
            cargo_lots: vec![],
        };

        // 1. Just refitted in Step 2 (0d stores at Ceres) -> Co-op Chandlery, Stock Provisions, Airlock
        let r_stores = QuestsSnapshot::origin_port_restock_need(q, &dry_stores, "ceres")
            .expect("step 6 provisions restock");
        assert_eq!(r_stores.commodity_slug, "provisions");
        assert_eq!(r_stores.room_entry, "room.c08_chandlery");
        assert_eq!(
            QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                q,
                Some(&dry_stores),
                Some("ceres")
            )
            .map(|a| (a.label, a.command)),
            Some((
                "Stock Provisions (+market/list)".into(),
                "+market/list".into()
            ))
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&dry_stores),
            ),
            Some("airlock")
        );

        // 2. Dry propellant at Ceres -> Exchange Hall, Stock Propellant, Airlock
        let r_fuel = QuestsSnapshot::origin_port_restock_need(q, &dry_fuel, "ceres")
            .expect("step 6 fuel restock");
        assert_eq!(r_fuel.commodity_slug, "propellant");
        assert_eq!(r_fuel.room_entry, "room.c07_exchange");
        assert_eq!(
            QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                q,
                Some(&dry_fuel),
                Some("ceres")
            )
            .map(|a| a.label),
            Some("Stock Propellant (+market/list)".into())
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&dry_fuel),
            ),
            Some("airlock")
        );

        // 3. Settled on surface landing site -> never interrupts mining (bay)
        assert!(QuestsSnapshot::origin_port_restock_need(q, &dry_stores, "commons").is_none());
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                true,
                Some(&dry_stores),
            ),
            Some("bay")
        );

        // 4. Stocked at Ceres -> flips cleanly back to bridge & Scan Site
        assert!(QuestsSnapshot::origin_port_restock_need(q, &stocked, "ceres").is_none());
        assert_eq!(
            QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                q,
                Some(&stocked),
                Some("ceres")
            )
            .map(|a| a.command),
            Some("+tv/1 scan go".into())
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&stocked),
            ),
            Some("bridge")
        );

        // 5. Tracker, Sheet, and port-aware preflight line surface [PROVISIONS SHORT] + Co-op Chandlery at Ceres
        let (pf_dry, ok_dry) =
            QuestsSnapshot::preflight_readiness_line_for_port(q, &dry_stores, Some("ceres"))
                .expect("step 6 dry preflight line");
        assert!(!ok_dry);
        assert!(
            pf_dry.contains("[PROVISIONS SHORT]")
                && pf_dry.contains("→ Freeport Commons")
                && pf_dry.contains("Restock provisions at Co-op Chandlery"),
            "unexpected dry preflight line: {pf_dry}"
        );
        // On a surface site ("commons") -> never fires pre-mine preflight warning
        assert!(
            QuestsSnapshot::preflight_readiness_line_for_port(q, &dry_stores, Some("commons"))
                .is_none()
        );
        let (pf_ok, ok_stocked) =
            QuestsSnapshot::preflight_readiness_line_for_port(q, &stocked, Some("ceres"))
                .expect("step 6 stocked preflight line");
        assert!(ok_stocked);
        assert!(
            pf_ok.contains("[READY TO LEAVE]") && pf_ok.contains("→ Freeport Commons"),
            "unexpected stocked preflight line: {pf_ok}"
        );
        let sheet_txt: String =
            render_quest_sheet_lines_full(&snap, None, Some(&dry_stores), Some("ceres"))
                .into_iter()
                .map(|l| l.to_string())
                .collect::<Vec<_>>()
                .join("\n");
        assert!(
            sheet_txt.contains("Restock provisions at Co-op Chandlery"),
            "expected Step 3 restock cue on Sheet:\n{sheet_txt}"
        );
    }

    #[test]
    fn between_steps_next_guided_offer_guards_origin_restock_and_airlock_routing() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [],
            "available": [],
            "completed": [
                { "key": GUIDED_TOUR_KEYS[0], "title": "Step 1" },
                { "key": GUIDED_TOUR_KEYS[1], "title": "Step 2" },
                { "key": GUIDED_TOUR_KEYS[3], "title": "Step 3" },
                { "key": GUIDED_TOUR_KEYS[4], "title": "Step 4" },
                { "key": GUIDED_TOUR_KEYS[5], "title": "Step 5" },
                { "key": GUIDED_TOUR_KEYS[6], "title": "Step 6" }
            ]
        }));
        let dry_stores = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 12_000,
            provisions_days: 0,
            passages: Passages::hops(12_000, 0),
            cargo_lots: vec![],
        };
        let dry_fuel = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 0,
            provisions_days: 10,
            passages: Passages::hops(0, 10),
            cargo_lots: vec![],
        };
        let stocked = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 12_000,
            provisions_days: 10,
            passages: Passages::hops(12_000, 10),
            cargo_lots: vec![],
        };

        // 1. At Ceres needing to sail to Stickney for Step 7 with 0d stores -> Co-op Chandlery & airlock
        let r_stores = snap
            .next_guided_offer_restock_need(&dry_stores, "ceres")
            .expect("between-steps provisions restock");
        assert_eq!(r_stores.commodity_slug, "provisions");
        assert_eq!(r_stores.room_entry, "room.c08_chandlery");
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&dry_stores),
            ),
            Some("airlock")
        );

        let (pf_dry, ok_dry) = snap
            .next_guided_offer_preflight_line(&dry_stores, Some("ceres"))
            .expect("between-steps dry preflight");
        assert!(!ok_dry);
        assert!(
            pf_dry.contains("[PROVISIONS SHORT]")
                && pf_dry.contains("→ Stickney Yards")
                && pf_dry.contains("Restock provisions at Co-op Chandlery"),
            "unexpected dry between-steps preflight: {pf_dry}"
        );

        let tracker_txt: String =
            render_quest_tracker_lines_full(&snap, None, None, Some(&dry_stores), Some("ceres"))
                .into_iter()
                .map(|l| l.to_string())
                .collect::<Vec<_>>()
                .join("\n");
        assert!(
            tracker_txt.contains("Restock provisions at Co-op Chandlery"),
            "expected between-steps restock line on tracker:\n{tracker_txt}"
        );

        let sheet_txt: String =
            render_quest_sheet_lines_full(&snap, None, Some(&dry_stores), Some("ceres"))
                .into_iter()
                .map(|l| l.to_string())
                .collect::<Vec<_>>()
                .join("\n");
        assert!(
            sheet_txt.contains("Restock provisions at Co-op Chandlery"),
            "expected between-steps restock line on sheet:\n{sheet_txt}"
        );

        // 2. Dry fuel at Ceres -> Exchange Hall & airlock
        let r_fuel = snap
            .next_guided_offer_restock_need(&dry_fuel, "ceres")
            .expect("between-steps fuel restock");
        assert_eq!(r_fuel.commodity_slug, "propellant");
        assert_eq!(r_fuel.room_entry, "room.c07_exchange");
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&dry_fuel),
            ),
            Some("airlock")
        );

        // 3. Already at Stickney (giver's port) -> no restock needed; aboard routes to airlock to meet Jonas
        assert!(
            snap.next_guided_offer_restock_need(&dry_stores, "stickney")
                .is_none()
        );
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("stickney"),
                false,
                Some(&dry_stores),
            ),
            Some("airlock")
        );

        // 4. Stocked at Ceres -> [READY TO LEAVE] & routes cleanly to bridge
        let (pf_ok, ok_stocked) = snap
            .next_guided_offer_preflight_line(&stocked, Some("ceres"))
            .expect("between-steps stocked preflight");
        assert!(ok_stocked);
        assert!(pf_ok.contains("[READY TO LEAVE]") && pf_ok.contains("→ Stickney Yards"));
        assert_rail_and_sheet_ready(&snap, &stocked);
        assert_eq!(
            snap.active_ship_target_compartment_for_location_with_stowage(
                None,
                Some("ceres"),
                false,
                Some(&stocked),
            ),
            Some("bridge")
        );
    }

    #[test]
    fn step7_missing_carbon_ore_suggests_rig_recovery_instead_of_premature_stickney_departure() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[4],
                "title": "Deliver Your Mined Ore to Market",
                "next_room_entry": "room.p11_service",
                "checkpoints": [{
                    "id": "sell_carbon_ore",
                    "title": "Sell at least 1 tonne of carbon ore at Stickney Yards",
                    "instructions": "Check +ship/plan stickney and +market/sell carbon_ore.",
                    "room_entry": "room.p11_service",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let q = &snap.active[0];
        let empty = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 12_000,
            provisions_days: 10,
            passages: Passages::hops(12_000, 10),
            cargo_lots: vec![],
        };
        let stowed = QuestStowageTelemetry {
            cargo_kg: 1000,
            propellant_kg: 12_000,
            provisions_days: 10,
            passages: Passages::hops(12_000, 10),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };

        let sug_empty = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q,
            Some(&empty),
            Some("ceres"),
        )
        .expect("empty ore suggestion");
        assert_eq!(sug_empty.command, "+tv/1 recover go");

        let sug_stowed = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q,
            Some(&stowed),
            Some("ceres"),
        )
        .expect("stowed ore suggestion");
        assert_eq!(sug_stowed.command, "+ship/plan stickney");
    }

    #[test]
    fn freeport_commons_surface_site_never_resolves_ceres_restock_desk() {
        let snap = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[3],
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
        }));
        let dry = QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 10_000,
            provisions_days: 0,
            passages: Passages::hops(10_000, 0),
            cargo_lots: vec![],
        };
        assert!(
            QuestsSnapshot::origin_port_restock_need(&snap.active[0], &dry, "Freeport Commons")
                .is_none(),
            "Freeport Commons surface site must not match Ceres Freeport station restock desk"
        );
        assert!(
            QuestsSnapshot::origin_port_restock_need(&snap.active[0], &dry, "Ceres Freeport")
                .is_some(),
            "Ceres Freeport station must still resolve Co-op Chandlery restock desk"
        );
    }

    #[test]
    fn destination_arrived_delivery_switches_suggested_action_to_sell_and_hides_preflight() {
        let snap3 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[6],
                "title": "Metals Down the Corridor",
                "next_room_entry": "room.p07_receiving",
                "checkpoints": [{
                    "id": "deliver_metals",
                    "title": "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
                    "instructions": "Buy 5t metals, +ship/plan stickney, then +market/sell at Stickney.",
                    "room_entry": "room.p07_receiving",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let q3 = &snap3.active[0];
        let metals_stowed = QuestStowageTelemetry {
            cargo_kg: 5_000,
            propellant_kg: 2_000,
            provisions_days: 0,
            passages: Passages::hops(2_000, 0),
            cargo_lots: vec![("tacsim:metals".into(), "Metals".into(), 5)],
        };
        // Origin (Ceres) with 0d provisions -> Stock Provisions + preflight warning
        let at_origin = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q3,
            Some(&metals_stowed),
            Some("ceres"),
        )
        .expect("origin action");
        assert_eq!(at_origin.command, "+market/list");
        assert!(at_origin.label.contains("Stock Provisions"));
        assert!(
            QuestsSnapshot::preflight_readiness_line_for_port(q3, &metals_stowed, Some("ceres"))
                .is_some()
        );
        // Arrived at Stickney Yards -> Sell Cargo (+market/list) and no stale departure preflight
        let at_dest = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q3,
            Some(&metals_stowed),
            Some("stickney"),
        )
        .expect("dest sell action");
        assert_eq!(at_dest.label, "Sell Cargo (+market/list)");
        assert_eq!(at_dest.command, "+market/list");
        assert!(
            QuestsSnapshot::preflight_readiness_line_for_port(q3, &metals_stowed, Some("stickney"))
                .is_none()
        );

        // Step 4 carbon_ore at Stickney Yards -> Sell Cargo (+market/list) and no stale departure preflight
        let snap7 = parse_frame(&json!({
            "schema": 1,
            "active": [{
                "key": GUIDED_TOUR_KEYS[4],
                "title": "Deliver Your Mined Ore to Market",
                "next_room_entry": "room.p11_service",
                "checkpoints": [{
                    "id": "sell_carbon_ore",
                    "title": "Sell at least 1 tonne of carbon ore at Stickney Yards",
                    "instructions": "Fly +ship/plan stickney and +market/sell carbon_ore.",
                    "room_entry": "room.p11_service",
                    "checked": false,
                    "live_ready": false
                }]
            }]
        }));
        let q7 = &snap7.active[0];
        let ore_stowed = QuestStowageTelemetry {
            cargo_kg: 1_000,
            propellant_kg: 10_000,
            provisions_days: 5,
            passages: Passages::hops(10_000, 5),
            cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 1)],
        };
        let s7_dest = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            q7,
            Some(&ore_stowed),
            Some("stickney"),
        )
        .expect("step7 dest sell");
        assert_eq!(s7_dest.label, "Sell Cargo (+market/list)");
        assert_eq!(s7_dest.command, "+market/list");
        assert!(
            QuestsSnapshot::preflight_readiness_line_for_port(q7, &ore_stowed, Some("stickney"))
                .is_none()
        );
    }
}
