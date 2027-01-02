//! **Onboard Engineering Combat Simulator Bay & Async Sim Tournaments** (Wave 196).
//!
//! Every starship carries its own distinct, hull-isolated simulator rig inside its
//! `engineering` compartment so pilots have meaningful combat training during long
//! interplanetary transits — giving them a concrete reason to file their sailing plan,
//! depart, and walk down to Engineering while under way.
//!
//! # Scientific isolation & async tournaments
//!
//! Because vessels in interplanetary transit operate across hundreds of IC seconds of
//! one-way light delay (e.g. 222 IC s between Ceres and Stickney), real-time
//! cross-ship networking is physically impossible. Each ship therefore runs its own
//! independent, hull-isolated [`ArenaTask`](crate::arena_task) simulator bay:
//!
//! * **Solo or same-ship crew:** a pilot flying solo can jump straight into a combat
//!   drill (`SIM DRILL gunnery`) or custom match (`SIM START`) with AI fill; crewmates
//!   physically aboard the *same* ship in Engineering can claim pods together to spar
//!   or fight co-op against AI.
//! * **Distinct rig per ship class:** commercial haulers (`dray`, `dray_p`) mount a
//!   compact 2-pod rig (up to 3v3 AI fill); naval hulls (`corvette`, `halcyon`,
//!   `raider_heavy`) mount a 4-pod tactical suite (up to 4v4 AI fill).
//! * **Async Sim Tournaments:** standardized deterministic scenario drills with fixed
//!   seeds, chassis, and opponents scored authoritatively from the arena's final
//!   [`MatchEnd`], [`UnitReturn`]s, and cryptographic ledger digest — queued onto a
//!   persisted Co-op Async Tournament leaderboard (`tacsim:sim_tournament:v1`) with
//!   authentic store-and-forward light-delay telemetry reporting.
//! * **Zero world-object bloat:** onboard sim units use virtual [`ObjId`]s with the
//!   high bit set ([`VIRTUAL_SIM_UNIT_BIT`]) built in RAM from the loaded `UnitSpec`
//!   catalog, avoiding per-ship DB object proliferation and never risking real IC hull
//!   or vehicle custody.

use std::collections::{BTreeMap, VecDeque};

use mush_core::output::display_name;
use mush_core::{CanonicalId, Ctx, ObjId, World};
use mush_proto::{OutputEvent, RichText};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::arena::ControlState;
use crate::arena::damage::UnitReturn;
use crate::arena::state::{
    Controller, CustodyOut, CustodyUnit, EndReason, MatchEnd, MatchMode, PartyId, Pilot, StopReason,
};
use crate::arena_bridge::{
    ArenaRegistry, NOTICE_CATEGORY, clear_cockpit, control_all_channels, open_match, send_stop,
};
use crate::arena_task::MatchId;
use crate::match_::arena_def::{
    PROVING_GROUND, custody_unit, definition_for, opening_pose, resolution_for,
};
use crate::match_::cockpit::{STATION, Seat};
use crate::match_::holdings::SealChoice;
use crate::match_::lobby::{self, SimError};
use crate::match_::record::MatchState;
use crate::match_::seal::SealTerms;
use crate::port::ship::{Berth, HullView, berth_of, hull_of_room};
use crate::store::TacsimStore;

/// Persisted document key for the Co-op Async Sim Tournament leaderboard.
pub const TOURNAMENT_KEY: &str = "tacsim:sim_tournament:v1";

/// Schema version tag inside the persisted tournament document.
pub const TOURNAMENT_SCHEMA: u16 = 1;

/// Maximum leaderboard rows retained per drill.
pub const MAX_ENTRIES_PER_DRILL: usize = 20;

/// Maximum local match history entries retained per ship bay.
pub const MAX_SHIP_HISTORY: usize = 10;

/// High-bit tag identifying ephemeral virtual units belonging to onboard ship sims.
pub const VIRTUAL_SIM_UNIT_BIT: u32 = 0x8000_0000;

/// Disjoint match-id range for onboard ship simulators (between OOC centre IDs `1..`
/// and IC field IDs counting down from `u64::MAX`).
pub const SHIP_SIM_MATCH_ID_BASE: u64 = 1_u64 << 48;

/// Default gunnery skill used for onboard simulator pilots and AI fill.
pub(crate) const DEFAULT_GUNNERY: u8 = 4;

/// Fallback light delay (IC seconds) shown when under way without sky ephemeris data.
const NOMINAL_BELT_DELAY_S: u64 = 222;

/// Template room id where onboard combat simulator bays are installed.
pub const ENGINEERING_ROOM_ID: &str = "engineering";

/// Template room id for a starship's cargo hold compartment.
pub const HOLD_ROOM_ID: &str = "hold";

/// Template room id for a starship's crew quarters compartment.
pub const CREW_ROOM_ID: &str = "crew";

/// Hardware specification of a vessel's onboard simulator bay, derived from its hull class.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ShipSimSpec {
    /// Human-readable rig model installed in Engineering.
    pub rig_name: &'static str,
    /// Short engineering bay flavor sentence.
    pub flavor: &'static str,
    /// Number of physical simulator pods bolted into Engineering.
    pub max_pods: u8,
    /// Maximum units per side the ship's local sim bus can compute (humans + AI fill).
    pub max_ai_per_side: u8,
    /// Default unit schema id fielded in empty/unconfigured pods.
    pub default_unit: &'static str,
}

impl ShipSimSpec {
    /// Resolve the simulator rig installed on a hull from its unit schema id.
    #[must_use]
    pub fn for_unit(unit_id: &str) -> Self {
        let short = unit_id.rsplit('.').next().unwrap_or(unit_id);
        match short {
            "dray" => Self {
                rig_name: "Stickney Commercial Defense Rig",
                flavor: "Twin fold-down armored sim pods bolted beside the drive bulkhead; hull-isolated LAN.",
                max_pods: 2,
                max_ai_per_side: 3,
                default_unit: "tacsim.unit.line_tank",
            },
            "dray_p" => Self {
                rig_name: "Occator Prospector Tactical Rig",
                flavor: "Twin ruggedized terrain-combat sim pods tuned for deep-belt transits; hull-isolated LAN.",
                max_pods: 2,
                max_ai_per_side: 3,
                default_unit: "tacsim.unit.biped_mk1",
            },
            "corvette" => Self {
                rig_name: "Naval Tactical Sim Suite Mk II",
                flavor: "Four-berth fleet combat training suite with full multi-squad doctrine playback.",
                max_pods: 4,
                max_ai_per_side: 4,
                default_unit: "tacsim.unit.line_tank_laser",
            },
            "halcyon" => Self {
                rig_name: "Halcyon Fleet Combat Simulator",
                flavor: "Four-pod armored warfare training bay linked to the vessel's tactical bus.",
                max_pods: 4,
                max_ai_per_side: 4,
                default_unit: "tacsim.unit.line_tank",
            },
            "raider_heavy" => Self {
                rig_name: "Corsair Hardened Combat Rig",
                flavor: "Four-pod heavy-armor gunnery rig wired into the main engineering gallery.",
                max_pods: 4,
                max_ai_per_side: 4,
                default_unit: "tacsim.unit.heavy_mk1",
            },
            _ => Self {
                rig_name: "Onboard Engineering Sim Rig",
                flavor: "Compact hull-isolated tactical combat simulator wired into Engineering.",
                max_pods: 2,
                max_ai_per_side: 3,
                default_unit: "tacsim.unit.line_tank",
            },
        }
    }
}

/// One standardized Async Sim Tournament drill.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TournamentDrill {
    /// Short command slug (`SIM DRILL <id>`).
    pub id: &'static str,
    /// Display title.
    pub title: &'static str,
    /// Concise tactical briefing shown in Engineering and tournament boards.
    pub summary: &'static str,
    /// Fixed deterministic RNG seed for fair cross-ship async comparison.
    pub seed: u64,
    /// Arena rule mode (`Skirmish` or `Hold`).
    pub mode: MatchMode,
    /// Canonical unit schema piloted by the competitor (Red slot 1).
    pub player_unit: &'static str,
    /// Number of AI wingmen on Red alongside the player (`0` for solo).
    pub ally_count: u8,
    /// Canonical unit schema for AI wingmen.
    pub ally_unit: &'static str,
    /// Number of Blue opposing units.
    pub enemy_count: u8,
    /// Canonical unit schema for Blue opponents.
    pub enemy_unit: &'static str,
    /// Par completion time (milliseconds) used for speed bonus scoring.
    pub target_ms: i64,
}

/// The standardized Co-op Async Sim Tournament drills available aboard every ship.
pub const TOURNAMENT_DRILLS: [TournamentDrill; 4] = [
    TournamentDrill {
        id: "gunnery",
        title: "Belt Gunnery Qualification",
        summary: "1v3 stationary target drones · rapid lock, range estimation & clean gunnery",
        seed: 0x5441_4353_0001_0001,
        mode: MatchMode::Skirmish,
        player_unit: "tacsim.unit.line_tank",
        ally_count: 0,
        ally_unit: "tacsim.unit.line_tank",
        enemy_count: 3,
        enemy_unit: "tacsim.unit.target_mk1",
        target_ms: 180_000,
    },
    TournamentDrill {
        id: "gauntlet",
        title: "Scout Screen Skirmish",
        summary: "1v2 live AI scouts · maneuver, sensor tracking & armor angling",
        seed: 0x5441_4353_0002_0002,
        mode: MatchMode::Skirmish,
        player_unit: "tacsim.unit.line_tank",
        ally_count: 0,
        ally_unit: "tacsim.unit.line_tank",
        enemy_count: 2,
        enemy_unit: "tacsim.unit.scout_mk1",
        target_ms: 240_000,
    },
    TournamentDrill {
        id: "ford_hold",
        title: "Hold the Ford",
        summary: "2v2 Hold objective · seize and defend the Ford with an AI wingman",
        seed: 0x5441_4353_0003_0003,
        mode: MatchMode::Hold,
        player_unit: "tacsim.unit.line_tank",
        ally_count: 1,
        ally_unit: "tacsim.unit.line_tank",
        enemy_count: 2,
        enemy_unit: "tacsim.unit.line_tank",
        target_ms: 300_000,
    },
    TournamentDrill {
        id: "biped_duel",
        title: "Prospector Biped Duel",
        summary: "1v1 heavy biped duel · close-quarters footing, heat & deflection",
        seed: 0x5441_4353_0004_0004,
        mode: MatchMode::Skirmish,
        player_unit: "tacsim.unit.biped_mk1",
        ally_count: 0,
        ally_unit: "tacsim.unit.biped_mk1",
        enemy_count: 1,
        enemy_unit: "tacsim.unit.biped_mk1",
        target_ms: 240_000,
    },
];

/// Look up a standardized tournament drill by slug (case-insensitive, accepts prefix).
#[must_use]
pub fn find_drill(raw: &str) -> Option<&'static TournamentDrill> {
    let needle = raw.trim().to_ascii_lowercase();
    if needle.is_empty() {
        return None;
    }
    TOURNAMENT_DRILLS
        .iter()
        .find(|d| d.id == needle)
        .or_else(|| TOURNAMENT_DRILLS.iter().find(|d| d.id.starts_with(&needle)))
}

/// Return the next standardized Async Sim Tournament drill after `current_id`,
/// cycling back to the first drill so pilots can flow straight through the gauntlet.
#[must_use]
pub fn next_drill_after(current_id: &str) -> &'static TournamentDrill {
    let idx = TOURNAMENT_DRILLS
        .iter()
        .position(|d| d.id.eq_ignore_ascii_case(current_id.trim()))
        .map_or(0, |i| (i + 1) % TOURNAMENT_DRILLS.len());
    &TOURNAMENT_DRILLS[idx]
}

/// Deterministic Async Sim Tournament medal tier (`Ace` / `Gold` / `Silver` / `Bronze` / `None`).
#[must_use]
pub fn classify_drill_medal(score: u32, outcome: &str) -> &'static str {
    if outcome.eq_ignore_ascii_case("win") {
        if score >= 10_500 {
            "Ace"
        } else if score >= 9_000 {
            "Gold"
        } else if score >= 7_500 {
            "Silver"
        } else {
            "Bronze"
        }
    } else if score >= 4_500 {
        "Bronze"
    } else {
        "None"
    }
}

/// Next higher medal tier and its required score threshold, or `None` once `Ace` is earned.
#[must_use]
pub fn next_medal_target(score: u32, outcome: &str) -> Option<(&'static str, u32)> {
    match classify_drill_medal(score, outcome) {
        "Ace" => None,
        "Gold" => Some(("Ace", 10_500)),
        "Silver" => Some(("Gold", 9_000)),
        "Bronze" => Some(("Silver", 7_500)),
        _ => Some(("Bronze", 4_500)),
    }
}

/// One persisted Async Sim Tournament leaderboard record.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct TournamentEntry {
    /// Standardized drill slug (`gunnery`, `gauntlet`, `ford_hold`, `biped_duel`).
    pub drill_id: String,
    /// Character object id.
    pub pilot_id: u32,
    /// Character display name at submission time.
    pub pilot_name: String,
    /// Vessel name where the drill was flown.
    pub hull_name: String,
    /// Vessel class word (`Dray`, `Dray-P`, `Corvette`, etc.).
    pub ship_class: String,
    /// Deterministic score computed from authoritative arena end state.
    pub score: u32,
    /// Arena duration in milliseconds.
    pub elapsed_ms: i64,
    /// Shots fired by the pilot.
    pub shots: u32,
    /// Damaging hits landed by the pilot.
    pub hits: u32,
    /// Enemy units knocked out (`wreck || disabled`).
    pub kills: u8,
    /// Remaining hull/armor integrity percentage (`0..=100`).
    pub integrity_pct: u8,
    /// Short outcome label (`win`, `draw`, `loss`).
    pub outcome: String,
    /// First 12 hex characters of the authoritative arena cryptographic ledger digest.
    pub digest: String,
    /// One-way light-speed relay delay (IC seconds) when telemetry was queued.
    pub relay_delay_s: u64,
    /// World timestamp (seconds) when the run completed.
    pub recorded_at_s: i64,
}

/// Persisted Co-op Async Sim Tournament leaderboard (`tacsim:sim_tournament:v1`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct TournamentBoard {
    /// Document format version.
    pub schema: u16,
    /// Ranked personal-best entries per drill slug.
    pub drills: BTreeMap<String, Vec<TournamentEntry>>,
}

impl Default for TournamentBoard {
    fn default() -> Self {
        Self {
            schema: TOURNAMENT_SCHEMA,
            drills: BTreeMap::new(),
        }
    }
}

impl TournamentBoard {
    /// Validate a loaded document before adopting it at boot.
    ///
    /// # Errors
    ///
    /// Returns a reason string if the schema version or entry counts are out of bounds.
    pub fn check(&self) -> Result<(), &'static str> {
        if self.schema != TOURNAMENT_SCHEMA {
            return Err("unsupported tournament schema version");
        }
        if self.drills.len() > 32 {
            return Err("too many tournament drills");
        }
        for rows in self.drills.values() {
            if rows.len() > MAX_ENTRIES_PER_DRILL {
                return Err("drill leaderboard exceeds row ceiling");
            }
        }
        Ok(())
    }

    /// Record a completed drill run, keeping each pilot's personal best per drill and
    /// sorting descending by score, then ascending by elapsed time.
    ///
    /// Returns `(rank_1_based, is_new_personal_best)`.
    pub fn record(&mut self, entry: TournamentEntry) -> (Option<usize>, bool) {
        let rows = self.drills.entry(entry.drill_id.clone()).or_default();
        let mut is_pb = true;
        if let Some(pos) = rows.iter().position(|row| row.pilot_id == entry.pilot_id) {
            let existing = &rows[pos];
            let better = entry.score > existing.score
                || (entry.score == existing.score && entry.elapsed_ms < existing.elapsed_ms);
            if !better {
                is_pb = false;
            } else {
                rows[pos] = entry.clone();
            }
        } else {
            rows.push(entry.clone());
        }
        rows.sort_by(|a, b| {
            b.score
                .cmp(&a.score)
                .then_with(|| a.elapsed_ms.cmp(&b.elapsed_ms))
                .then_with(|| a.recorded_at_s.cmp(&b.recorded_at_s))
                .then_with(|| a.pilot_id.cmp(&b.pilot_id))
        });
        if rows.len() > MAX_ENTRIES_PER_DRILL {
            rows.truncate(MAX_ENTRIES_PER_DRILL);
        }
        let rank = rows
            .iter()
            .position(|row| row.pilot_id == entry.pilot_id)
            .map(|idx| idx + 1);
        (rank, is_pb && rank.is_some())
    }

    /// Ranked entries for one drill.
    #[must_use]
    pub fn rows(&self, drill_id: &str) -> &[TournamentEntry] {
        self.drills.get(drill_id).map_or(&[], Vec::as_slice)
    }

    /// Personal best entry for `pilot` on `drill_id`, if any.
    #[must_use]
    pub fn personal_best(&self, drill_id: &str, pilot: ObjId) -> Option<(usize, &TournamentEntry)> {
        self.rows(drill_id)
            .iter()
            .enumerate()
            .find(|(_, row)| row.pilot_id == pilot.0)
            .map(|(i, row)| (i + 1, row))
    }
}

/// Authoritative score breakdown computed from an ended drill match.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct DrillScore {
    pub score: u32,
    pub outcome: &'static str,
    pub kills: u8,
    pub shots: u32,
    pub hits: u32,
    pub integrity_pct: u8,
}

/// Compute a deterministic, verifiable Async Sim Tournament score from the arena's
/// authoritative end state.
#[must_use]
pub fn score_drill(
    drill: &TournamentDrill,
    end: MatchEnd,
    pilot_unit: ObjId,
    enemy_units: &[ObjId],
    returned: &[UnitReturn],
) -> DrillScore {
    let won = matches!(
        end.reason,
        EndReason::Elimination {
            winner: Some(PartyId::RED)
        } | EndReason::Hold {
            winner: PartyId::RED
        } | EndReason::Conceded {
            winner: Some(PartyId::RED)
        }
    );
    let drew = matches!(
        end.reason,
        EndReason::Elimination { winner: None } | EndReason::Spent | EndReason::Timeout
    );
    let outcome = if won {
        "win"
    } else if drew {
        "draw"
    } else {
        "loss"
    };

    let mut kills: u8 = 0;
    for enemy_id in enemy_units {
        if returned
            .iter()
            .any(|u| u.unit == *enemy_id && (u.wreck || u.disabled))
        {
            kills = kills.saturating_add(1);
        }
    }

    let (shots, hits, integrity_pct) =
        returned
            .iter()
            .find(|u| u.unit == pilot_unit)
            .map_or((0, 0, 0), |u| {
                let pct = if u.wreck {
                    0
                } else {
                    unit_integrity_pct(&u.cells)
                };
                (u.shots, u.hits, pct)
            });

    let base_pts: u32 = if won {
        5_000
    } else if drew {
        1_500
    } else {
        0
    };
    let kill_pts = u32::from(kills).saturating_mul(1_000);
    let speed_pts: u32 = if won && drill.target_ms > 0 {
        let clamped = end.t_ms.clamp(0, drill.target_ms);
        let saved = drill.target_ms.saturating_sub(clamped);
        let scaled = saved
            .saturating_mul(3_000)
            .checked_div(drill.target_ms)
            .unwrap_or(0);
        u32::try_from(scaled).unwrap_or(0)
    } else {
        0
    };
    let integrity_pts: u32 = if won {
        u32::from(integrity_pct).saturating_mul(20)
    } else {
        u32::from(integrity_pct).saturating_mul(5)
    };
    let accuracy_pts: u32 = if shots > 0 {
        let clamped_hits = hits.min(shots);
        clamped_hits
            .saturating_mul(1_000)
            .checked_div(shots)
            .unwrap_or(0)
    } else {
        0
    };

    let score = base_pts
        .saturating_add(kill_pts)
        .saturating_add(speed_pts)
        .saturating_add(integrity_pts)
        .saturating_add(accuracy_pts);

    DrillScore {
        score,
        outcome,
        kills,
        shots,
        hits,
        integrity_pct,
    }
}

/// Percentage of positive-maximum cells remaining on a unit (`0..=100`).
#[must_use]
fn unit_integrity_pct(unit: &mush_tactics::TacticalUnit) -> u8 {
    let mut cur_sum: i128 = 0;
    let mut max_sum: i128 = 0;
    for (_, cell) in unit.cells() {
        if cell.max > 0 {
            max_sum = max_sum.saturating_add(i128::from(cell.max));
            cur_sum = cur_sum.saturating_add(i128::from(cell.current.clamp(0, cell.max)));
        }
    }
    if max_sum <= 0 {
        return 100;
    }
    let pct = cur_sum
        .saturating_mul(100)
        .checked_div(max_sum)
        .unwrap_or(0)
        .clamp(0, 100);
    u8::try_from(pct).unwrap_or(100)
}

// ---------------------------------------------------------------------------
// Per-ship runtime bay state (stored inside MatchBook)
// ---------------------------------------------------------------------------

/// One crewmember's claimed pod slot inside a ship's Engineering simulator bay.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ShipSimSlot {
    pub team: PartyId,
    pub index: u8,
    pub pilot: ObjId,
    pub unit_type: Option<SmolStr>,
    pub virtual_unit: Option<ObjId>,
    pub seated: bool,
    pub left: bool,
}

/// One compact recent match record kept in a ship's Engineering bay RAM log.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ShipSimHistoryRow {
    pub match_id: MatchId,
    pub label: String,
    pub outcome: String,
    pub elapsed_ms: i64,
    pub score: Option<u32>,
    pub digest: String,
    pub finished_at_s: i64,
}

/// Active virtual cockpit seat for a pilot inside an onboard ship simulator pod.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct VirtualSimSeat {
    pub hull: ObjId,
    pub match_id: MatchId,
    pub unit: ObjId,
    pub team: PartyId,
    pub engineering_room: ObjId,
}

/// Structured post-drill after-action telemetry kept on a ship's Engineering simulator bay
/// so Unity, Web, and SSH TUI can render a debrief banner, celebrate new personal bests,
/// and offer instant 1-click Re-fly / Next Drill triggers (Wave 200).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ShipSimDebrief {
    pub match_id: u64,
    pub drill_id: String,
    pub drill_title: String,
    pub outcome: String,
    pub score: u32,
    pub elapsed_ms: i64,
    pub kills: u8,
    pub hits: u32,
    pub shots: u32,
    pub integrity_pct: u8,
    pub rank: Option<usize>,
    pub is_new_pb: bool,
    pub previous_best_score: Option<u32>,
    pub digest: String,
    pub relay_delay_s: u64,
    pub next_drill_id: &'static str,
    pub next_drill_title: &'static str,
    pub finished_at_s: i64,
}

impl ShipSimDebrief {
    /// Project this debrief record into the wire JSON shape shared by `room.view` and `port.trade`.
    #[must_use]
    pub fn to_json(&self) -> serde_json::Value {
        let medal = classify_drill_medal(self.score, &self.outcome);
        let next_medal = next_medal_target(self.score, &self.outcome);
        serde_json::json!({
            "match_id": self.match_id,
            "drill_id": self.drill_id,
            "drill_title": self.drill_title,
            "outcome": self.outcome,
            "score": self.score,
            "medal": medal,
            "next_medal": next_medal.map(|(m, _)| m),
            "next_medal_score": next_medal.map(|(_, s)| s),
            "elapsed_ms": self.elapsed_ms,
            "kills": self.kills,
            "hits": self.hits,
            "shots": self.shots,
            "integrity_pct": self.integrity_pct,
            "rank": self.rank,
            "is_new_pb": self.is_new_pb,
            "previous_best_score": self.previous_best_score,
            "digest": self.digest,
            "relay_delay_s": self.relay_delay_s,
            "next_drill_id": self.next_drill_id,
            "next_drill_title": self.next_drill_title,
            "finished_at_s": self.finished_at_s,
        })
    }
}

/// Live state of one ship's hull-isolated Engineering simulator bay.
#[derive(Clone, Debug)]
pub struct ShipSimBay {
    pub hull: ObjId,
    pub hull_name: String,
    pub ship_class: String,
    pub spec: ShipSimSpec,
    pub state: MatchState,
    pub match_id: Option<MatchId>,
    pub active_drill: Option<&'static str>,
    pub mode: MatchMode,
    pub ai_side_size: u8,
    pub range_targets: Option<u8>,
    pub slots: Vec<ShipSimSlot>,
    pub enemy_units: Vec<ObjId>,
    pub engineering_room: Option<ObjId>,
    pub last_summary: Option<String>,
    pub last_debrief: Option<ShipSimDebrief>,
    pub recent: VecDeque<ShipSimHistoryRow>,
}

impl ShipSimBay {
    fn new(hull: ObjId, hull_name: String, ship_class: String, spec: ShipSimSpec) -> Self {
        Self {
            hull,
            hull_name,
            ship_class,
            spec,
            state: MatchState::Idle,
            match_id: None,
            active_drill: None,
            mode: MatchMode::Skirmish,
            ai_side_size: 1,
            range_targets: None,
            slots: Vec::new(),
            enemy_units: Vec::new(),
            engineering_room: None,
            last_summary: None,
            last_debrief: None,
            recent: VecDeque::new(),
        }
    }

    fn slot_of_pilot(&self, pilot: ObjId) -> Option<&ShipSimSlot> {
        self.slots.iter().find(|s| s.pilot == pilot)
    }

    fn slot_of_pilot_mut(&mut self, pilot: ObjId) -> Option<&mut ShipSimSlot> {
        self.slots.iter_mut().find(|s| s.pilot == pilot)
    }

    fn next_team_index(&self, team: PartyId) -> Option<u8> {
        let mut used = [false; 8];
        for slot in self.slots.iter().filter(|s| s.team == team) {
            if usize::from(slot.index) < used.len() {
                used[usize::from(slot.index)] = true;
            }
        }
        (1..=self.spec.max_pods).find(|idx| !used[usize::from(*idx)])
    }

    fn live_human_count(&self) -> usize {
        self.slots.iter().filter(|s| s.seated && !s.left).count()
    }

    fn reset_to_idle(&mut self) {
        self.state = MatchState::Idle;
        self.match_id = None;
        self.active_drill = None;
        self.range_targets = None;
        self.slots.clear();
        self.enemy_units.clear();
    }
}

/// Ephemeral tactical record kept in RAM for each virtual unit spawned inside
/// an onboard ship simulator match so cockpit verbs (`SPEED`, `WEAPONSTATUS`,
/// `STATUS`, `VIEW`) read the same chassis rules as world-backed arena units.
#[derive(Clone, Debug)]
struct VirtualSimUnit {
    match_id: MatchId,
    cells: mush_tactics::TacticalUnit,
    name: String,
}

/// World-wide RAM index of every ship's isolated Engineering simulator bay.
///
/// Embedded directly inside [`crate::match_::MatchBook`] so no additional module state
/// slot is required.
#[derive(Clone, Debug, Default)]
pub struct ShipSimBook {
    next_seq: u64,
    bays: BTreeMap<ObjId, ShipSimBay>,
    match_to_hull: BTreeMap<MatchId, ObjId>,
    pilot_seats: BTreeMap<ObjId, VirtualSimSeat>,
    virtual_units: BTreeMap<ObjId, VirtualSimUnit>,
}

impl ShipSimBook {
    fn mint_match_id(&mut self) -> MatchId {
        self.next_seq = self.next_seq.saturating_add(1);
        MatchId(SHIP_SIM_MATCH_ID_BASE.saturating_add(self.next_seq))
    }

    /// Resolve a virtual unit id deterministically from `(match_id, ordinal)`.
    #[must_use]
    pub fn virtual_unit_id(match_id: MatchId, ordinal: u8) -> ObjId {
        let low = u32::try_from(match_id.0 & 0x00FF_FFFF).unwrap_or(0);
        ObjId(VIRTUAL_SIM_UNIT_BIT | (low << 5) | u32::from(ordinal & 0x1F))
    }

    /// Whether `unit` is an ephemeral shipboard simulator unit.
    #[must_use]
    pub const fn is_virtual_unit(unit: ObjId) -> bool {
        (unit.0 & VIRTUAL_SIM_UNIT_BIT) != 0
    }

    /// Active bay for `hull`, if initialized.
    #[must_use]
    pub fn bay(&self, hull: ObjId) -> Option<&ShipSimBay> {
        self.bays.get(&hull)
    }

    /// Active virtual seat for `pilot`, if seated in any ship's Engineering pod.
    #[must_use]
    pub fn seat_of(&self, pilot: ObjId) -> Option<&VirtualSimSeat> {
        self.pilot_seats.get(&pilot)
    }

    /// Whether `match_id` belongs to an onboard ship simulator.
    #[must_use]
    pub fn hosts(&self, match_id: MatchId) -> bool {
        self.match_to_hull.contains_key(&match_id)
    }

    #[cfg(test)]
    pub(crate) fn insert_test_virtual_unit(
        &mut self,
        unit: ObjId,
        match_id: MatchId,
        cells: mush_tactics::TacticalUnit,
        name: String,
    ) {
        self.virtual_units.insert(
            unit,
            VirtualSimUnit {
                match_id,
                cells,
                name,
            },
        );
    }
}

// ---------------------------------------------------------------------------
// World queries & integration seams
// ---------------------------------------------------------------------------

/// Resolve `(HullView, engineering_room)` if `actor` is currently standing in a ship's
/// `engineering` compartment.
#[must_use]
pub fn engineering_hull_of(w: &World, actor: ObjId) -> Option<(HullView<'_>, ObjId)> {
    let room = w.get(actor)?.location?;
    let (view, tid) = hull_of_room(w, room)?;
    (tid.as_str() == ENGINEERING_ROOM_ID).then_some((view, room))
}

/// Whether `actor` is standing in a ship's Engineering compartment OR currently seated
/// in an onboard ship simulator pod.
#[must_use]
pub fn in_ship_sim_context(w: &World, actor: ObjId) -> bool {
    seated(w, actor).is_some() || engineering_hull_of(w, actor).is_some()
}

/// Whether `match_id` is hosted by an onboard ship simulator bay.
#[must_use]
pub fn hosts(w: &World, match_id: MatchId) -> bool {
    w.module_state::<crate::match_::MatchBook>()
        .is_some_and(|book| book.ship_sims().hosts(match_id))
}

/// Active virtual seat of `actor`, if seated in an onboard ship simulator pod.
#[must_use]
pub fn seated(w: &World, actor: ObjId) -> Option<VirtualSimSeat> {
    w.module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().seat_of(actor).cloned())
}

/// Cockpit [`Seat`] adapter so all 17 cockpit verbs (`STARTUP`, `HEADING`, `SPEED`,
/// `LOCK`, `FIRE`, `VIEW`, `CONTACTS`, etc.) work seamlessly inside a ship sim pod.
#[must_use]
pub fn flying_seat(w: &World, actor: ObjId) -> Option<Seat> {
    let seat = seated(w, actor)?;
    let station = mush_sim::StationId::new(STATION)?;
    let live = w
        .module_state::<ArenaRegistry>()
        .and_then(|reg| reg.match_of_unit(seat.unit))
        == Some(seat.match_id);
    live.then_some(Seat {
        driver: actor,
        unit: seat.unit,
        station,
    })
}

/// True when `actor` holds an active onboard ship simulator virtual seat on `unit`.
#[must_use]
pub fn is_virtual_seat(w: &World, actor: ObjId, unit: ObjId) -> bool {
    ShipSimBook::is_virtual_unit(unit) && seated(w, actor).is_some_and(|seat| seat.unit == unit)
}

/// Tactical unit cells of an active ephemeral shipboard simulator unit, if live.
#[must_use]
pub fn virtual_unit_of(w: &World, unit: ObjId) -> Option<&mush_tactics::TacticalUnit> {
    if !ShipSimBook::is_virtual_unit(unit) {
        return None;
    }
    w.module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().virtual_units.get(&unit))
        .map(|entry| &entry.cells)
}

/// Human-facing display name of an active ephemeral shipboard simulator unit, if live.
#[must_use]
pub fn virtual_unit_name(w: &World, unit: ObjId) -> Option<&str> {
    if !ShipSimBook::is_virtual_unit(unit) {
        return None;
    }
    w.module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().virtual_units.get(&unit))
        .map(|entry| entry.name.as_str())
}

/// Compute one-way light-speed relay delay (IC seconds) and human-readable transit status
/// for `hull`.
#[must_use]
pub fn relay_status(w: &World, hull: ObjId) -> (u64, String) {
    match berth_of(w, hull) {
        Berth::Docked { def, .. } => {
            let port_label = crate::port::coop::port_name(def);
            (
                0,
                format!("Docked at {port_label} — local hull LAN (0 IC s relay to port)"),
            )
        }
        Berth::UnderWay => {
            let delay_s = estimate_transit_light_delay_s(w, hull);
            (
                delay_s,
                format!(
                    "Under way — ~{delay_s} IC s one-way light delay to relay; pods run hull-isolated, tournament scores sync async"
                ),
            )
        }
        Berth::Elsewhere => (
            NOMINAL_BELT_DELAY_S,
            format!(
                "Deep space — ~{NOMINAL_BELT_DELAY_S} IC s relay delay; pods run hull-isolated, tournament scores sync async"
            ),
        ),
    }
}

/// Estimate one-way light delay in IC seconds for a hull under way using the active
/// passage leg's distance to its nearest port endpoint (`LIGHT_M_PER_S`).
#[must_use]
fn estimate_transit_light_delay_s(w: &World, hull: ObjId) -> u64 {
    if let Some(voyage) = crate::port::voyage::pending_of(w, hull) {
        let ic_now = w.now();
        let active_leg = voyage
            .plan
            .legs
            .iter()
            .find(|leg| ic_now >= leg.t0 && ic_now <= leg.t1)
            .or_else(|| voyage.plan.legs.first());
        if let Some(leg) = active_leg
            && leg.dist_km > 0
        {
            let span = leg.t1.saturating_sub(leg.t0).max(1);
            let elapsed = ic_now.saturating_sub(leg.t0).clamp(0, span);
            let to_nearest_end = elapsed.min(span.saturating_sub(elapsed));
            // At least 10% of the leg or actual distance to the closer port so mid-transit
            // never collapses to 0 IC s right after undock.
            let frac_num = u128::try_from(to_nearest_end.max(span / 10)).unwrap_or(1);
            let frac_den = u128::try_from(span).unwrap_or(1);
            let dist_m = (u128::from(leg.dist_km) * 1_000 * frac_num) / frac_den;
            let lag = dist_m.div_ceil(u128::from(crate::sky::LIGHT_M_PER_S));
            let lag_u64 = u64::try_from(lag).unwrap_or(NOMINAL_BELT_DELAY_S);
            if lag_u64 > 0 {
                return lag_u64;
            }
        }
    }
    NOMINAL_BELT_DELAY_S
}

/// Dynamic Look line appended to a ship's `engineering` compartment by `ShipLook`.
#[must_use]
pub fn engineering_look_line(w: &World, view: &HullView<'_>) -> String {
    let hull = view.hull();
    let spec = ShipSimSpec::for_unit(view.unit.as_str());
    let (delay_s, _) = relay_status(w, hull);
    let bay_state = w
        .module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().bay(hull))
        .map_or("idle", |bay| bay.state.as_str());
    let transit_tag = if delay_s == 0 {
        "port relay live".to_owned()
    } else {
        format!("{delay_s} IC s light delay · async tournament relay")
    };
    format!(
        "Combat simulator bay: {} ({} pods, up to {}v{} AI · {} · {}). Type `SIM` for status or `SIM DRILL gunnery` to launch a drill.",
        spec.rig_name,
        spec.max_pods,
        spec.max_ai_per_side,
        spec.max_ai_per_side,
        bay_state,
        transit_tag
    )
}

/// Dynamic Look line appended to a ship's `crew` compartment by `ShipLook` (Wave 199),
/// surfacing the pilot's Co-op Async Sim Tournament personal bests and the vessel's
/// most recent Engineering bay simulator debrief.
#[must_use]
pub fn crew_log_line(w: &World, looker: ObjId, hull: ObjId) -> String {
    let last_run = w
        .module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().bay(hull))
        .and_then(|bay| bay.last_summary.as_deref());
    let board = w
        .module_state::<TacsimStore>()
        .map(TacsimStore::sim_tournament);
    let mut pb_parts: Vec<String> = Vec::new();
    if let Some(board) = board {
        for drill in &TOURNAMENT_DRILLS {
            if let Some((rank, row)) = board.personal_best(drill.id, looker) {
                pb_parts.push(format!("{} #{} ({} pts)", drill.id, rank, row.score));
            }
        }
    }
    let pb_str = if pb_parts.is_empty() {
        "no Async Tournament records yet".to_owned()
    } else {
        format!("Async Tour PBs: {}", pb_parts.join(", "))
    };
    match last_run {
        Some(summary) => format!(
            "Ship log & tournament desk: {pb_str} | Last onboard run: {summary}. Type `+ship/orders` or `SIM TOURNAMENT`."
        ),
        None => format!(
            "Ship log & tournament desk: {pb_str}. Head down to Engineering (`SIM DRILL gunnery`) during transit or type `+ship/orders`."
        ),
    }
}

/// Dynamic Look line appended to a ship's `hold` compartment by `ShipLook` (Wave 199).
#[must_use]
pub fn hold_console_line(class_word: &str) -> String {
    format!(
        "Cargo manifest console ({class_word}): bolted beside the deck walkway — type `+ship/hold` to audit stowed cargo, reaction mass, and crew provisions."
    )
}

/// Structured JSON payload describing a ship's Engineering simulator bay and the
/// Co-op Async Sim Tournament leaderboard — shared by `room.view` ambient and `port.trade`.
#[must_use]
pub fn bay_json(w: &World, looker: ObjId, view: &HullView<'_>) -> serde_json::Value {
    let hull = view.hull();
    let hull_name = display_name(w, hull);
    let ship_class = view.class_word().to_owned();
    let spec = ShipSimSpec::for_unit(view.unit.as_str());
    let (relay_delay_s, relay_summary) = relay_status(w, hull);

    let bay = w
        .module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().bay(hull));
    let in_pod = seated(w, looker).is_some_and(|seat| seat.hull == hull);
    let match_state = bay.map_or("idle", |b| b.state.as_str());
    let active_drill = bay.and_then(|b| b.active_drill);
    let ai_fill = bay.map_or(1_u8, |b| b.ai_side_size);
    let mode_word = bay.map_or("skirmish", |b| b.mode.as_str());

    let mut my_team: Option<&'static str> = None;
    let mut my_slot: Option<u8> = None;
    let mut my_unit: Option<String> = None;
    let mut slots_json = Vec::new();
    if let Some(bay) = bay {
        for slot in &bay.slots {
            let side = slot.team.as_str();
            let unit_id = slot
                .unit_type
                .as_deref()
                .unwrap_or(spec.default_unit)
                .to_owned();
            if slot.pilot == looker {
                my_team = Some(side);
                my_slot = Some(slot.index);
                my_unit = Some(unit_id.clone());
            }
            slots_json.push(serde_json::json!({
                "team": side,
                "index": slot.index,
                "pilot": slot.pilot.to_string(),
                "pilot_name": display_name(w, slot.pilot),
                "unit": unit_id,
                "seated": slot.seated && !slot.left,
            }));
        }
    }

    serde_json::json!({
        "is_ship_sim": true,
        "room": ENGINEERING_ROOM_ID,
        "in_pod": in_pod,
        "arena": PROVING_GROUND,
        "hull_id": hull.to_string(),
        "hull_name": hull_name,
        "ship_class": ship_class,
        "rig_name": spec.rig_name,
        "rig_flavor": spec.flavor,
        "max_pods": spec.max_pods,
        "max_ai_per_side": spec.max_ai_per_side,
        "default_unit": spec.default_unit,
        "relay_delay_s": relay_delay_s,
        "relay_summary": relay_summary,
        "match_state": match_state,
        "mode": mode_word,
        "active_drill": active_drill,
        "ai_fill": ai_fill,
        "my_team": my_team,
        "my_slot": my_slot,
        "my_unit": my_unit,
        "slots": slots_json,
        "last_debrief": bay
            .and_then(|b| b.last_debrief.as_ref())
            .map(ShipSimDebrief::to_json),
        "tournaments": tournaments_json(w, looker),
    })
}

/// Structured Async Sim Tournament catalog + top leaderboard entries (also attached to
/// the OOC Simulator Centre payload so pilots can compare rankings everywhere).
#[must_use]
pub fn tournaments_json(w: &World, looker: ObjId) -> serde_json::Value {
    let board = w
        .module_state::<TacsimStore>()
        .map(TacsimStore::sim_tournament);
    let drills: Vec<serde_json::Value> = TOURNAMENT_DRILLS
        .iter()
        .map(|drill| {
            let rows = board.map_or(&[][..], |b| b.rows(drill.id));
            let pb = board.and_then(|b| b.personal_best(drill.id, looker));
            let top: Vec<serde_json::Value> = rows
                .iter()
                .take(10)
                .enumerate()
                .map(|(idx, row)| {
                    serde_json::json!({
                        "rank": idx + 1,
                        "pilot_name": row.pilot_name,
                        "hull_name": row.hull_name,
                        "ship_class": row.ship_class,
                        "score": row.score,
                        "medal": classify_drill_medal(row.score, &row.outcome),
                        "elapsed_ms": row.elapsed_ms,
                        "kills": row.kills,
                        "hits": row.hits,
                        "shots": row.shots,
                        "integrity_pct": row.integrity_pct,
                        "outcome": row.outcome,
                        "digest": row.digest,
                        "relay_delay_s": row.relay_delay_s,
                    })
                })
                .collect();
            serde_json::json!({
                "id": drill.id,
                "title": drill.title,
                "summary": drill.summary,
                "mode": drill.mode.as_str(),
                "player_unit": drill.player_unit,
                "enemy_count": drill.enemy_count,
                "target_s": drill.target_ms / 1_000,
                "my_best_score": pb.map(|(_, row)| row.score),
                "my_best_rank": pb.map(|(rank, _)| rank),
                "my_best_medal": pb.map(|(_, row)| classify_drill_medal(row.score, &row.outcome)),
                "leaderboard": top,
            })
        })
        .collect();
    serde_json::Value::Array(drills)
}

/// Enrich an `arena.cockpit` keyframe payload with live onboard ship simulator drill
/// and voyage telemetry whenever `pilot` is seated in an Engineering combat pod.
///
/// Leaves OOC Simulator Center and IC field cockpit frames completely untouched.
#[must_use]
pub fn cockpit_payload(
    w: &World,
    pilot: ObjId,
    mut payload: serde_json::Value,
) -> serde_json::Value {
    let Some(seat) = seated(w, pilot) else {
        return payload;
    };
    let Some(bay) = w
        .module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().bay(seat.hull))
    else {
        return payload;
    };
    let Some(obj) = payload.as_object_mut() else {
        return payload;
    };

    let drill = bay.active_drill.and_then(find_drill);
    let (relay_delay_s, _) = relay_status(w, seat.hull);
    let docked = matches!(berth_of(w, seat.hull), Berth::Docked { .. });
    let passage = crate::port::voyage::passage_summary_json(w, seat.hull);
    let voyage_dest = passage
        .as_ref()
        .and_then(|p| p.get("destination"))
        .and_then(serde_json::Value::as_str)
        .map(str::to_owned);
    let voyage_eta_s = passage
        .as_ref()
        .and_then(|p| p.get("eta_real_seconds"))
        .and_then(serde_json::Value::as_u64);
    let voyage_pct = passage
        .as_ref()
        .and_then(|p| p.get("progress_permille"))
        .and_then(serde_json::Value::as_u64)
        .map(|pm| (pm / 10).min(100));
    let voyage_summary = passage
        .as_ref()
        .and_then(|p| p.get("summary"))
        .and_then(serde_json::Value::as_str)
        .map(str::to_owned);

    let board = w
        .module_state::<TacsimStore>()
        .map(TacsimStore::sim_tournament);
    let pb = drill.and_then(|d| board.and_then(|b| b.personal_best(d.id, pilot)));
    let my_best_rank = pb.map(|(rank, _)| rank);
    let my_best_score = pb.map(|(_, row)| row.score);
    let my_best_medal = pb.map(|(_, row)| classify_drill_medal(row.score, &row.outcome));
    let leader = drill.and_then(|d| board.and_then(|b| b.rows(d.id).first()));
    let leader_pilot = leader.map(|row| row.pilot_name.clone());
    let leader_score = leader.map(|row| row.score);
    let leader_elapsed_s = leader.map(|row| (row.elapsed_ms.max(0) + 500) / 1_000);
    let (pace_target_label, pace_target_score, pace_target_s) = if let Some(d) = drill {
        if let Some(top) = leader {
            let lbl = if top.pilot_id == pilot.0 {
                "Personal Best"
            } else {
                "#1 Ghost"
            };
            (
                Some(lbl),
                Some(top.score),
                Some((top.elapsed_ms.max(0) + 500) / 1_000),
            )
        } else {
            (Some("Gold Par"), Some(9_000), Some(d.target_ms / 1_000))
        }
    } else {
        (None, None, None)
    };

    obj.insert(
        "ship_sim".to_owned(),
        serde_json::json!({
            "rig_name": bay.spec.rig_name,
            "hull_name": bay.hull_name,
            "ship_class": bay.ship_class,
            "mode": bay.mode.as_str(),
            // Whether another person sits in a pod of this bay: the match ends with the last who leaves.
            "others": bay.live_human_count() > 1,
            "active_drill": drill.map(|d| d.id),
            "drill_title": drill.map(|d| d.title),
            "target_s": drill.map(|d| d.target_ms / 1_000),
            "my_best_score": my_best_score,
            "my_best_rank": my_best_rank,
            "my_best_medal": my_best_medal,
            "leader_pilot": leader_pilot,
            "leader_score": leader_score,
            "leader_elapsed_s": leader_elapsed_s,
            "pace_target_label": pace_target_label,
            "pace_target_score": pace_target_score,
            "pace_target_s": pace_target_s,
            "relay_delay_s": relay_delay_s,
            "docked": docked,
            "voyage_dest": voyage_dest,
            "voyage_eta_s": voyage_eta_s,
            "voyage_pct": voyage_pct,
            "voyage_summary": voyage_summary,
        }),
    );
    payload
}

/// Pipe a high-priority ship intercom notice directly into the cockpit feed of every
/// crewmember currently seated inside `hull`'s Engineering simulator pods when the vessel
/// arrives at port — without aborting or interrupting their active drill.
pub fn notify_hull_arrived(ctx: &mut Ctx<'_>, hull: ObjId, docks_line: &str) {
    let seated_pilots: Vec<ObjId> = ctx
        .w
        .module_state::<crate::match_::MatchBook>()
        .map(|book| {
            book.ship_sims()
                .pilot_seats
                .iter()
                .filter(|(_, seat)| seat.hull == hull)
                .map(|(pilot, _)| *pilot)
                .collect()
        })
        .unwrap_or_default();
    if seated_pilots.is_empty() {
        return;
    }
    let msg = format!(
        "[SHIP INTERCOM] {docks_line} Type `EXIT` when ready to climb out of your simulator pod and step ashore."
    );
    for pilot in seated_pilots {
        ctx.out.sys_to_actor(pilot, NOTICE_CATEGORY, msg.clone());
    }
}

// ---------------------------------------------------------------------------
// Ship-local `SIM` command dispatch
// ---------------------------------------------------------------------------

/// Ensure a bay row exists for the hull and update its live metadata.
fn ensure_bay(
    book: &mut ShipSimBook,
    hull: ObjId,
    hull_name: String,
    ship_class: String,
    spec: ShipSimSpec,
    engineering_room: ObjId,
) -> &mut ShipSimBay {
    let bay = book
        .bays
        .entry(hull)
        .or_insert_with(|| ShipSimBay::new(hull, hull_name.clone(), ship_class.clone(), spec));
    bay.hull_name = hull_name;
    bay.ship_class = ship_class;
    bay.spec = spec;
    bay.engineering_room = Some(engineering_room);
    bay
}

/// Resolve the ship bay for `ctx.actor` (standing in Engineering or seated in a pod).
fn resolve_bay_context(
    w: &World,
    actor: ObjId,
) -> Result<(ObjId, ObjId, String, String, ShipSimSpec), SimError> {
    if let Some(seat) = seated(w, actor)
        && let Some((view, _)) = hull_of_room(w, seat.engineering_room)
    {
        return Ok((
            view.hull(),
            seat.engineering_room,
            display_name(w, view.hull()),
            view.class_word().to_owned(),
            ShipSimSpec::for_unit(view.unit.as_str()),
        ));
    }
    let Some((view, room)) = engineering_hull_of(w, actor) else {
        return Err(SimError::OutsideCentre);
    };
    Ok((
        view.hull(),
        room,
        display_name(w, view.hull()),
        view.class_word().to_owned(),
        ShipSimSpec::for_unit(view.unit.as_str()),
    ))
}

/// Render `SIM TOURNAMENT [drill]` to `ctx.actor` — works both aboard ships and in the
/// OOC Simulator Centre.
pub fn show_tournament(ctx: &mut Ctx<'_>, filter: &str) -> Result<(), SimError> {
    lobby::require_layer(ctx.w)?;
    let actor = ctx.actor;
    let board = ctx
        .w
        .module_state::<TacsimStore>()
        .map(TacsimStore::sim_tournament)
        .cloned()
        .unwrap_or_default();

    let relay_note = engineering_hull_of(ctx.w, actor)
        .map(|(view, _)| relay_status(ctx.w, view.hull()).1)
        .unwrap_or_else(|| {
            "OOC Simulator Center terminal — full Co-op async leaderboard".to_owned()
        });

    let trimmed = filter.trim();
    if !trimmed.is_empty() {
        let Some(drill) = find_drill(trimmed) else {
            let names: Vec<&str> = TOURNAMENT_DRILLS.iter().map(|d| d.id).collect();
            return Err(SimError::InvalidInput(format!(
                "Unknown drill `{trimmed}`. Available drills: {}.",
                names.join(", ")
            )));
        };
        let mut lines = vec![
            format!(
                "=== Async Sim Tournament: {} (`{}`) ===",
                drill.title, drill.id
            ),
            format!(
                "  {} (seed 0x{:x}, par {}s)",
                drill.summary,
                drill.seed,
                drill.target_ms / 1_000
            ),
            format!("  Relay: {relay_note}"),
        ];
        let rows = board.rows(drill.id);
        if rows.is_empty() {
            lines.push(format!(
                "  No verified runs recorded yet. Launch from Engineering with `SIM DRILL {}`.",
                drill.id
            ));
        } else {
            for (idx, row) in rows.iter().take(10).enumerate() {
                let marker = if row.pilot_id == actor.0 {
                    " (you)"
                } else {
                    ""
                };
                let secs = row.elapsed_ms / 1_000;
                lines.push(format!(
                    "  #{:<2} {:<18} {:>6} pts · {:>3}s · {:<4} · {} [{}] · digest {} · +{}s lag{}",
                    idx + 1,
                    row.pilot_name,
                    row.score,
                    secs,
                    row.outcome,
                    row.hull_name,
                    row.ship_class,
                    row.digest,
                    row.relay_delay_s,
                    marker,
                ));
            }
        }
        for line in lines {
            ctx.out.sys_to_actor(actor, NOTICE_CATEGORY, line);
        }
        return Ok(());
    }

    let mut lines = vec![
        "=== Co-op Async Sim Tournament Leaderboard ===".to_owned(),
        format!("  Relay: {relay_note}"),
        "  Each ship runs hull-isolated pods locally; deterministic digests sync at light delay."
            .to_owned(),
    ];
    for drill in TOURNAMENT_DRILLS {
        let rows = board.rows(drill.id);
        let leader = rows.first().map_or_else(
            || "no runs yet".to_owned(),
            |r| {
                format!(
                    "1st {} ({} pts · {}s · {})",
                    r.pilot_name,
                    r.score,
                    r.elapsed_ms / 1_000,
                    r.hull_name
                )
            },
        );
        let pb = board
            .personal_best(drill.id, actor)
            .map_or_else(String::new, |(rank, r)| {
                format!(" | Your best: #{rank} ({} pts)", r.score)
            });
        lines.push(format!(
            "  [{:<10}] {} — {}{}",
            drill.id, drill.title, leader, pb
        ));
        lines.push(format!("               {}", drill.summary));
    }
    lines.push("  Run `SIM DRILL <id>` in your ship's Engineering bay, or `SIM TOURNAMENT <id>` for full rankings.".to_owned());
    for line in lines {
        ctx.out.sys_to_actor(actor, NOTICE_CATEGORY, line);
    }
    Ok(())
}

/// Dispatch any `SIM` selector when the caller is in a ship's Engineering bay (or seated
/// in an onboard sim pod).
pub fn handle_sim(
    ctx: &mut Ctx<'_>,
    selector: crate::match_::Selector,
    rest: &str,
) -> Result<(), SimError> {
    use crate::match_::Selector;
    lobby::require_layer(ctx.w)?;
    match selector {
        Selector::Status => cmd_status(ctx),
        Selector::PartyId => cmd_team(ctx, rest),
        Selector::Leave => cmd_leave(ctx),
        Selector::Unit => cmd_unit(ctx, rest),
        Selector::Ai => cmd_ai(ctx, rest),
        Selector::Mode => cmd_mode(ctx, rest),
        Selector::Range => cmd_range(ctx, rest),
        Selector::Start => cmd_start(ctx, None),
        Selector::Drill => cmd_drill(ctx, rest),
        Selector::Tournament => show_tournament(ctx, rest),
        Selector::Abort => cmd_abort(ctx),
        Selector::Concede => cmd_concede(ctx),
        Selector::History => cmd_history(ctx),
        Selector::Report | Selector::Replay => {
            ctx.out.sys_to_actor(
                ctx.actor,
                NOTICE_CATEGORY,
                "Onboard simulator bays keep live debrief summaries in `SIM HISTORY` and verified tournament scores in `SIM TOURNAMENT`. Full multi-gigabyte replay tapes are archived at the OOC Simulator Center.",
            );
            Ok(())
        }
        Selector::Mind => {
            ctx.out.sys_to_actor(
                ctx.actor,
                NOTICE_CATEGORY,
                "Onboard simulator bays run hull-isolated Standard Doctrine fill minds to stay within ship engineering power budgets.",
            );
            Ok(())
        }
    }
}

fn cmd_status(ctx: &mut Ctx<'_>) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let (_, relay_line) = relay_status(ctx.w, hull);

    let (
        state_str,
        mode_str,
        ai_side_size,
        slots_snapshot,
        active_drill,
        range_targets,
        last_summary,
    ) = {
        let book = ctx
            .w
            .module_state_mut::<crate::match_::MatchBook>()
            .ok_or(SimError::Unavailable)?;
        let bay = ensure_bay(
            book.ship_sims_mut(),
            hull,
            hull_name.clone(),
            ship_class.clone(),
            spec,
            room,
        );
        (
            bay.state.as_str(),
            bay.mode.as_str(),
            bay.ai_side_size,
            bay.slots.clone(),
            bay.active_drill,
            bay.range_targets,
            bay.last_summary.clone(),
        )
    };
    let mut lines = vec![
        format!("=== {hull_name} [{ship_class}] — {} ===", spec.rig_name),
        format!("  {}", spec.flavor),
        format!(
            "  Status: {state_str} | Mode: {mode_str} | AI fill: {ai_side_size}/side (max {}) | Pods: {}/{}",
            spec.max_ai_per_side,
            slots_snapshot.len(),
            spec.max_pods,
        ),
        format!("  Telemetry: {relay_line}"),
    ];
    if let Some(drill_id) = active_drill
        && let Some(drill) = find_drill(drill_id)
    {
        lines.push(format!(
            "  Active Tournament Drill: {} (`{}`)",
            drill.title, drill.id
        ));
    }
    if let Some(targets) = range_targets {
        lines.push(format!(
            "  Target Range: {targets} stationary target(s) on Blue"
        ));
    }
    if slots_snapshot.is_empty() {
        lines.push("  Pods: all vacant — type `SIM DRILL gunnery` for instant tournament training, or `SIM START` for a quick AI skirmish.".to_owned());
    } else {
        for slot in &slots_snapshot {
            let unit_word = slot
                .unit_type
                .as_deref()
                .unwrap_or(spec.default_unit)
                .rsplit('.')
                .next()
                .unwrap_or("line_tank");
            let seat_word = if slot.seated && !slot.left {
                "in pod"
            } else if slot.left {
                "exited"
            } else {
                "claimed"
            };
            lines.push(format!(
                "  {} pod {}: {} [{} · {}]",
                slot.team.as_str().to_uppercase(),
                slot.index,
                display_name(ctx.w, slot.pilot),
                unit_word,
                seat_word,
            ));
        }
    }
    if let Some(summary) = &last_summary {
        lines.push(format!("  Last run: {summary}"));
    }
    lines.push("  Drills: `SIM DRILL gunnery` | `gauntlet` | `ford_hold` | `biped_duel` | `SIM TOURNAMENT`".to_owned());
    for line in lines {
        ctx.out.sys_to_actor(actor, NOTICE_CATEGORY, line);
    }
    Ok(())
}

fn cmd_team(ctx: &mut Ctx<'_>, rest: &str) -> Result<(), SimError> {
    let actor = ctx.actor;
    let team = match rest.trim().to_ascii_lowercase().as_str() {
        "red" => PartyId::RED,
        "blue" => PartyId::BLUE,
        _ => {
            return Err(SimError::InvalidInput(
                "Which side? `SIM TEAM red` or `SIM TEAM blue`.".to_owned(),
            ));
        }
    };
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let (index, unit_word) = {
        let book = ctx
            .w
            .module_state_mut::<crate::match_::MatchBook>()
            .ok_or(SimError::Unavailable)?;
        let bay = ensure_bay(
            book.ship_sims_mut(),
            hull,
            hull_name.clone(),
            ship_class,
            spec,
            room,
        );
        if bay.state == MatchState::Running {
            return Err(SimError::WrongState {
                state: bay.state.as_str(),
            });
        }
        if matches!(
            bay.state,
            MatchState::Ended | MatchState::Aborted | MatchState::Void
        ) {
            bay.reset_to_idle();
        }
        // Allow switching sides cleanly if already claimed.
        let preserved_unit = bay.slot_of_pilot(actor).and_then(|s| s.unit_type.clone());
        bay.slots.retain(|s| s.pilot != actor);
        if bay.slots.len() >= usize::from(spec.max_pods) {
            return Err(SimError::InvalidInput(format!(
                "All {} simulator pod(s) aboard {hull_name} are already claimed.",
                spec.max_pods
            )));
        }
        let Some(index) = bay.next_team_index(team) else {
            return Err(SimError::InvalidInput(format!(
                "No open pod left on {} aboard {hull_name}.",
                team.as_str()
            )));
        };
        let unit_word = preserved_unit
            .as_deref()
            .unwrap_or(spec.default_unit)
            .rsplit('.')
            .next()
            .unwrap_or("line_tank")
            .to_owned();
        bay.slots.push(ShipSimSlot {
            team,
            index,
            pilot: actor,
            unit_type: preserved_unit,
            virtual_unit: None,
            seated: false,
            left: false,
        });
        bay.state = MatchState::Selection;
        (index, unit_word)
    };
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!(
            "You claim {} pod {} aboard {hull_name} ({unit_word}). Type `SIM START` to jack in, or `SIM UNIT <type>` to change chassis.",
            team.as_str(),
            index
        ),
    );
    Ok(())
}

fn cmd_leave(ctx: &mut Ctx<'_>) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let was_running = {
        let book = ctx
            .w
            .module_state_mut::<crate::match_::MatchBook>()
            .ok_or(SimError::Unavailable)?;
        let bay = ensure_bay(
            book.ship_sims_mut(),
            hull,
            hull_name.clone(),
            ship_class,
            spec,
            room,
        );
        if bay.state == MatchState::Running {
            true
        } else {
            let before = bay.slots.len();
            bay.slots.retain(|s| s.pilot != actor);
            if bay.slots.len() == before {
                return Err(SimError::NoSlot);
            }
            if bay.slots.is_empty() {
                bay.reset_to_idle();
            }
            false
        }
    };
    if was_running {
        return Err(SimError::InvalidInput(
            "A simulation is running — type `EXIT` to climb out of your pod or `SIM ABORT` to stop it.".to_owned(),
        ));
    }
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!("You step away from the simulator pod aboard {hull_name}."),
    );
    Ok(())
}

fn cmd_unit(ctx: &mut Ctx<'_>, rest: &str) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let trimmed = rest.trim();

    let fieldable = fieldable_unit_ids(ctx.w);
    if trimmed.is_empty() {
        let short_list: Vec<&str> = fieldable
            .iter()
            .map(|id| id.as_str().rsplit('.').next().unwrap_or(id.as_str()))
            .collect();
        let current = ctx
            .w
            .module_state::<crate::match_::MatchBook>()
            .and_then(|book| book.ship_sims().bay(hull))
            .and_then(|bay| bay.slot_of_pilot(actor))
            .and_then(|slot| slot.unit_type.as_deref())
            .unwrap_or(spec.default_unit);
        ctx.out.sys_to_actor(
            actor,
            NOTICE_CATEGORY,
            format!(
                "Available simulator chassis: {}. Your current pod default: {}.",
                short_list.join(", "),
                current.rsplit('.').next().unwrap_or(current)
            ),
        );
        return Ok(());
    }

    let resolved = resolve_fieldable_unit(ctx.w, trimmed).ok_or_else(|| {
        SimError::InvalidInput(format!(
            "Unknown or non-combat chassis `{trimmed}`. Type `SIM UNIT` to list available simulator units."
        ))
    })?;

    {
        let book = ctx
            .w
            .module_state_mut::<crate::match_::MatchBook>()
            .ok_or(SimError::Unavailable)?;
        let bay = ensure_bay(
            book.ship_sims_mut(),
            hull,
            hull_name.clone(),
            ship_class,
            spec,
            room,
        );
        if bay.state == MatchState::Running {
            return Err(SimError::WrongState {
                state: bay.state.as_str(),
            });
        }
        if matches!(
            bay.state,
            MatchState::Ended | MatchState::Aborted | MatchState::Void
        ) {
            bay.reset_to_idle();
        }
        if let Some(slot) = bay.slot_of_pilot_mut(actor) {
            slot.unit_type = Some(SmolStr::new(resolved.as_str()));
        } else {
            if bay.slots.len() >= usize::from(spec.max_pods) {
                return Err(SimError::InvalidInput(format!(
                    "All {} simulator pod(s) aboard {hull_name} are already claimed.",
                    spec.max_pods
                )));
            }
            let index = bay.next_team_index(PartyId::RED).unwrap_or(1);
            bay.slots.push(ShipSimSlot {
                team: PartyId::RED,
                index,
                pilot: actor,
                unit_type: Some(SmolStr::new(resolved.as_str())),
                virtual_unit: None,
                seated: false,
                left: false,
            });
            bay.state = MatchState::Selection;
        }
    }

    let short = resolved
        .as_str()
        .rsplit('.')
        .next()
        .unwrap_or(resolved.as_str());
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!("Your simulator pod aboard {hull_name} is now loaded with `{short}`."),
    );
    Ok(())
}

fn cmd_ai(ctx: &mut Ctx<'_>, rest: &str) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let trimmed = rest.trim();
    if trimmed.is_empty() {
        let current = ctx
            .w
            .module_state::<crate::match_::MatchBook>()
            .and_then(|book| book.ship_sims().bay(hull))
            .map_or(1_u8, |bay| bay.ai_side_size);
        ctx.out.sys_to_actor(
            actor,
            NOTICE_CATEGORY,
            format!(
                "{} AI fill: {current} unit(s) per side (rig capacity: up to {}v{}).",
                spec.rig_name, spec.max_ai_per_side, spec.max_ai_per_side
            ),
        );
        return Ok(());
    }
    let count: u8 = trimmed.parse().map_err(|_| {
        SimError::InvalidInput(format!(
            "How many units per side? `SIM AI 1` through `SIM AI {}` (or `0` for human-only crew sparring).",
            spec.max_ai_per_side
        ))
    })?;
    if count > spec.max_ai_per_side {
        return Err(SimError::InvalidInput(format!(
            "{} can compute at most {} units per side.",
            spec.rig_name, spec.max_ai_per_side
        )));
    }
    let book = ctx
        .w
        .module_state_mut::<crate::match_::MatchBook>()
        .ok_or(SimError::Unavailable)?;
    let bay = ensure_bay(
        book.ship_sims_mut(),
        hull,
        hull_name.clone(),
        ship_class,
        spec,
        room,
    );
    if bay.state == MatchState::Running {
        return Err(SimError::WrongState {
            state: bay.state.as_str(),
        });
    }
    bay.ai_side_size = count;
    bay.range_targets = None;
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!("Aboard {hull_name}: AI fill set to {count} unit(s) per side."),
    );
    Ok(())
}

fn cmd_mode(ctx: &mut Ctx<'_>, rest: &str) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let trimmed = rest.trim();
    if trimmed.is_empty() {
        let mode = ctx
            .w
            .module_state::<crate::match_::MatchBook>()
            .and_then(|book| book.ship_sims().bay(hull))
            .map_or(MatchMode::Skirmish, |bay| bay.mode);
        ctx.out.sys_to_actor(
            actor,
            NOTICE_CATEGORY,
            format!(
                "Simulator mode aboard {hull_name}: {} (supported: skirmish, hold).",
                mode.as_str()
            ),
        );
        return Ok(());
    }
    let mode = match trimmed.to_ascii_lowercase().as_str() {
        "skirmish" => MatchMode::Skirmish,
        "hold" => MatchMode::Hold,
        _ => {
            return Err(SimError::InvalidInput(
                "Unknown mode. Use `SIM MODE skirmish` or `SIM MODE hold`.".to_owned(),
            ));
        }
    };
    let book = ctx
        .w
        .module_state_mut::<crate::match_::MatchBook>()
        .ok_or(SimError::Unavailable)?;
    let bay = ensure_bay(
        book.ship_sims_mut(),
        hull,
        hull_name.clone(),
        ship_class,
        spec,
        room,
    );
    if bay.state == MatchState::Running {
        return Err(SimError::WrongState {
            state: bay.state.as_str(),
        });
    }
    bay.mode = mode;
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!(
            "Simulator mode aboard {hull_name} set to {}.",
            mode.as_str()
        ),
    );
    Ok(())
}

fn cmd_range(ctx: &mut Ctx<'_>, rest: &str) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let trimmed = rest.trim();
    if trimmed.is_empty() {
        let current = ctx
            .w
            .module_state::<crate::match_::MatchBook>()
            .and_then(|book| book.ship_sims().bay(hull))
            .and_then(|bay| bay.range_targets);
        let msg = match current {
            Some(n) => format!("Target range armed aboard {hull_name}: {n} stationary target(s)."),
            None => format!(
                "No target range armed aboard {hull_name}. Use `SIM RANGE 1`..`{}` then `SIM START`.",
                spec.max_ai_per_side
            ),
        };
        ctx.out.sys_to_actor(actor, NOTICE_CATEGORY, msg);
        return Ok(());
    }
    let count: u8 = trimmed.parse().map_err(|_| {
        SimError::InvalidInput(format!(
            "How many stationary targets? `SIM RANGE 1` through `SIM RANGE {}`.",
            spec.max_ai_per_side
        ))
    })?;
    if count == 0 || count > spec.max_ai_per_side {
        return Err(SimError::InvalidInput(format!(
            "Pick between 1 and {} range targets.",
            spec.max_ai_per_side
        )));
    }
    let book = ctx
        .w
        .module_state_mut::<crate::match_::MatchBook>()
        .ok_or(SimError::Unavailable)?;
    let bay = ensure_bay(
        book.ship_sims_mut(),
        hull,
        hull_name.clone(),
        ship_class,
        spec,
        room,
    );
    if bay.state == MatchState::Running {
        return Err(SimError::WrongState {
            state: bay.state.as_str(),
        });
    }
    bay.range_targets = Some(count);
    bay.mode = MatchMode::Skirmish;
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!("Target range armed aboard {hull_name}: {count} stationary target(s). Type `SIM START` to jack in."),
    );
    Ok(())
}

fn cmd_drill(ctx: &mut Ctx<'_>, rest: &str) -> Result<(), SimError> {
    let trimmed = rest.trim();
    if trimmed.is_empty() {
        return show_tournament(ctx, "");
    }
    let Some(drill) = find_drill(trimmed) else {
        let slugs: Vec<&str> = TOURNAMENT_DRILLS.iter().map(|d| d.id).collect();
        return Err(SimError::InvalidInput(format!(
            "Unknown drill `{trimmed}`. Choose one of: {}.",
            slugs.join(", ")
        )));
    };
    cmd_start(ctx, Some(drill))
}

fn cmd_start(ctx: &mut Ctx<'_>, drill: Option<&'static TournamentDrill>) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;

    if seated(ctx.w, actor).is_some() {
        return Err(SimError::InvalidInput(
            "You are already inside a running simulator pod. Type `EXIT` or `SIM ABORT` first."
                .to_owned(),
        ));
    }

    let (arena_cfg, match_cfg, sensors_cfg) = lobby::configs(ctx.w).ok_or(SimError::Unavailable)?;
    let minds_cfg = lobby::minds_config(ctx.w).unwrap_or_default();
    let arena_id = SmolStr::new_static(PROVING_GROUND);
    let definition = definition_for(ctx.w, &arena_id)
        .map_err(|err| SimError::InvalidInput(format!("Arena ground unavailable: {err}")))?
        .ok_or(SimError::Unavailable)?;
    let catalog = ctx
        .w
        .module_state::<TacsimStore>()
        .map(|slot| slot.definitions().clone())
        .unwrap_or_default();

    let world_now = ctx.w.now();
    let present_in_room: Vec<ObjId> = ctx
        .w
        .module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().bay(hull))
        .map(|bay| {
            bay.slots
                .iter()
                .map(|slot| slot.pilot)
                .filter(|pilot| {
                    *pilot == actor || ctx.w.get(*pilot).and_then(|o| o.location) == Some(room)
                })
                .collect()
        })
        .unwrap_or_default();

    // Prepare slot roster + mode + match_id under one deterministic plan.
    let (match_id, mode, seed, planned_units) = {
        let book = ctx
            .w
            .module_state_mut::<crate::match_::MatchBook>()
            .ok_or(SimError::Unavailable)?;
        let bay_state = book
            .ship_sims()
            .bay(hull)
            .map_or(MatchState::Idle, |b| b.state);
        if bay_state == MatchState::Running {
            return Err(SimError::InvalidInput(format!(
                "A simulation is already running aboard {hull_name}. Wait for it to finish or type `SIM ABORT`."
            )));
        }

        let match_id = book.ship_sims_mut().mint_match_id();
        let bay = ensure_bay(
            book.ship_sims_mut(),
            hull,
            hull_name.clone(),
            ship_class.clone(),
            spec,
            room,
        );
        if matches!(
            bay.state,
            MatchState::Ended | MatchState::Aborted | MatchState::Void
        ) {
            bay.reset_to_idle();
        }

        if let Some(drill) = drill {
            // Standardized solo Async Sim Tournament drill: deterministic roster & seed.
            bay.slots.clear();
            bay.active_drill = Some(drill.id);
            bay.range_targets = None;
            bay.mode = drill.mode;
            let mut mode = drill.mode;
            if !definition.supports(mode) {
                mode = MatchMode::Skirmish;
                bay.mode = mode;
            }
            let red_unit_id = ShipSimBook::virtual_unit_id(match_id, 0);
            bay.slots.push(ShipSimSlot {
                team: PartyId::RED,
                index: 1,
                pilot: actor,
                unit_type: Some(SmolStr::new_static(drill.player_unit)),
                virtual_unit: Some(red_unit_id),
                seated: true,
                left: false,
            });
            let mut units: Vec<(ObjId, PartyId, u8, SmolStr, Option<ObjId>)> = vec![(
                red_unit_id,
                PartyId::RED,
                1,
                SmolStr::new_static(drill.player_unit),
                Some(actor),
            )];
            let mut ordinal: u8 = 1;
            for ally_i in 0..drill.ally_count {
                let uid = ShipSimBook::virtual_unit_id(match_id, ordinal);
                ordinal = ordinal.saturating_add(1);
                units.push((
                    uid,
                    PartyId::RED,
                    ally_i.saturating_add(2),
                    SmolStr::new_static(drill.ally_unit),
                    None,
                ));
            }
            let mut enemies = Vec::new();
            for enemy_i in 0..drill.enemy_count {
                let uid = ShipSimBook::virtual_unit_id(match_id, ordinal);
                ordinal = ordinal.saturating_add(1);
                enemies.push(uid);
                units.push((
                    uid,
                    PartyId::BLUE,
                    enemy_i.saturating_add(1),
                    SmolStr::new_static(drill.enemy_unit),
                    None,
                ));
            }
            bay.enemy_units = enemies;
            (match_id, mode, drill.seed, units)
        } else {
            // Custom onboard combat / crew sparring / target range.
            bay.active_drill = None;
            // Remove claimed slots whose pilots walked away from Engineering before launch.
            bay.slots
                .retain(|slot| slot.pilot == actor || present_in_room.contains(&slot.pilot));
            if bay.slots.is_empty() {
                bay.slots.push(ShipSimSlot {
                    team: PartyId::RED,
                    index: 1,
                    pilot: actor,
                    unit_type: None,
                    virtual_unit: None,
                    seated: false,
                    left: false,
                });
            }
            let mut mode = bay.mode;
            if !definition.supports(mode) {
                mode = MatchMode::Skirmish;
                bay.mode = mode;
            }
            let mut units: Vec<(ObjId, PartyId, u8, SmolStr, Option<ObjId>)> = Vec::new();
            let mut ordinal: u8 = 0;
            let mut red_count: u8 = 0;
            let mut blue_count: u8 = 0;
            for slot in &mut bay.slots {
                let uid = ShipSimBook::virtual_unit_id(match_id, ordinal);
                ordinal = ordinal.saturating_add(1);
                slot.virtual_unit = Some(uid);
                slot.seated = true;
                slot.left = false;
                let schema = slot
                    .unit_type
                    .clone()
                    .unwrap_or_else(|| SmolStr::new_static(spec.default_unit));
                if slot.team == PartyId::RED {
                    red_count = red_count.saturating_add(1);
                } else {
                    blue_count = blue_count.saturating_add(1);
                }
                units.push((uid, slot.team, slot.index, schema, Some(slot.pilot)));
            }
            let target_per_side = bay.ai_side_size.clamp(1, spec.max_ai_per_side);
            let mut enemies = Vec::new();
            if let Some(targets) = bay.range_targets {
                for idx in 1..=targets {
                    let uid = ShipSimBook::virtual_unit_id(match_id, ordinal);
                    ordinal = ordinal.saturating_add(1);
                    enemies.push(uid);
                    units.push((
                        uid,
                        PartyId::BLUE,
                        idx,
                        SmolStr::new_static("tacsim.unit.target_mk1"),
                        None,
                    ));
                }
            } else {
                // Fill both sides up to ai_side_size (minimum 1 enemy if Blue is empty).
                let red_goal = if bay.ai_side_size == 0 {
                    red_count
                } else {
                    red_count.max(target_per_side)
                };
                let blue_goal = if bay.ai_side_size == 0 && blue_count > 0 {
                    blue_count
                } else {
                    blue_count.max(target_per_side)
                };
                let mut next_red = red_count.saturating_add(1);
                while red_count < red_goal {
                    let uid = ShipSimBook::virtual_unit_id(match_id, ordinal);
                    ordinal = ordinal.saturating_add(1);
                    units.push((
                        uid,
                        PartyId::RED,
                        next_red,
                        SmolStr::new_static(spec.default_unit),
                        None,
                    ));
                    red_count = red_count.saturating_add(1);
                    next_red = next_red.saturating_add(1);
                }
                let mut next_blue = blue_count.saturating_add(1);
                while blue_count < blue_goal {
                    let uid = ShipSimBook::virtual_unit_id(match_id, ordinal);
                    ordinal = ordinal.saturating_add(1);
                    enemies.push(uid);
                    units.push((
                        uid,
                        PartyId::BLUE,
                        next_blue,
                        SmolStr::new_static(spec.default_unit),
                        None,
                    ));
                    blue_count = blue_count.saturating_add(1);
                    next_blue = next_blue.saturating_add(1);
                }
            }
            bay.enemy_units = enemies;
            let seed = crate::match_::opening_seed(arena_cfg.seed, match_id, world_now);
            (match_id, mode, seed, units)
        }
    };

    // Build virtual CustodyUnits purely in RAM from the loaded catalog.
    let mut custody_units: Vec<CustodyUnit> = Vec::with_capacity(planned_units.len());
    let mut pilots: Vec<Pilot> = Vec::new();
    let mut seat_bindings: Vec<(ObjId, VirtualSimSeat)> = Vec::new();
    let mut virtual_unit_records: Vec<(ObjId, VirtualSimUnit)> =
        Vec::with_capacity(planned_units.len());
    let mut taken: Vec<(u16, u16)> = Vec::new();

    for (uid, team, slot_idx, schema_id, pilot_opt) in &planned_units {
        let (cells, label) = build_virtual_tactical_unit(&catalog, schema_id.as_str(), *uid)
            .map_err(|err| {
                rollback_bay_on_start_failure(ctx.w, hull);
                SimError::InvalidInput(err)
            })?;
        let team_label = if *team == PartyId::RED { "Red" } else { "Blue" };
        virtual_unit_records.push((
            *uid,
            VirtualSimUnit {
                match_id,
                cells: cells.clone(),
                name: format!("{team_label} {label} {slot_idx}"),
            },
        ));
        let row = crate::arena::state::CostRow::read(&cells);
        let Some(pose) = opening_pose(&definition, *team, None, &mut taken, row) else {
            rollback_bay_on_start_failure(ctx.w, hull);
            return Err(SimError::InvalidInput(
                "No free opening cell in arena entry zone.".to_owned(),
            ));
        };
        let controller = if pilot_opt.is_some() {
            Controller::Pilot
        } else {
            Controller::Mind
        };
        let choice = SealChoice::unchosen();
        let terms = SealTerms {
            authored: choice.held.definition.clone(),
            selected_profiles: choice.profiles.clone(),
            classes: minds_cfg.classes,
            rom_cfg: arena_cfg.reflex.clone(),
            match_id,
            principal: pilot_opt
                .map(|id| crate::deliberation::order::CharacterRef::Character { id }),
            card: crate::arena::card::line(&arena_cfg.reflex),
            odds_floor_permille: minds_cfg.odds_floor_permille,
            engine_for_minds: choice.held.engine,
            rated: choice.held.rated,
            class_cap: minds_cfg.fill_class,
            identity: choice.held.identity.clone(),
            profiles: Vec::new(),
            fallback: None,
        };
        let custody = custody_unit(
            &catalog,
            cells,
            *uid,
            *team,
            pose,
            DEFAULT_GUNNERY,
            controller,
            *slot_idx,
            &terms,
        )
        .map_err(|err| {
            rollback_bay_on_start_failure(ctx.w, hull);
            SimError::InvalidInput(format!("Simulator unit seal refused: {err}"))
        })?;
        custody_units.push(custody);
        if let Some(pilot_id) = pilot_opt {
            pilots.push(Pilot {
                unit: *uid,
                pilot: *pilot_id,
                station: SmolStr::new_static(STATION),
                epoch: 1,
            });
            seat_bindings.push((
                *pilot_id,
                VirtualSimSeat {
                    hull,
                    match_id,
                    unit: *uid,
                    team: *team,
                    engineering_room: room,
                },
            ));
        }
    }

    let custody = CustodyOut {
        definition,
        units: custody_units,
        pilots,
        resolution: resolution_for(&catalog),
        seed,
        mode,
        host: crate::arena::FieldHost::all_hostile(),
    };

    if let Err(err) = open_match(ctx, match_id, custody, &arena_cfg, &match_cfg, &sensors_cfg) {
        rollback_bay_on_start_failure(ctx.w, hull);
        return Err(SimError::InvalidInput(format!(
            "Could not open onboard simulator: {err}"
        )));
    }

    if let Some(book) = ctx.w.module_state_mut::<crate::match_::MatchBook>() {
        let sims = book.ship_sims_mut();
        sims.match_to_hull.insert(match_id, hull);
        for (uid, record) in virtual_unit_records {
            sims.virtual_units.insert(uid, record);
        }
        for (pilot_id, seat) in &seat_bindings {
            sims.pilot_seats.insert(*pilot_id, seat.clone());
        }
        if let Some(bay) = sims.bays.get_mut(&hull) {
            bay.state = MatchState::Running;
            bay.match_id = Some(match_id);
        }
    }

    let (_, relay_line) = relay_status(ctx.w, hull);
    let headline = match drill {
        Some(d) => format!(
            "You jack into {} aboard {hull_name} — Async Tournament Drill: {} ({}). Type `STARTUP` to bring your reactor online, `EXIT` to abort and climb out.",
            spec.rig_name, d.title, d.summary
        ),
        None => format!(
            "You jack into {} aboard {hull_name} ({} · hull-isolated). Type `STARTUP` to bring your reactor online, `EXIT` to climb out.",
            spec.rig_name,
            mode.as_str()
        ),
    };
    for (pilot_id, _) in &seat_bindings {
        ctx.out
            .sys_to_actor(*pilot_id, NOTICE_CATEGORY, headline.clone());
        ctx.out.sys_to_actor(
            *pilot_id,
            NOTICE_CATEGORY,
            format!("Link telemetry: {relay_line}."),
        );
    }
    let seated_ids: Vec<ObjId> = seat_bindings.iter().map(|(p, _)| *p).collect();
    ctx.out.to_room(
        room,
        seated_ids,
        OutputEvent::Sys(RichText::tag(
            NOTICE_CATEGORY,
            format!(
                "{} engages the {} in Engineering.",
                display_name(ctx.w, actor),
                spec.rig_name
            ),
        )),
    );
    Ok(())
}

fn rollback_bay_on_start_failure(w: &mut World, hull: ObjId) {
    if let Some(book) = w.module_state_mut::<crate::match_::MatchBook>()
        && let Some(bay) = book.ship_sims_mut().bays.get_mut(&hull)
    {
        bay.reset_to_idle();
    }
}

fn cmd_abort(ctx: &mut Ctx<'_>) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, room, hull_name, ship_class, spec) = resolve_bay_context(ctx.w, actor)?;
    let match_id = {
        let book = ctx
            .w
            .module_state_mut::<crate::match_::MatchBook>()
            .ok_or(SimError::Unavailable)?;
        let bay = ensure_bay(
            book.ship_sims_mut(),
            hull,
            hull_name.clone(),
            ship_class,
            spec,
            room,
        );
        if bay.state != MatchState::Running {
            return Err(SimError::InvalidInput(
                "No simulation is currently running aboard this ship.".to_owned(),
            ));
        }
        bay.match_id.ok_or(SimError::Unavailable)?
    };
    send_stop(ctx, match_id, StopReason::Abort).map_err(|err| {
        SimError::InvalidInput(format!("Could not stop onboard simulator: {err}"))
    })?;
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!("Stopping the onboard simulation aboard {hull_name}…"),
    );
    Ok(())
}

fn cmd_concede(ctx: &mut Ctx<'_>) -> Result<(), SimError> {
    let actor = ctx.actor;
    let Some(seat) = seated(ctx.w, actor) else {
        return Err(SimError::InvalidInput(
            "You are not currently seated in an onboard simulator pod.".to_owned(),
        ));
    };
    send_stop(ctx, seat.match_id, StopReason::Concede { by: seat.team })
        .map_err(|err| SimError::InvalidInput(format!("Could not concede: {err}")))?;
    ctx.out
        .sys_to_actor(actor, NOTICE_CATEGORY, "Conceding the onboard simulation…");
    Ok(())
}

/// The finished runs that the bay aboard `hull` keeps, newest first.
fn runs_of(w: &World, hull: ObjId) -> impl Iterator<Item = &ShipSimHistoryRow> {
    w.module_state::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims().bay(hull))
        .into_iter()
        .flat_map(|bay| &bay.recent)
}

/// The finished runs of the bay that `actor` is in, newest first, as `SIM HISTORY` tells them
/// there. None for somebody in no bay.
pub(crate) fn recent_runs(
    w: &World,
    actor: ObjId,
) -> Option<impl Iterator<Item = &ShipSimHistoryRow>> {
    let (hull, ..) = resolve_bay_context(w, actor).ok()?;
    Some(runs_of(w, hull))
}

fn cmd_history(ctx: &mut Ctx<'_>) -> Result<(), SimError> {
    let actor = ctx.actor;
    let (hull, _, hull_name, _, spec) = resolve_bay_context(ctx.w, actor)?;
    let rows: Vec<&ShipSimHistoryRow> = runs_of(ctx.w, hull).collect();
    if rows.is_empty() {
        ctx.out.sys_to_actor(
            actor,
            NOTICE_CATEGORY,
            format!(
                "No completed runs logged yet on {} aboard {hull_name}.",
                spec.rig_name
            ),
        );
        return Ok(());
    }
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        format!("=== Recent runs on {} ({hull_name}) ===", spec.rig_name),
    );
    for row in rows {
        let score_part = row
            .score
            .map_or_else(String::new, |s| format!(" · {s} pts"));
        ctx.out.sys_to_actor(
            actor,
            NOTICE_CATEGORY,
            format!(
                "  {} — {} ({}s){} · digest {}",
                row.label,
                row.outcome,
                row.elapsed_ms / 1_000,
                score_part,
                row.digest,
            ),
        );
    }
    Ok(())
}

// ---------------------------------------------------------------------------
// `BOARD`, `EXIT`, movement/disconnect cleanup, and match completion
// ---------------------------------------------------------------------------

/// Handle `BOARD` when called from a ship's Engineering compartment.
pub fn board(ctx: &mut Ctx<'_>) -> Result<(), crate::match_::CockpitError> {
    let actor = ctx.actor;
    if seated(ctx.w, actor).is_some() {
        return Err(crate::match_::CockpitError::AlreadyAboard);
    }
    cmd_start(ctx, None).map_err(crate::match_::CockpitError::from)
}

/// Handle `EXIT` when the pilot is seated in an onboard ship simulator pod.
pub fn exit(ctx: &mut Ctx<'_>) -> Result<(), crate::match_::CockpitError> {
    let actor = ctx.actor;
    let Some(seat) = seated(ctx.w, actor) else {
        return Err(crate::match_::CockpitError::NotInAPod);
    };
    release_pilot_seat(ctx, actor, &seat, true);
    ctx.out.sys_to_actor(
        actor,
        NOTICE_CATEGORY,
        "You release the simulator harness and step back out into Engineering.",
    );
    ctx.show_room(actor, seat.engineering_room);
    Ok(())
}

/// Eject a seated ship-sim pilot when they walk out of Engineering or disconnect.
pub fn eject_if_seated(ctx: &mut Ctx<'_>, actor: ObjId, reason: &str) {
    let Some(seat) = seated(ctx.w, actor) else {
        return;
    };
    release_pilot_seat(ctx, actor, &seat, true);
    if !reason.is_empty() {
        ctx.out.sys_to_actor(actor, NOTICE_CATEGORY, reason);
    }
}

/// Notify ship sim state when `arena_bridge::send_control` releases a virtual seat.
pub fn slot_left(ctx: &mut Ctx<'_>, pilot: ObjId) {
    let Some(seat) = seated(ctx.w, pilot) else {
        return;
    };
    let should_abort = {
        let Some(book) = ctx.w.module_state_mut::<crate::match_::MatchBook>() else {
            return;
        };
        let sims = book.ship_sims_mut();
        sims.pilot_seats.remove(&pilot);
        if let Some(bay) = sims.bays.get_mut(&seat.hull) {
            if let Some(slot) = bay.slot_of_pilot_mut(pilot) {
                slot.seated = false;
                slot.left = true;
            }
            bay.state == MatchState::Running && bay.live_human_count() == 0
        } else {
            false
        }
    };
    if should_abort {
        let _ = send_stop(ctx, seat.match_id, StopReason::Abort);
    }
}

fn release_pilot_seat(
    ctx: &mut Ctx<'_>,
    actor: ObjId,
    seat: &VirtualSimSeat,
    send_arena_release: bool,
) {
    let should_abort = {
        let Some(book) = ctx.w.module_state_mut::<crate::match_::MatchBook>() else {
            return;
        };
        let sims = book.ship_sims_mut();
        sims.pilot_seats.remove(&actor);
        if let Some(bay) = sims.bays.get_mut(&seat.hull) {
            if let Some(slot) = bay.slot_of_pilot_mut(actor) {
                slot.seated = false;
                slot.left = true;
            }
            bay.state == MatchState::Running && bay.live_human_count() == 0
        } else {
            false
        }
    };
    if send_arena_release {
        control_all_channels(ctx, seat.unit, ControlState::Released, actor);
    }
    clear_cockpit(ctx, actor);
    if should_abort {
        let _ = send_stop(ctx, seat.match_id, StopReason::Abort);
    }
}

/// Complete an ended onboard ship simulator match: untrack from `ArenaRegistry`, clear
/// cockpits, compute & persist Async Tournament drill score if applicable, emit debrief
/// + light-delay telemetry notice, and refresh Engineering room view.
pub fn on_ended(
    ctx: &mut Ctx<'_>,
    match_id: MatchId,
    end: MatchEnd,
    digest: String,
    returned: &[UnitReturn],
) {
    // Untrack from ArenaRegistry & clean task table.
    if let Some(registry) = ctx.w.module_state_mut::<ArenaRegistry>() {
        registry.untrack(match_id);
        let _ = registry.tasks().remove(match_id);
    }

    let Some(hull) = ctx
        .w
        .module_state_mut::<crate::match_::MatchBook>()
        .and_then(|book| book.ship_sims_mut().match_to_hull.remove(&match_id))
    else {
        return;
    };

    let (hull_name, ship_class, rig_name, active_drill, engineering_room, pilots, enemy_units) = {
        let Some(book) = ctx.w.module_state_mut::<crate::match_::MatchBook>() else {
            return;
        };
        let sims = book.ship_sims_mut();
        let Some(bay) = sims.bays.get_mut(&hull) else {
            return;
        };
        let pilots: Vec<(ObjId, Option<ObjId>, bool)> = bay
            .slots
            .iter()
            .map(|s| (s.pilot, s.virtual_unit, s.seated && !s.left))
            .collect();
        for (pilot_id, _, _) in &pilots {
            sims.pilot_seats.remove(pilot_id);
        }
        sims.virtual_units
            .retain(|_, entry| entry.match_id != match_id);
        let info = (
            bay.hull_name.clone(),
            bay.ship_class.clone(),
            bay.spec.rig_name,
            bay.active_drill,
            bay.engineering_room,
            pilots,
            bay.enemy_units.clone(),
        );
        bay.reset_to_idle();
        info
    };

    let short_digest: String = digest.chars().take(12).collect();
    let (relay_delay_s, _) = relay_status(ctx.w, hull);
    let elapsed_s = end.t_ms / 1_000;
    let is_aborted_or_void = matches!(
        end.reason,
        EndReason::Abort | EndReason::Void | EndReason::LedgerOverflow
    );

    let mut recorded_score: Option<u32> = None;
    let mut recorded_debrief: Option<ShipSimDebrief> = None;
    let mut debrief_lines: Vec<String> = lobby::time_is_up(ctx.w, end).into_iter().collect();
    let mut history_label = "Custom Skirmish".to_owned();
    let mut outcome_word = outcome_label(end.reason).to_owned();
    let finished_at_s = ctx.w.now();

    if let Some(drill_id) = active_drill
        && let Some(drill) = find_drill(drill_id)
    {
        history_label = format!("Drill: {}", drill.title);
        if is_aborted_or_void {
            debrief_lines.push(format!(
                "=== {} ({hull_name}) — {} aborted at {}s ===",
                rig_name, drill.title, elapsed_s
            ));
            debrief_lines
                .push("  Run aborted before completion; no tournament score recorded.".to_owned());
        } else if let Some((pilot_id, Some(pilot_unit), _)) = pilots.first().copied() {
            let previous_best_score = ctx
                .w
                .module_state::<TacsimStore>()
                .and_then(|s| s.sim_tournament().personal_best(drill.id, pilot_id))
                .map(|(_, row)| row.score);
            let scored = score_drill(drill, end, pilot_unit, &enemy_units, returned);
            recorded_score = Some(scored.score);
            outcome_word = scored.outcome.to_owned();
            let entry = TournamentEntry {
                drill_id: drill.id.to_owned(),
                pilot_id: pilot_id.0,
                pilot_name: display_name(ctx.w, pilot_id),
                hull_name: hull_name.clone(),
                ship_class: ship_class.clone(),
                score: scored.score,
                elapsed_ms: end.t_ms,
                shots: scored.shots,
                hits: scored.hits,
                kills: scored.kills,
                integrity_pct: scored.integrity_pct,
                outcome: scored.outcome.to_owned(),
                digest: short_digest.clone(),
                relay_delay_s,
                recorded_at_s: finished_at_s,
            };
            let (rank, is_pb) = crate::store::record_sim_tournament_entry(ctx, entry);
            let next_drill = next_drill_after(drill.id);
            recorded_debrief = Some(ShipSimDebrief {
                match_id: match_id.0,
                drill_id: drill.id.to_owned(),
                drill_title: drill.title.to_owned(),
                outcome: scored.outcome.to_owned(),
                score: scored.score,
                elapsed_ms: end.t_ms,
                kills: scored.kills,
                hits: scored.hits,
                shots: scored.shots,
                integrity_pct: scored.integrity_pct,
                rank,
                is_new_pb: is_pb,
                previous_best_score,
                digest: short_digest.clone(),
                relay_delay_s,
                next_drill_id: next_drill.id,
                next_drill_title: next_drill.title,
                finished_at_s,
            });
            let rank_str = match (rank, is_pb) {
                (Some(r), true) => format!("NEW PERSONAL BEST — Rank #{r} on Co-op Leaderboard!"),
                (Some(r), false) => {
                    format!("Leaderboard Rank #{r} (personal best remains higher).")
                }
                (None, _) => "Completed (outside top 20 leaderboard).".to_owned(),
            };
            let relay_msg = if relay_delay_s == 0 {
                format!("Verified digest {short_digest} posted immediately to port relay.")
            } else {
                format!(
                    "Verified digest {short_digest} queued for store-and-forward relay (+{relay_delay_s} IC s light delay)."
                )
            };
            debrief_lines.push(format!(
                "=== Async Sim Tournament Debrief: {} — {} ({}s) ===",
                drill.title,
                scored.outcome.to_uppercase(),
                elapsed_s
            ));
            debrief_lines.push(format!(
                "  Score: {} pts | Eliminations: {} | Gunnery: {}/{} hits | Hull Integrity: {}%",
                scored.score, scored.kills, scored.hits, scored.shots, scored.integrity_pct
            ));
            debrief_lines.push(format!("  {rank_str}"));
            debrief_lines.push(format!("  Telemetry: {relay_msg}"));
            debrief_lines.push(format!(
                "  Quick flow: Re-fly `SIM DRILL {}` | Next drill `SIM DRILL {}` ({}).",
                drill.id, next_drill.id, next_drill.title
            ));
        }
    } else {
        debrief_lines.push(format!(
            "=== {} ({hull_name}) — Simulation {} ({}s · digest {short_digest}) ===",
            rig_name, outcome_word, elapsed_s
        ));
    }

    let summary_text = format!(
        "{history_label}: {outcome_word} ({elapsed_s}s{})",
        recorded_score.map_or_else(String::new, |s| format!(", {s} pts"))
    );

    if let Some(book) = ctx.w.module_state_mut::<crate::match_::MatchBook>()
        && let Some(bay) = book.ship_sims_mut().bays.get_mut(&hull)
    {
        bay.last_summary = Some(summary_text);
        if let Some(debrief) = recorded_debrief {
            bay.last_debrief = Some(debrief);
        }
        bay.recent.push_front(ShipSimHistoryRow {
            match_id,
            label: history_label,
            outcome: outcome_word,
            elapsed_ms: end.t_ms,
            score: recorded_score,
            digest: short_digest,
            finished_at_s,
        });
        while bay.recent.len() > MAX_SHIP_HISTORY {
            bay.recent.pop_back();
        }
    }

    for (pilot_id, _, was_seated) in pilots {
        clear_cockpit(ctx, pilot_id);
        for line in &debrief_lines {
            ctx.out
                .sys_to_actor(pilot_id, NOTICE_CATEGORY, line.clone());
        }
        if was_seated
            && let Some(room) = engineering_room
            && ctx.w.get(pilot_id).and_then(|o| o.location) == Some(room)
        {
            ctx.show_room(pilot_id, room);
        }
    }
}

fn outcome_label(reason: EndReason) -> &'static str {
    match reason {
        EndReason::Elimination {
            winner: Some(PartyId::RED),
        }
        | EndReason::Hold {
            winner: PartyId::RED,
        }
        | EndReason::Conceded {
            winner: Some(PartyId::RED),
        } => "red victory",
        EndReason::Elimination { winner: Some(_) }
        | EndReason::Hold { winner: _ }
        | EndReason::Conceded { winner: Some(_) } => "blue victory",
        EndReason::Elimination { winner: None } | EndReason::Spent | EndReason::Timeout => "draw",
        EndReason::Conceded { winner: None } => "conceded",
        EndReason::Unattended => "unattended",
        EndReason::Disengaged => "disengaged",
        EndReason::Abort => "aborted",
        EndReason::Void | EndReason::LedgerOverflow => "void",
    }
}

// ---------------------------------------------------------------------------
// Catalog helpers for virtual unit instantiation
// ---------------------------------------------------------------------------

fn fieldable_unit_ids(w: &World) -> Vec<CanonicalId> {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    let catalog = store.definitions();
    catalog
        .specs
        .iter()
        .filter(|(id, spec)| {
            spec.class_of().fieldable()
                && catalog.bindings.contains_key(*id)
                && !store.design_withdrawn(id.as_str())
        })
        .map(|(id, _)| id.clone())
        .collect()
}

fn resolve_fieldable_unit(w: &World, raw: &str) -> Option<CanonicalId> {
    let needle = raw.trim().to_ascii_lowercase();
    let ids = fieldable_unit_ids(w);
    ids.iter()
        .find(|id| id.as_str().eq_ignore_ascii_case(&needle))
        .or_else(|| {
            ids.iter().find(|id| {
                id.as_str()
                    .rsplit('.')
                    .next()
                    .is_some_and(|short| short.eq_ignore_ascii_case(&needle))
            })
        })
        .cloned()
}

fn build_virtual_tactical_unit(
    catalog: &crate::definitions::Catalog,
    schema_id: &str,
    virtual_obj: ObjId,
) -> Result<(mush_tactics::TacticalUnit, String), String> {
    let key = CanonicalId::new(schema_id)
        .map_err(|err| format!("invalid simulator unit schema `{schema_id}`: {err}"))?;
    let spec = catalog
        .specs
        .get(&key)
        .ok_or_else(|| format!("simulator unit schema `{schema_id}` is not loaded"))?;
    let binding = catalog
        .bindings
        .get(&key)
        .ok_or_else(|| format!("simulator unit schema `{schema_id}` has no binding"))?;
    let unit = crate::definitions::unit::to_tactical_unit(spec, binding, virtual_obj)
        .map_err(|err| format!("could not instantiate virtual unit `{schema_id}`: {err}"))?;
    Ok((unit, spec.label.clone()))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ship_specs_are_distinct_per_hull_class() {
        let dray = ShipSimSpec::for_unit("tacsim.unit.dray");
        let dray_p = ShipSimSpec::for_unit("tacsim.unit.dray_p");
        let corvette = ShipSimSpec::for_unit("tacsim.unit.corvette");
        let raider = ShipSimSpec::for_unit("tacsim.unit.raider_heavy");

        assert_eq!(dray.max_pods, 2);
        assert_eq!(dray_p.max_pods, 2);
        assert_ne!(dray.rig_name, dray_p.rig_name);
        assert_eq!(dray_p.default_unit, "tacsim.unit.biped_mk1");
        assert_eq!(corvette.max_pods, 4);
        assert_eq!(corvette.max_ai_per_side, 4);
        assert_eq!(raider.default_unit, "tacsim.unit.heavy_mk1");
    }

    #[test]
    fn virtual_unit_ids_never_collide_across_matches_or_real_objects() {
        let mut book = ShipSimBook::default();
        let m1 = book.mint_match_id();
        let m2 = book.mint_match_id();
        assert_ne!(m1, m2);
        assert!(m1.0 >= SHIP_SIM_MATCH_ID_BASE);

        let u1_0 = ShipSimBook::virtual_unit_id(m1, 0);
        let u1_1 = ShipSimBook::virtual_unit_id(m1, 1);
        let u2_0 = ShipSimBook::virtual_unit_id(m2, 0);
        assert!(ShipSimBook::is_virtual_unit(u1_0));
        assert!(!ShipSimBook::is_virtual_unit(ObjId(42)));
        assert_ne!(u1_0, u1_1);
        assert_ne!(u1_0, u2_0);
    }

    #[test]
    fn tournament_board_tracks_personal_bests_and_ranking_order() {
        let mut board = TournamentBoard::default();
        let make = |pilot_id: u32, name: &str, score: u32, elapsed_ms: i64| TournamentEntry {
            drill_id: "gunnery".to_owned(),
            pilot_id,
            pilot_name: name.to_owned(),
            hull_name: "Phoenix".to_owned(),
            ship_class: "Dray".to_owned(),
            score,
            elapsed_ms,
            shots: 6,
            hits: 5,
            kills: 3,
            integrity_pct: 100,
            outcome: "win".to_owned(),
            digest: "abcdef012345".to_owned(),
            relay_delay_s: 222,
            recorded_at_s: 1_000,
        };

        let (r1, pb1) = board.record(make(10, "Ada", 9_200, 95_000));
        assert_eq!(r1, Some(1));
        assert!(pb1);

        // Second pilot scores higher -> becomes #1.
        let (r2, pb2) = board.record(make(11, "Bo", 10_400, 72_000));
        assert_eq!(r2, Some(1));
        assert!(pb2);

        // Ada posts a slower, lower score -> does not overwrite her PB.
        let (r3, pb3) = board.record(make(10, "Ada", 8_100, 120_000));
        assert_eq!(r3, Some(2));
        assert!(!pb3);

        // Ada ties Bo's score with faster time -> takes #1!
        let (r4, pb4) = board.record(make(10, "Ada", 10_400, 68_000));
        assert_eq!(r4, Some(1));
        assert!(pb4);

        let rows = board.rows("gunnery");
        assert_eq!(rows.len(), 2);
        assert_eq!(rows[0].pilot_name, "Ada");
        assert_eq!(rows[1].pilot_name, "Bo");
        assert!(board.check().is_ok());
    }

    #[test]
    fn find_drill_resolves_exact_and_prefix_slugs() {
        assert_eq!(find_drill("gunnery").map(|d| d.id), Some("gunnery"));
        assert_eq!(find_drill("FORD").map(|d| d.id), Some("ford_hold"));
        assert_eq!(find_drill("biped").map(|d| d.id), Some("biped_duel"));
        assert_eq!(find_drill("gauntlet").map(|d| d.id), Some("gauntlet"));
        assert_eq!(find_drill("nonexistent"), None);
    }

    #[test]
    fn two_ships_maintain_completely_isolated_bays() {
        let mut book = ShipSimBook::default();
        let spec_a = ShipSimSpec::for_unit("tacsim.unit.dray");
        let spec_b = ShipSimSpec::for_unit("tacsim.unit.corvette");
        let bay_a = ensure_bay(
            &mut book,
            ObjId(100),
            "Phoenix".to_owned(),
            "Dray".to_owned(),
            spec_a,
            ObjId(105),
        );
        bay_a.ai_side_size = 2;
        bay_a.mode = MatchMode::Hold;

        let bay_b = ensure_bay(
            &mut book,
            ObjId(200),
            "Vanguard".to_owned(),
            "Corvette".to_owned(),
            spec_b,
            ObjId(205),
        );
        assert_eq!(bay_b.ai_side_size, 1);
        assert_eq!(bay_b.mode, MatchMode::Skirmish);
        assert_eq!(bay_b.spec.max_pods, 4);

        assert_eq!(book.bay(ObjId(100)).map(|b| b.ai_side_size), Some(2));
        assert_eq!(book.bay(ObjId(200)).map(|b| b.ai_side_size), Some(1));
    }

    fn test_world_with_tacsim() -> mush_testkit::TestWorld {
        mush_testkit::TestWorld::with_modules(vec![Box::new(crate::TacsimRuleset::new())])
    }

    #[test]
    fn cockpit_payload_enriches_seated_ship_sim_pilot_and_leaves_others_untouched() {
        let mut tw = test_world_with_tacsim();
        let pilot = ObjId(42);
        let hull = ObjId(100);
        let eng_room = ObjId(105);

        let match_id = {
            let book = tw
                .world_mut()
                .module_state_mut::<crate::match_::MatchBook>()
                .expect("MatchBook registered by TacsimRuleset");
            let match_id = book.ship_sims_mut().mint_match_id();
            let spec = ShipSimSpec::for_unit("tacsim.unit.dray");
            let bay = ensure_bay(
                book.ship_sims_mut(),
                hull,
                "Phoenix".to_owned(),
                "Dray".to_owned(),
                spec,
                eng_room,
            );
            bay.active_drill = Some("gunnery");
            bay.state = MatchState::Running;
            bay.match_id = Some(match_id);
            let virtual_unit = ShipSimBook::virtual_unit_id(match_id, 0);
            book.ship_sims_mut().pilot_seats.insert(
                pilot,
                VirtualSimSeat {
                    hull,
                    match_id,
                    unit: virtual_unit,
                    team: PartyId::RED,
                    engineering_room: eng_room,
                },
            );
            match_id
        };

        let base = serde_json::json!({ "match_id": match_id.0, "t_ms": 42_000 });
        let enriched = cockpit_payload(tw.world(), pilot, base.clone());
        let ship_sim = enriched
            .get("ship_sim")
            .expect("ship_sim enrichment present");
        assert_eq!(
            ship_sim.get("rig_name").and_then(|v| v.as_str()),
            Some("Stickney Commercial Defense Rig")
        );
        assert_eq!(
            ship_sim.get("hull_name").and_then(|v| v.as_str()),
            Some("Phoenix")
        );
        assert_eq!(
            ship_sim.get("active_drill").and_then(|v| v.as_str()),
            Some("gunnery")
        );
        assert_eq!(
            ship_sim.get("drill_title").and_then(|v| v.as_str()),
            Some("Belt Gunnery Qualification")
        );
        assert_eq!(ship_sim.get("target_s").and_then(|v| v.as_i64()), Some(180));

        // Non-seated pilot gets untouched payload.
        let untouched = cockpit_payload(tw.world(), ObjId(999), base);
        assert!(untouched.get("ship_sim").is_none());
    }

    #[test]
    fn notify_hull_arrived_sends_intercom_only_to_pilots_on_arriving_hull() {
        let mut tw = test_world_with_tacsim();
        let hull_a = ObjId(100);
        let hull_b = ObjId(200);
        let pilot_a = ObjId(11);
        let pilot_b = ObjId(22);

        {
            let book = tw
                .world_mut()
                .module_state_mut::<crate::match_::MatchBook>()
                .expect("MatchBook registered by TacsimRuleset");
            let m_a = book.ship_sims_mut().mint_match_id();
            let m_b = book.ship_sims_mut().mint_match_id();
            book.ship_sims_mut().pilot_seats.insert(
                pilot_a,
                VirtualSimSeat {
                    hull: hull_a,
                    match_id: m_a,
                    unit: ShipSimBook::virtual_unit_id(m_a, 0),
                    team: PartyId::RED,
                    engineering_room: ObjId(105),
                },
            );
            book.ship_sims_mut().pilot_seats.insert(
                pilot_b,
                VirtualSimSeat {
                    hull: hull_b,
                    match_id: m_b,
                    unit: ShipSimBook::virtual_unit_id(m_b, 0),
                    team: PartyId::RED,
                    engineering_room: ObjId(205),
                },
            );
        }

        let mut out = mush_core::Outbox::new();
        {
            let engine = tw.engine_mut();
            let mut ctx = Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: Default::default(),
                args: Default::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(crate::store::NS.into()),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            notify_hull_arrived(&mut ctx, hull_a, "Phoenix docks at Stickney Yards.");
        }
        let delivered: Vec<(mush_core::Audience, String)> = out
            .take()
            .into_iter()
            .filter_map(|(aud, ev)| match ev {
                OutputEvent::Sys(text) => Some((aud, text.to_plain_text())),
                _ => None,
            })
            .collect();
        assert_eq!(delivered.len(), 1);
        assert_eq!(delivered[0].0, mush_core::Audience::Actor(pilot_a));
        assert!(delivered[0].1.contains("[SHIP INTERCOM]"));
        assert!(delivered[0].1.contains("Stickney Yards"));
        assert!(delivered[0].1.contains("EXIT"));
    }

    #[test]
    fn crew_log_line_and_hold_console_line_surface_tournament_pbs_and_manifest_hint() {
        let mut tw = test_world_with_tacsim();
        let hull = ObjId(100);
        let pilot = ObjId(42);

        let hold_line = hold_console_line("Dray");
        assert!(hold_line.contains("Cargo manifest console (Dray)"));
        assert!(hold_line.contains("+ship/hold"));

        // Fresh pilot with no records yet
        let empty_crew = crew_log_line(tw.world(), pilot, hull);
        assert!(empty_crew.contains("no Async Tournament records yet"));
        assert!(empty_crew.contains("SIM DRILL gunnery"));

        // With a recorded onboard run in MatchBook
        {
            let book = tw
                .world_mut()
                .module_state_mut::<crate::match_::MatchBook>()
                .expect("MatchBook registered by TacsimRuleset");
            let bay = ensure_bay(
                book.ship_sims_mut(),
                hull,
                "Phoenix".to_owned(),
                "Dray".to_owned(),
                ShipSimSpec::for_unit("tacsim.unit.dray"),
                ObjId(105),
            );
            bay.last_summary =
                Some("Drill: Belt Gunnery Qualification: win (68s, 10400 pts)".to_owned());
        }

        let with_run = crew_log_line(tw.world(), pilot, hull);
        assert!(with_run.contains("Last onboard run: Drill: Belt Gunnery Qualification: win"));
        assert!(with_run.contains("SIM TOURNAMENT"));
    }

    #[test]
    fn wave200_next_drill_cycles_and_debrief_projects_telemetry_json() {
        assert_eq!(next_drill_after("gunnery").id, "gauntlet");
        assert_eq!(next_drill_after("gauntlet").id, "ford_hold");
        assert_eq!(next_drill_after("ford_hold").id, "biped_duel");
        assert_eq!(next_drill_after("biped_duel").id, "gunnery");
        assert_eq!(next_drill_after("unknown").id, "gunnery");

        let next = next_drill_after("gunnery");
        let debrief = ShipSimDebrief {
            match_id: 777,
            drill_id: "gunnery".to_owned(),
            drill_title: "Belt Gunnery Qualification".to_owned(),
            outcome: "win".to_owned(),
            score: 10_950,
            elapsed_ms: 62_000,
            kills: 3,
            hits: 9,
            shots: 10,
            integrity_pct: 96,
            rank: Some(1),
            is_new_pb: true,
            previous_best_score: Some(10_400),
            digest: "abcdef012345".to_owned(),
            relay_delay_s: 222,
            next_drill_id: next.id,
            next_drill_title: next.title,
            finished_at_s: 1_700_000_000,
        };
        let j = debrief.to_json();
        assert_eq!(j["match_id"].as_u64(), Some(777));
        assert_eq!(j["drill_id"].as_str(), Some("gunnery"));
        assert_eq!(j["score"].as_u64(), Some(10_950));
        assert_eq!(j["previous_best_score"].as_u64(), Some(10_400));
        assert_eq!(j["is_new_pb"].as_bool(), Some(true));
        assert_eq!(j["rank"].as_u64(), Some(1));
        assert_eq!(j["hits"].as_u64(), Some(9));
        assert_eq!(j["shots"].as_u64(), Some(10));
        assert_eq!(j["kills"].as_u64(), Some(3));
        assert_eq!(j["integrity_pct"].as_u64(), Some(96));
        assert_eq!(j["next_drill_id"].as_str(), Some("gauntlet"));
        assert_eq!(j["next_drill_title"].as_str(), Some(next.title));
    }

    #[test]
    fn wave204_drill_medals_and_cockpit_ghost_pace_telemetry_project_cleanly() {
        assert_eq!(classify_drill_medal(10_800, "win"), "Ace");
        assert_eq!(next_medal_target(10_800, "win"), None);
        assert_eq!(classify_drill_medal(9_400, "win"), "Gold");
        assert_eq!(next_medal_target(9_400, "win"), Some(("Ace", 10_500)));
        assert_eq!(classify_drill_medal(8_100, "win"), "Silver");
        assert_eq!(next_medal_target(8_100, "win"), Some(("Gold", 9_000)));
        assert_eq!(classify_drill_medal(6_200, "win"), "Bronze");
        assert_eq!(next_medal_target(6_200, "win"), Some(("Silver", 7_500)));
        assert_eq!(classify_drill_medal(2_000, "loss"), "None");
        assert_eq!(next_medal_target(2_000, "loss"), Some(("Bronze", 4_500)));

        let mut tw =
            mush_testkit::TestWorld::with_modules(vec![Box::new(crate::TacsimRuleset::new())]);
        let pilot = ObjId(1);
        let rival = ObjId(2);
        let hull = ObjId(99);
        {
            let store = tw
                .world_mut()
                .module_state_mut::<TacsimStore>()
                .expect("TacsimStore registered");
            let _ = store.sim_tournament.record(TournamentEntry {
                drill_id: "gunnery".to_owned(),
                pilot_id: rival.0,
                pilot_name: "Vega".to_owned(),
                hull_name: "Kestrel".to_owned(),
                ship_class: "Corvette".to_owned(),
                score: 11_100,
                elapsed_ms: 58_000,
                shots: 9,
                hits: 9,
                kills: 3,
                integrity_pct: 100,
                outcome: "win".to_owned(),
                digest: "112233445566".to_owned(),
                relay_delay_s: 120,
                recorded_at_s: 1_700_000_000,
            });
            let book = tw
                .world_mut()
                .module_state_mut::<crate::match_::MatchBook>()
                .expect("MatchBook registered");
            let bay = ensure_bay(
                book.ship_sims_mut(),
                hull,
                "Phoenix".to_owned(),
                "Dray".to_owned(),
                ShipSimSpec::for_unit("tacsim.unit.dray"),
                ObjId(105),
            );
            bay.active_drill = Some("gunnery");
            bay.state = MatchState::Running;
            let match_id = MatchId(42);
            bay.match_id = Some(match_id);
            book.ship_sims_mut().pilot_seats.insert(
                pilot,
                VirtualSimSeat {
                    hull,
                    match_id,
                    unit: ShipSimBook::virtual_unit_id(match_id, 0),
                    team: PartyId::RED,
                    engineering_room: ObjId(105),
                },
            );
        }

        let enriched = cockpit_payload(tw.world(), pilot, serde_json::json!({}));
        let sim = &enriched["ship_sim"];
        assert_eq!(sim["leader_pilot"].as_str(), Some("Vega"));
        assert_eq!(sim["leader_score"].as_u64(), Some(11_100));
        assert_eq!(sim["leader_elapsed_s"].as_i64(), Some(58));
        assert_eq!(sim["pace_target_label"].as_str(), Some("#1 Ghost"));
        assert_eq!(sim["pace_target_score"].as_u64(), Some(11_100));
        assert_eq!(sim["pace_target_s"].as_i64(), Some(58));

        let drills = tournaments_json(tw.world(), rival);
        let gunnery = drills
            .as_array()
            .and_then(|a| a.iter().find(|d| d["id"] == "gunnery"))
            .expect("gunnery drill");
        assert_eq!(gunnery["my_best_medal"].as_str(), Some("Ace"));
        assert_eq!(gunnery["leaderboard"][0]["medal"].as_str(), Some("Ace"));
    }

    #[test]
    fn virtual_ship_sim_units_expose_speed_ceilings_weapons_and_display_names_and_clean_up() {
        let catalog = crate::definitions::Catalog::build_fielded(&[], crate::store::NS)
            .expect("shipped fielded catalog");
        let mut tw = test_world_with_tacsim();
        let hull = ObjId(100);
        let match_id = MatchId(SHIP_SIM_MATCH_ID_BASE + 77);
        let default_uid = ShipSimBook::virtual_unit_id(match_id, 0);
        let heavy_uid = ShipSimBook::virtual_unit_id(match_id, 1);

        let (default_cells, default_label) =
            build_virtual_tactical_unit(&catalog, "tacsim.unit.line_tank", default_uid)
                .expect("line_tank virtual unit");
        let (heavy_cells, heavy_label) =
            build_virtual_tactical_unit(&catalog, "tacsim.unit.heavy_mk1", heavy_uid)
                .expect("heavy_mk1 virtual unit");

        {
            let book = tw
                .world_mut()
                .module_state_mut::<crate::match_::MatchBook>()
                .expect("MatchBook registered");
            let sims = book.ship_sims_mut();
            sims.match_to_hull.insert(match_id, hull);
            let bay = ensure_bay(
                sims,
                hull,
                "Phoenix".to_owned(),
                "Dray".to_owned(),
                ShipSimSpec::for_unit("tacsim.unit.dray"),
                ObjId(105),
            );
            bay.state = MatchState::Running;
            bay.match_id = Some(match_id);
            sims.insert_test_virtual_unit(
                default_uid,
                match_id,
                default_cells,
                format!("Red {default_label} 1"),
            );
            sims.insert_test_virtual_unit(
                heavy_uid,
                match_id,
                heavy_cells,
                format!("Red {heavy_label} 2"),
            );
        }

        // Neither virtual unit exists in `mush_tactics::module::unit_of`, yet
        // `virtual_unit_of`, `virtual_unit_name`, and `cockpit::weapons_of` all resolve.
        for (uid, expected_label) in [(default_uid, default_label), (heavy_uid, heavy_label)] {
            assert!(mush_tactics::module::unit_of(tw.world(), uid).is_none());
            let cells = virtual_unit_of(tw.world(), uid).expect("virtual cells registered");
            let rules = crate::match_::tracked_rules(cells);
            assert!(
                rules.max_speed_cms > 0 && rules.reverse_ceiling_cms() > 0,
                "virtual unit {uid:?} must have positive forward & reverse ceilings: {rules:?}"
            );
            let name = virtual_unit_name(tw.world(), uid).expect("virtual unit name");
            assert!(name.contains(&expected_label), "{name}");
            assert_ne!(name, "nothing");
            let weapons = crate::match_::cockpit::weapons_of(tw.world(), uid);
            assert!(
                !weapons.is_empty(),
                "virtual unit {uid:?} must expose its chassis weapons before first frame"
            );
        }

        // Ending the onboard sim match cleans up virtual unit records.
        let mut out = mush_core::Outbox::new();
        {
            let engine = tw.engine_mut();
            let mut ctx = Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: Default::default(),
                args: Default::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(crate::store::NS.into()),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            on_ended(
                &mut ctx,
                match_id,
                MatchEnd {
                    t_ms: 10_000,
                    reason: EndReason::Abort,
                },
                "0123456789abcdef".to_owned(),
                &[],
            );
        }
        assert!(virtual_unit_of(tw.world(), default_uid).is_none());
        assert!(virtual_unit_of(tw.world(), heavy_uid).is_none());
        assert!(virtual_unit_name(tw.world(), default_uid).is_none());
    }
}
