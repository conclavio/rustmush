//! Unified WoW-style context-swapping numbered bottom action bar (`[1]`–`[8]`) for the SSH TUI.
//!
//! Swaps cleanly between five gameplay stances using the same visual chrome and Shift+1..8
//! (`!`, `@`, `#`, `$`, `%`, `^`, `&`, `*`) keycaps across Station Walk, Ship Deck, Space Helm,
//! Surface Rig (Quarry), and Ground Combat (Armored Cockpit). Obeys D-I-18: mutating server
//! commands prefill into the composer instead of firing unconfirmed on a bare keypress.

use mush_proto::ColorDepth;
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use serde_json::Value;

use super::fit::cut;
use super::pad::PadStep;
use super::port_walk::PortDrawerKind;

/// The five unified gameplay contexts shared across TUI, Web, and Unity.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ActionBarContext {
    StationWalk,
    ShipDeck,
    SpaceHelm,
    SurfaceRig,
    GroundCombat,
}

impl ActionBarContext {
    /// Short display badge shown on the left edge of the bottom action bar.
    #[must_use]
    pub const fn badge(self) -> &'static str {
        match self {
            Self::StationWalk => "Station Walk",
            Self::ShipDeck => "Ship Deck",
            Self::SpaceHelm => "Space Helm",
            Self::SurfaceRig => "Surface Rig",
            Self::GroundCombat => "Ground Combat",
        }
    }

    /// Accent color for the stance badge when terminal color is enabled.
    #[must_use]
    pub const fn badge_color(self) -> Color {
        match self {
            Self::StationWalk => Color::Cyan,
            Self::ShipDeck => Color::Yellow,
            Self::SpaceHelm => Color::LightBlue,
            Self::SurfaceRig => Color::Green,
            Self::GroundCombat => Color::LightRed,
        }
    }
}

/// Visual priority tone for an action slot.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ActionSlotTone {
    Default,
    Ready,
    Warn,
    Quest,
    Recover,
    Danger,
}

/// What picking an action slot in the TUI performs.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ActionSlotCommand {
    /// Prefill a server command into the input box (D-I-18 safe).
    Prefill(String),
    /// Open a local `StationWalk` diegetic drawer (read-only UI).
    OpenWalkDrawer(PortDrawerKind),
    /// Open the quest journal overlay (`F11`).
    OpenQuests,
    /// Switch to a named TUI screen (`c` chart, `q` quarry).
    SwitchScreen(u8),
    /// Stand up from Bridge Helm back to Ship Deck (`+helm/station off` + `StationWalk`).
    StandFromHelm,
    /// Toggle between Quarry Site and Ground Chart views.
    ToggleQuarryGround,
}

/// One numbered slot (`1..=8`) on the unified context action bar.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ActionBarSlot {
    pub slot: u8,
    pub label: String,
    pub tone: ActionSlotTone,
    pub command: ActionSlotCommand,
    /// Wave 203: Optional compact readiness/cooldown tag (e.g., `"Ready"`, `"4s"`, `"84%"`, `"Hot"`).
    pub badge: Option<String>,
    /// Wave 203: Whether the slot is currently cycling / cooling down (dims slot label cleanly).
    pub cooling: bool,
}

impl ActionBarSlot {
    fn with_badge(mut self, badge: Option<impl Into<String>>, cooling: bool) -> Self {
        self.badge = badge.map(Into::into).filter(|s| !s.trim().is_empty());
        self.cooling = cooling;
        self
    }
}

/// Resolved context action bar ready for rendering and Shift+1..8 dispatch.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ContextActionBar {
    pub context: ActionBarContext,
    pub slots: Vec<ActionBarSlot>,
    pub focus_summary: Option<String>,
    pub active_slot: Option<u8>,
}

/// Live gameplay inputs needed to build the context action bar.
#[derive(Clone, Debug, Default)]
pub struct ActionBarInput<'a> {
    pub context: Option<ActionBarContext>,
    pub dest_port: &'a str,
    pub dest_label: &'a str,
    pub rig_slot: u8,
    /// The order to drill at a site with echoes.
    pub drill: Option<&'a str>,
    /// The ship stands on the pad of a landing site, where nobody steps out.
    pub on_pad: bool,
    /// She lies at the berth of a station.
    pub docked: bool,
    /// The quest goes on ashore there.
    pub goes_ashore: bool,
    /// The next act of the mining quest there.
    pub pad: Option<&'a PadStep>,
    pub under_way: bool,
    pub needs_rig_recovery: bool,
    pub ore_stowed: bool,
    pub low_supplies: bool,
    pub has_local_payday: bool,
    pub in_engineering: bool,
    pub in_crew: bool,
    pub in_hold: bool,
    pub weapons_free: bool,
    pub quarry_ground_mode: bool,
    pub quest_mining_step: Option<&'a str>,
    pub focus_summary: Option<&'a str>,
    pub active_slot: Option<u8>,
    /// Wave 203: Optional primary weapon readiness badge (e.g. `"Ready"` or `"4s"`).
    pub primary_weapon_badge: Option<&'a str>,
    /// Wave 203: True while primary weapon is cycling/cooling down.
    pub primary_weapon_cooling: bool,
    /// Wave 203: Optional target lock badge (e.g. `"84%"` or `"Locked"`).
    pub lock_badge: Option<&'a str>,
    /// Wave 203: True while combat platform reactor is overheated.
    pub overheated: bool,
    /// Wave 207: Compact onboard simulator career progress badge (e.g. `"2/4"` or `"All Ace"`).
    pub sim_career_badge: Option<&'a str>,
    /// Wave 207: Recommended next simulator drill slug for Engineering Slot 2 (`SIM DRILL <id>`).
    pub sim_recommended_drill_id: Option<&'a str>,
    /// Wave 207: Recommended next simulator drill button label (e.g. `"Chase Gold: Gauntlet"`).
    pub sim_recommended_drill_label: Option<&'a str>,
    /// Wave 207: Target medal badge for the recommended drill (e.g. `"Gold"`, `"Ace"`).
    pub sim_recommended_next_medal: Option<&'a str>,
    /// Wave 209: Next live hostile designator to prefill (`lock <des>`) on Ground Combat Slot 3.
    pub next_lock_designator: Option<&'a str>,
}

/// Wave 209: Extract live hostile/unidentified contact designators from an `arena.cockpit`
/// keyframe (excluding own hull, friendlies, wrecks, and blank designators).
#[must_use]
pub fn live_hostile_designators(frame: &Value) -> Vec<String> {
    let Some(contacts) = frame.get("contacts").and_then(Value::as_array) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for c in contacts {
        let Some(des) = c
            .get("designator")
            .and_then(Value::as_str)
            .map(str::trim)
            .filter(|s| !s.is_empty())
        else {
            continue;
        };
        if c.get("friendly").and_then(Value::as_bool) == Some(true) {
            continue;
        }
        if matches!(
            c.get("relation").and_then(Value::as_str),
            Some("own" | "friend")
        ) {
            continue;
        }
        if c.get("reads_dead").and_then(Value::as_bool) == Some(true) {
            continue;
        }
        out.push(des.to_string());
    }
    out
}

/// Wave 209: 1-based `(index, total)` of the currently locked designator within live hostiles.
#[must_use]
pub fn locked_hostile_index(frame: &Value) -> Option<(usize, usize)> {
    let locked = frame
        .get("lock_designator")
        .and_then(Value::as_str)
        .map(str::trim)
        .filter(|s| !s.is_empty())?;
    let hostiles = live_hostile_designators(frame);
    let total = hostiles.len();
    if total == 0 {
        return None;
    }
    let idx = hostiles
        .iter()
        .position(|d| d.eq_ignore_ascii_case(locked))?;
    Some((idx + 1, total))
}

/// Wave 209: Cycle forward (`direction >= 0`) or reverse (`direction < 0`) across live hostiles,
/// returning `(next_designator, one_based_index, total)`.
#[must_use]
pub fn cycle_hostile_designator(frame: &Value, direction: isize) -> Option<(String, usize, usize)> {
    let hostiles = live_hostile_designators(frame);
    let total = hostiles.len();
    if total == 0 {
        return None;
    }
    let locked = frame
        .get("lock_designator")
        .and_then(Value::as_str)
        .map(str::trim)
        .filter(|s| !s.is_empty());
    let cur_idx = locked.and_then(|l| hostiles.iter().position(|d| d.eq_ignore_ascii_case(l)));
    let next_idx = match cur_idx {
        None => {
            if direction < 0 {
                total - 1
            } else {
                0
            }
        }
        Some(i) => {
            let step: isize = if direction < 0 { -1 } else { 1 };
            (i as isize + step).rem_euclid(total as isize) as usize
        }
    };
    Some((hostiles[next_idx].clone(), next_idx + 1, total))
}

/// Map Shift+1..8 characters (`!`, `@`, `#`, `$`, `%`, `^`, `&`, `*`) to 1-based slot index `1..=8`.
#[must_use]
pub const fn shift_digit_to_slot(c: char) -> Option<u8> {
    match c {
        '!' => Some(1),
        '@' => Some(2),
        '#' => Some(3),
        '$' => Some(4),
        '%' => Some(5),
        '^' => Some(6),
        '&' => Some(7),
        '*' => Some(8),
        _ => None,
    }
}

impl ContextActionBar {
    /// Build the 8 context-appropriate numbered slots for the active gameplay stance.
    #[must_use]
    pub fn build(input: &ActionBarInput<'_>) -> Option<Self> {
        let context = input.context?;
        let mut input = input.clone();
        if input.on_pad {
            // There is no market, and the rule of the pad says what the quest wants.
            input.low_supplies = false;
            input.has_local_payday = false;
        }
        if input.pad.is_some() {
            input.needs_rig_recovery = false;
            input.quest_mining_step = None;
        }
        let input = &input;
        let dest = if input.dest_port.trim().is_empty() {
            "stickney"
        } else {
            input.dest_port.trim()
        };
        let dest_lbl = if input.dest_label.trim().is_empty() {
            dest
        } else {
            input.dest_label.trim()
        };
        let rig = input.rig_slot.max(1);
        fn slot(
            n: u8,
            label: impl Into<String>,
            tone: ActionSlotTone,
            command: ActionSlotCommand,
        ) -> ActionBarSlot {
            ActionBarSlot {
                slot: n,
                label: label.into(),
                tone,
                command,
                badge: None,
                cooling: false,
            }
        }

        let mut slots = match context {
            ActionBarContext::StationWalk => vec![
                slot(
                    1,
                    if input.has_local_payday {
                        "Sell Cargo"
                    } else if input.low_supplies {
                        "Refuel"
                    } else {
                        "Exchange"
                    },
                    if input.has_local_payday {
                        ActionSlotTone::Ready
                    } else if input.low_supplies {
                        ActionSlotTone::Warn
                    } else {
                        ActionSlotTone::Default
                    },
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Trade),
                ),
                slot(
                    2,
                    "Sailing",
                    ActionSlotTone::Default,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Sailing),
                ),
                slot(
                    3,
                    "Co-op",
                    ActionSlotTone::Default,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Coop),
                ),
                slot(
                    4,
                    "Jobs",
                    ActionSlotTone::Default,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Jobs),
                ),
                slot(
                    5,
                    "Board Ship",
                    if input.low_supplies {
                        ActionSlotTone::Warn
                    } else {
                        ActionSlotTone::Ready
                    },
                    ActionSlotCommand::Prefill("+ship/board".to_string()),
                ),
                slot(
                    6,
                    "Solar Chart",
                    ActionSlotTone::Default,
                    ActionSlotCommand::SwitchScreen(b'c'),
                ),
                slot(
                    7,
                    "Quarry",
                    ActionSlotTone::Default,
                    ActionSlotCommand::SwitchScreen(b'q'),
                ),
                slot(
                    8,
                    "Quests",
                    ActionSlotTone::Quest,
                    ActionSlotCommand::OpenQuests,
                ),
            ],
            ActionBarContext::ShipDeck if input.in_engineering => vec![
                slot(
                    1,
                    "Sim Bay",
                    ActionSlotTone::Ready,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Sim),
                )
                .with_badge(input.sim_career_badge, false),
                if let Some(rec_id) = input
                    .sim_recommended_drill_id
                    .map(str::trim)
                    .filter(|s| !s.is_empty())
                {
                    let rec_label = input
                        .sim_recommended_drill_label
                        .map(str::trim)
                        .filter(|s| !s.is_empty())
                        .unwrap_or("Next Drill");
                    slot(
                        2,
                        rec_label,
                        ActionSlotTone::Quest,
                        ActionSlotCommand::Prefill(format!("SIM DRILL {rec_id}")),
                    )
                    .with_badge(input.sim_recommended_next_medal, false)
                } else {
                    slot(
                        2,
                        "Drill: Gunnery",
                        ActionSlotTone::Quest,
                        ActionSlotCommand::Prefill("SIM DRILL gunnery".to_string()),
                    )
                },
                slot(
                    3,
                    "Async Board",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("SIM TOURNAMENT".to_string()),
                ),
                slot(
                    4,
                    "Start Sim",
                    ActionSlotTone::Ready,
                    ActionSlotCommand::Prefill("SIM START".to_string()),
                ),
                slot(
                    5,
                    "Hold",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+ship/hold".to_string()),
                ),
                slot(
                    6,
                    "Ship",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+ship".to_string()),
                ),
                if input.under_way {
                    slot(
                        7,
                        "Bridge",
                        ActionSlotTone::Default,
                        ActionSlotCommand::Prefill("go passage".to_string()),
                    )
                } else {
                    slot(
                        7,
                        "Ashore",
                        if input.has_local_payday || input.low_supplies {
                            ActionSlotTone::Ready
                        } else {
                            ActionSlotTone::Default
                        },
                        ActionSlotCommand::Prefill("+ship/leave".to_string()),
                    )
                },
                slot(
                    8,
                    "Quests",
                    ActionSlotTone::Quest,
                    ActionSlotCommand::OpenQuests,
                ),
            ],
            ActionBarContext::ShipDeck if input.in_crew => vec![
                slot(
                    1,
                    "Ship Log",
                    ActionSlotTone::Ready,
                    ActionSlotCommand::Prefill("+ship/orders".to_string()),
                ),
                slot(
                    2,
                    "Async Board",
                    ActionSlotTone::Quest,
                    ActionSlotCommand::Prefill("SIM TOURNAMENT".to_string()),
                ),
                slot(
                    3,
                    "Eng Sim",
                    if input.under_way {
                        ActionSlotTone::Ready
                    } else {
                        ActionSlotTone::Default
                    },
                    ActionSlotCommand::Prefill("go passage".to_string()),
                )
                .with_badge(input.sim_career_badge, false),
                slot(
                    4,
                    "Sailing",
                    ActionSlotTone::Default,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Sailing),
                ),
                slot(
                    5,
                    "Hold",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+ship/hold".to_string()),
                ),
                slot(
                    6,
                    "Ship",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+ship".to_string()),
                ),
                if input.under_way {
                    slot(
                        7,
                        "Orders",
                        ActionSlotTone::Default,
                        ActionSlotCommand::Prefill("+ship/orders".to_string()),
                    )
                } else {
                    slot(
                        7,
                        "Ashore",
                        if input.has_local_payday || input.low_supplies {
                            ActionSlotTone::Ready
                        } else {
                            ActionSlotTone::Default
                        },
                        ActionSlotCommand::Prefill("+ship/leave".to_string()),
                    )
                },
                slot(
                    8,
                    "Quests",
                    ActionSlotTone::Quest,
                    ActionSlotCommand::OpenQuests,
                ),
            ],
            ActionBarContext::ShipDeck if input.in_hold => vec![
                slot(
                    1,
                    if input.needs_rig_recovery {
                        "Recover Rig"
                    } else if input.has_local_payday {
                        "Sell Ashore"
                    } else if input.low_supplies {
                        "Refuel Ashore"
                    } else {
                        "Hold Manifest"
                    },
                    if input.needs_rig_recovery {
                        ActionSlotTone::Recover
                    } else if input.low_supplies {
                        ActionSlotTone::Warn
                    } else {
                        ActionSlotTone::Ready
                    },
                    if input.needs_rig_recovery {
                        ActionSlotCommand::Prefill(format!("+tv/{rig} recover go"))
                    } else if input.has_local_payday || input.low_supplies {
                        ActionSlotCommand::Prefill("+ship/leave".to_string())
                    } else {
                        ActionSlotCommand::Prefill("+ship/hold".to_string())
                    },
                ),
                slot(
                    2,
                    "Exchange",
                    ActionSlotTone::Default,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Trade),
                ),
                slot(
                    3,
                    "Eng Sim",
                    ActionSlotTone::Ready,
                    ActionSlotCommand::Prefill("go engineering".to_string()),
                )
                .with_badge(input.sim_career_badge, false),
                slot(
                    4,
                    "Ship",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+ship".to_string()),
                ),
                slot(
                    5,
                    "Rig Bay",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+tv/bay in".to_string()),
                ),
                slot(
                    6,
                    "Sailing",
                    ActionSlotTone::Default,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Sailing),
                ),
                if input.under_way {
                    slot(
                        7,
                        "Orders",
                        ActionSlotTone::Default,
                        ActionSlotCommand::Prefill("+ship/orders".to_string()),
                    )
                } else {
                    slot(
                        7,
                        "Ashore",
                        if input.has_local_payday || input.low_supplies {
                            ActionSlotTone::Ready
                        } else {
                            ActionSlotTone::Default
                        },
                        ActionSlotCommand::Prefill("+ship/leave".to_string()),
                    )
                },
                slot(
                    8,
                    "Quests",
                    ActionSlotTone::Quest,
                    ActionSlotCommand::OpenQuests,
                ),
            ],
            ActionBarContext::ShipDeck => vec![
                slot(
                    1,
                    if input.needs_rig_recovery {
                        "Recover Rig"
                    } else if input.has_local_payday {
                        "Sell Ashore"
                    } else if input.low_supplies {
                        "Refuel Ashore"
                    } else {
                        "Take Helm"
                    },
                    if input.needs_rig_recovery {
                        ActionSlotTone::Recover
                    } else if input.has_local_payday {
                        ActionSlotTone::Ready
                    } else if input.low_supplies {
                        ActionSlotTone::Warn
                    } else {
                        ActionSlotTone::Ready
                    },
                    if input.needs_rig_recovery {
                        ActionSlotCommand::Prefill(format!("+tv/{rig} recover go"))
                    } else if input.has_local_payday || input.low_supplies {
                        ActionSlotCommand::Prefill("+ship/leave".to_string())
                    } else {
                        ActionSlotCommand::Prefill("+helm/station helm".to_string())
                    },
                ),
                slot(
                    2,
                    "Sailing",
                    ActionSlotTone::Default,
                    ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Sailing),
                ),
                slot(
                    3,
                    "Hold",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+ship/hold".to_string()),
                ),
                slot(
                    4,
                    "Ship",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+ship".to_string()),
                ),
                slot(
                    5,
                    "Rig Bay",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+tv/bay in".to_string()),
                ),
                slot(
                    6,
                    "Ground",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+chart/ground".to_string()),
                ),
                if input.under_way {
                    slot(
                        7,
                        "Eng Sim",
                        ActionSlotTone::Ready,
                        ActionSlotCommand::Prefill("go passage".to_string()),
                    )
                    .with_badge(input.sim_career_badge.or(Some("Transit")), false)
                } else {
                    slot(
                        7,
                        "Ashore",
                        if input.has_local_payday || input.low_supplies {
                            ActionSlotTone::Ready
                        } else {
                            ActionSlotTone::Default
                        },
                        ActionSlotCommand::Prefill("+ship/leave".to_string()),
                    )
                },
                slot(
                    8,
                    "Quests",
                    ActionSlotTone::Quest,
                    ActionSlotCommand::OpenQuests,
                ),
            ],
            ActionBarContext::SpaceHelm => vec![
                slot(
                    1,
                    if input.under_way {
                        "Orders".to_string()
                    } else if input.goes_ashore {
                        "Step Ashore".to_string()
                    } else if input.low_supplies {
                        "Refuel Ashore".to_string()
                    } else {
                        format!("Plan {dest_lbl}")
                    },
                    if input.low_supplies && !input.under_way && !input.goes_ashore {
                        ActionSlotTone::Warn
                    } else {
                        ActionSlotTone::Ready
                    },
                    if input.under_way {
                        ActionSlotCommand::Prefill("+ship/orders".to_string())
                    } else if input.goes_ashore || input.low_supplies {
                        ActionSlotCommand::Prefill("+ship/leave".to_string())
                    } else {
                        ActionSlotCommand::Prefill(format!("+ship/plan {dest}"))
                    },
                ),
                slot(
                    2,
                    if input.under_way {
                        "Chart".to_string()
                    } else {
                        format!("Depart {dest}")
                    },
                    if input.low_supplies && !input.under_way {
                        ActionSlotTone::Warn
                    } else {
                        ActionSlotTone::Default
                    },
                    if input.under_way {
                        ActionSlotCommand::SwitchScreen(b'c')
                    } else {
                        ActionSlotCommand::Prefill(format!("+ship/undock {dest}"))
                    },
                ),
                // The way out is on the bar wherever she can be left.
                if input.docked {
                    slot(
                        3,
                        "Ashore",
                        ActionSlotTone::Default,
                        ActionSlotCommand::Prefill("+ship/leave".to_string()),
                    )
                } else {
                    slot(
                        3,
                        "Dock",
                        ActionSlotTone::Default,
                        ActionSlotCommand::Prefill(format!("+helm/dock {dest}")),
                    )
                },
                slot(
                    4,
                    "Scan",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+tac/scan".to_string()),
                ),
                slot(
                    5,
                    "Beam",
                    ActionSlotTone::Danger,
                    ActionSlotCommand::Prefill("+tac/beam".to_string()),
                ),
                slot(
                    6,
                    "Railgun",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+tac/railgun".to_string()),
                ),
                slot(
                    7,
                    "Torp",
                    ActionSlotTone::Warn,
                    ActionSlotCommand::Prefill("+tac/torp".to_string()),
                ),
                slot(
                    8,
                    "Stand Up",
                    ActionSlotTone::Default,
                    ActionSlotCommand::StandFromHelm,
                ),
            ],
            ActionBarContext::SurfaceRig => vec![
                slot(
                    1,
                    "Scan",
                    if input.quest_mining_step == Some("scan") {
                        ActionSlotTone::Quest
                    } else {
                        ActionSlotTone::Default
                    },
                    ActionSlotCommand::Prefill(format!("+tv/{rig} scan go")),
                )
                .with_badge(
                    (input.quest_mining_step == Some("scan")).then_some("Next"),
                    false,
                ),
                slot(
                    2,
                    "Sound",
                    if input.quest_mining_step == Some("sound") {
                        ActionSlotTone::Quest
                    } else {
                        ActionSlotTone::Default
                    },
                    ActionSlotCommand::Prefill(format!("+tv/{rig} sound go")),
                )
                .with_badge(
                    (input.quest_mining_step == Some("sound")).then_some("Next"),
                    false,
                ),
                slot(
                    3,
                    "Drill",
                    if input.quest_mining_step == Some("mine") {
                        ActionSlotTone::Quest
                    } else {
                        ActionSlotTone::Ready
                    },
                    ActionSlotCommand::Prefill(
                        input
                            .drill
                            .map_or_else(|| format!("+tv/{rig} mine go"), str::to_owned),
                    ),
                )
                .with_badge(
                    (input.quest_mining_step == Some("mine")).then_some("Next"),
                    false,
                ),
                slot(
                    4,
                    "Claim",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+claim/stake".to_string()),
                ),
                slot(
                    5,
                    "Unload",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill(format!("+tv/{rig} unload")),
                ),
                slot(
                    6,
                    "Recover",
                    if input.needs_rig_recovery {
                        ActionSlotTone::Recover
                    } else {
                        ActionSlotTone::Default
                    },
                    ActionSlotCommand::Prefill(format!("+tv/{rig} recover go")),
                ),
                slot(
                    7,
                    if input.ore_stowed && !input.needs_rig_recovery {
                        format!("Return {dest}")
                    } else if input.quarry_ground_mode {
                        "Site View".to_string()
                    } else {
                        "Ground".to_string()
                    },
                    if input.ore_stowed && !input.needs_rig_recovery {
                        ActionSlotTone::Ready
                    } else {
                        ActionSlotTone::Default
                    },
                    if input.ore_stowed && !input.needs_rig_recovery {
                        ActionSlotCommand::Prefill(format!("+ship/plan {dest}"))
                    } else {
                        ActionSlotCommand::ToggleQuarryGround
                    },
                ),
                slot(
                    8,
                    "Exit Bay",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("+tv/bay out".to_string()),
                ),
            ],
            ActionBarContext::GroundCombat => vec![
                slot(
                    1,
                    "Fire",
                    ActionSlotTone::Danger,
                    ActionSlotCommand::Prefill("fire".to_string()),
                )
                .with_badge(input.primary_weapon_badge, input.primary_weapon_cooling),
                slot(
                    2,
                    "Volley",
                    ActionSlotTone::Danger,
                    ActionSlotCommand::Prefill("fire all".to_string()),
                ),
                if let Some(next_des) = input
                    .next_lock_designator
                    .map(str::trim)
                    .filter(|s| !s.is_empty())
                {
                    slot(
                        3,
                        if input.lock_badge.is_some() {
                            "Next Lock"
                        } else {
                            "Lock"
                        },
                        ActionSlotTone::Quest,
                        ActionSlotCommand::Prefill(format!("lock {next_des}")),
                    )
                    .with_badge(input.lock_badge, false)
                } else {
                    slot(
                        3,
                        "Lock",
                        ActionSlotTone::Quest,
                        // `LOCK nearest` is a rule's word; an order names its contact.
                        ActionSlotCommand::Prefill("lock ".to_string()),
                    )
                    .with_badge(input.lock_badge, false)
                },
                slot(
                    4,
                    "Scan",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("scan".to_string()),
                ),
                slot(
                    5,
                    "EMCON",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("emcon".to_string()),
                ),
                slot(
                    6,
                    if input.weapons_free {
                        "Wpn Hold"
                    } else {
                        "Wpn Free"
                    },
                    if input.overheated {
                        ActionSlotTone::Danger
                    } else {
                        ActionSlotTone::Warn
                    },
                    ActionSlotCommand::Prefill(if input.weapons_free {
                        "fire hold".to_string()
                    } else {
                        "fire free".to_string()
                    }),
                )
                .with_badge(
                    Some(if input.overheated {
                        "Hot"
                    } else if input.weapons_free {
                        "Free"
                    } else {
                        "Hold"
                    }),
                    input.overheated,
                ),
                slot(
                    7,
                    "All Stop",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("speed 0".to_string()),
                ),
                slot(
                    8,
                    "Exit Pod",
                    ActionSlotTone::Default,
                    ActionSlotCommand::Prefill("exit".to_string()),
                ),
            ],
        };
        if input.on_pad && context != ActionBarContext::GroundCombat {
            if context == ActionBarContext::ShipDeck {
                for it in &mut slots {
                    let plain = ActionSlotTone::Default;
                    if it.slot == 7 {
                        let enter = ActionSlotCommand::Prefill("+tv/bay in".to_owned());
                        *it = slot(7, "Rig Bay", plain, enter);
                    } else if it.label == "Rig Bay" {
                        let status = ActionSlotCommand::Prefill("+tv".to_owned());
                        *it = slot(it.slot, "Rigs", plain, status);
                    }
                }
            }
            if let Some(pad) = input.pad
                && let Some(command) = &pad.command
            {
                let act = ActionSlotCommand::Prefill(command.clone());
                slots[0] = slot(1, pad.label.as_str(), ActionSlotTone::Quest, act);
            }
        }

        Some(Self {
            context,
            slots,
            focus_summary: input
                .focus_summary
                .map(str::trim)
                .filter(|s| !s.is_empty())
                .map(ToOwned::to_owned),
            active_slot: input.active_slot,
        })
    }

    /// Look up a 1-based slot (`1..=8`).
    #[must_use]
    pub fn slot(&self, one_based: u8) -> Option<&ActionBarSlot> {
        self.slots.iter().find(|s| s.slot == one_based)
    }

    /// Render the single-row sci-fi context action bar within `width` columns.
    #[must_use]
    pub fn render_line(&self, width: usize, utf8: bool, color: ColorDepth) -> Line<'static> {
        self.render_line_with_hits(width, utf8, color).0
    }

    /// Render the single-row sci-fi context action bar and return exact
    /// `(start_col, end_col, slot_number)` ranges relative to column 0 (B-105).
    #[must_use]
    pub fn render_line_with_hits(
        &self,
        width: usize,
        utf8: bool,
        color: ColorDepth,
    ) -> (Line<'static>, Vec<(u16, u16, u8)>) {
        let mono = matches!(color, ColorDepth::None);
        let badge_text = if utf8 {
            format!("◢ {} ◣", self.context.badge())
        } else {
            format!("[{}]", self.context.badge())
        };
        let badge_style = if mono {
            Style::default().add_modifier(Modifier::BOLD | Modifier::REVERSED)
        } else {
            Style::default()
                .fg(Color::Black)
                .bg(self.context.badge_color())
                .add_modifier(Modifier::BOLD)
        };
        let wide = if utf8 { " │ " } else { " | " };
        // `keycap` takes three columns with either mark.
        let slot_len = |s: &ActionBarSlot| {
            let badge = s.badge.as_deref().map_or(0, |b| b.chars().count() + 3);
            4 + s.label.chars().count() + badge
        };
        let slots_len = |sep: &str| -> usize {
            let sep_len = sep.chars().count();
            self.slots.iter().map(|s| sep_len + slot_len(s)).sum()
        };
        let mut spans = vec![Span::styled(badge_text.clone(), badge_style)];
        let mut hits: Vec<(u16, u16, u8)> = Vec::with_capacity(self.slots.len());
        let mut used = badge_text.chars().count();

        let hint = " (Shift+1-8)";
        // The actions go before what stands before them: the hint goes first, then the lines between the actions,
        // and then the focus, which the window beside the bar shows too.
        let pill = self.focus_summary.as_deref().map(|focus| {
            let trimmed = cut(focus, 24);
            if utf8 {
                format!(" ⟨{trimmed}⟩")
            } else {
                format!(" <{trimmed}>")
            }
        });
        let pill_len = pill.as_deref().map_or(0, |pill| pill.chars().count());
        let sep = if used + pill_len + slots_len(wide) <= width {
            wide
        } else {
            " "
        };
        let has_hint = used + pill_len + hint.len() + slots_len(sep) <= width;
        if let Some(pill) = pill
            && used + pill_len + slots_len(sep) <= width
        {
            let style = Style::default().add_modifier(Modifier::BOLD);
            let style = if mono {
                style
            } else {
                style.fg(Color::LightCyan)
            };
            spans.push(Span::styled(pill, style));
            used += pill_len;
        }

        if has_hint {
            spans.push(Span::styled(
                hint.to_string(),
                if mono {
                    Style::default()
                } else {
                    Style::default().fg(Color::DarkGray)
                },
            ));
            used += hint.len();
        }

        let sep_len = sep.chars().count();
        for (at, s) in self.slots.iter().enumerate() {
            let is_active = self.active_slot == Some(s.slot);
            let keycap = if mono {
                if is_active {
                    format!("*{}*", s.slot)
                } else {
                    format!("[{}]", s.slot)
                }
            } else {
                format!(" {} ", s.slot)
            };
            let badge_tail = s
                .badge
                .as_deref()
                .map(|b| format!(" ({b})"))
                .unwrap_or_default();
            let piece_len = sep_len + slot_len(s);
            let rest = self.slots.len() - at;
            // Room for the mark of those that do not fit, unless this one is the last.
            let mark = if rest > 1 { " +8".len() } else { 0 };
            if used + piece_len + mark > width {
                spans.push(Span::raw(cut(
                    &format!(" +{rest}"),
                    width.saturating_sub(used),
                )));
                break;
            }
            let slot_start = used + sep_len;
            let slot_end = used + piece_len;
            hits.push((slot_start as u16, slot_end as u16, s.slot));
            spans.push(Span::styled(
                sep.to_string(),
                if mono {
                    Style::default()
                } else {
                    Style::default().fg(Color::DarkGray)
                },
            ));
            let tone_color = match s.tone {
                ActionSlotTone::Ready => Color::Green,
                ActionSlotTone::Warn => Color::Yellow,
                ActionSlotTone::Quest => Color::LightYellow,
                ActionSlotTone::Recover | ActionSlotTone::Danger => Color::LightRed,
                ActionSlotTone::Default => Color::Cyan,
            };
            let key_style = if mono {
                let st = Style::default().add_modifier(Modifier::BOLD);
                if is_active {
                    st.add_modifier(Modifier::REVERSED)
                } else {
                    st
                }
            } else if is_active {
                Style::default()
                    .fg(Color::Black)
                    .bg(Color::White)
                    .add_modifier(Modifier::BOLD)
            } else if s.cooling {
                Style::default()
                    .fg(Color::Black)
                    .bg(Color::DarkGray)
                    .add_modifier(Modifier::BOLD)
            } else {
                Style::default()
                    .fg(Color::Black)
                    .bg(tone_color)
                    .add_modifier(Modifier::BOLD)
            };
            let lbl_style = if mono {
                if is_active {
                    Style::default().add_modifier(Modifier::BOLD | Modifier::UNDERLINED)
                } else {
                    Style::default()
                }
            } else if is_active {
                Style::default()
                    .fg(Color::White)
                    .add_modifier(Modifier::BOLD | Modifier::UNDERLINED)
            } else if s.cooling {
                Style::default().fg(Color::DarkGray)
            } else if matches!(s.tone, ActionSlotTone::Default) {
                Style::default().fg(Color::White)
            } else {
                Style::default().fg(tone_color).add_modifier(Modifier::BOLD)
            };
            spans.push(Span::styled(keycap, key_style));
            spans.push(Span::raw(" "));
            spans.push(Span::styled(s.label.clone(), lbl_style));
            if !badge_tail.is_empty() {
                let badge_style = if mono {
                    Style::default()
                } else if s.cooling {
                    Style::default().fg(Color::Yellow)
                } else {
                    Style::default().fg(Color::LightCyan)
                };
                spans.push(Span::styled(badge_tail, badge_style));
            }
            used += piece_len;
        }

        (Line::from(spans), hits)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn swaps_context_slots_across_all_five_stances() {
        let walk = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::StationWalk),
            has_local_payday: true,
            ..Default::default()
        })
        .expect("station walk bar");
        assert_eq!(walk.context.badge(), "Station Walk");
        assert_eq!(walk.slots.len(), 8);
        assert_eq!(walk.slot(1).unwrap().label, "Sell Cargo");
        assert_eq!(walk.slot(1).unwrap().tone, ActionSlotTone::Ready);

        let deck = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::ShipDeck),
            needs_rig_recovery: true,
            rig_slot: 1,
            ..Default::default()
        })
        .expect("ship deck bar");
        assert_eq!(deck.slot(1).unwrap().label, "Recover Rig");
        assert_eq!(
            deck.slot(1).unwrap().command,
            ActionSlotCommand::Prefill("+tv/1 recover go".to_string())
        );

        let helm = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::SpaceHelm),
            dest_port: "stickney",
            dest_label: "Stickney",
            ..Default::default()
        })
        .expect("space helm bar");
        assert_eq!(helm.slot(1).unwrap().label, "Plan Stickney");
        assert_eq!(
            helm.slot(8).unwrap().command,
            ActionSlotCommand::StandFromHelm
        );

        let rig = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::SurfaceRig),
            dest_port: "ceres",
            ore_stowed: true,
            quest_mining_step: Some("mine"),
            ..Default::default()
        })
        .expect("surface rig bar");
        assert_eq!(rig.slot(3).unwrap().label, "Drill");
        assert_eq!(rig.slot(3).unwrap().tone, ActionSlotTone::Quest);
        assert_eq!(rig.slot(7).unwrap().label, "Return ceres");

        let combat = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::GroundCombat),
            weapons_free: true,
            ..Default::default()
        })
        .expect("ground combat bar");
        assert_eq!(combat.slot(1).unwrap().label, "Fire");
        assert_eq!(combat.slot(6).unwrap().label, "Wpn Hold");
        assert_eq!(shift_digit_to_slot('!'), Some(1));
        assert_eq!(shift_digit_to_slot('*'), Some(8));

        // Wave 192: sci-fi angled badge in UTF-8 + bracket fallback in ASCII
        let utf8_line = walk.render_line(140, true, ColorDepth::TrueColor);
        let utf8_text: String = utf8_line.spans.iter().map(|s| s.content.as_ref()).collect();
        assert!(utf8_text.contains("◢ Station Walk ◣"));
        assert!(utf8_text.contains(" 1 "));
        let ascii_line = walk.render_line(140, false, ColorDepth::None);
        let ascii_text: String = ascii_line
            .spans
            .iter()
            .map(|s| s.content.as_ref())
            .collect();
        assert!(ascii_text.contains("[Station Walk]"));
        assert!(ascii_text.contains("[1]"));

        // Wave 194: focus telemetry pill & active keypress slot pulse
        let focused = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::GroundCombat),
            weapons_free: true,
            focus_summary: Some("Lock: B1 140m"),
            active_slot: Some(1),
            ..Default::default()
        })
        .expect("focused combat bar");
        let focused_utf8: String = focused
            .render_line(140, true, ColorDepth::TrueColor)
            .spans
            .iter()
            .map(|s| s.content.as_ref())
            .collect();
        assert!(focused_utf8.contains("⟨Lock: B1 140m⟩"));
        let focused_ascii: String = focused
            .render_line(140, false, ColorDepth::None)
            .spans
            .iter()
            .map(|s| s.content.as_ref())
            .collect();
        assert!(focused_ascii.contains("<Lock: B1 140m>"));
        assert!(focused_ascii.contains("*1*"));

        // Wave 196: Ship Deck inside Engineering swaps to Onboard Combat Simulator Bay slots
        let eng = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::ShipDeck),
            in_engineering: true,
            focus_summary: Some("Eng Sim Bay (~222s lag)"),
            ..Default::default()
        })
        .expect("engineering ship deck bar");
        assert_eq!(eng.slot(1).unwrap().label, "Sim Bay");
        assert_eq!(
            eng.slot(1).unwrap().command,
            ActionSlotCommand::OpenWalkDrawer(PortDrawerKind::Sim)
        );
        assert_eq!(eng.slot(2).unwrap().label, "Drill: Gunnery");
        assert_eq!(
            eng.slot(2).unwrap().command,
            ActionSlotCommand::Prefill("SIM DRILL gunnery".to_string())
        );
        assert_eq!(eng.slot(3).unwrap().label, "Async Board");

        // Wave 199: Crew Quarters & Cargo Hold compartment-specific Ship Deck action slots
        let crew = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::ShipDeck),
            in_crew: true,
            ..Default::default()
        })
        .expect("crew quarters ship deck bar");
        assert_eq!(crew.slot(1).unwrap().label, "Ship Log");
        assert_eq!(
            crew.slot(1).unwrap().command,
            ActionSlotCommand::Prefill("+ship/orders".to_string())
        );
        assert_eq!(crew.slot(2).unwrap().label, "Async Board");
        assert_eq!(
            crew.slot(2).unwrap().command,
            ActionSlotCommand::Prefill("SIM TOURNAMENT".to_string())
        );

        let hold = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::ShipDeck),
            in_hold: true,
            ..Default::default()
        })
        .expect("cargo hold ship deck bar");
        assert_eq!(hold.slot(1).unwrap().label, "Hold Manifest");
        assert_eq!(
            hold.slot(1).unwrap().command,
            ActionSlotCommand::Prefill("+ship/hold".to_string())
        );
        assert_eq!(hold.slot(3).unwrap().label, "Eng Sim");
        assert_eq!(
            hold.slot(3).unwrap().command,
            ActionSlotCommand::Prefill("go engineering".to_string())
        );
    }

    #[test]
    fn wave203_action_bar_renders_slot_readiness_badges_and_cooling_dimming() {
        let bar = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::GroundCombat),
            weapons_free: true,
            primary_weapon_badge: Some("4s"),
            primary_weapon_cooling: true,
            lock_badge: Some("84%"),
            overheated: true,
            ..Default::default()
        })
        .expect("ground combat bar");

        let fire = bar.slot(1).expect("slot 1");
        assert_eq!(fire.badge.as_deref(), Some("4s"));
        assert!(fire.cooling);
        assert_eq!(bar.slot(3).unwrap().badge.as_deref(), Some("84%"));
        assert_eq!(bar.slot(6).unwrap().badge.as_deref(), Some("Hot"));
        assert!(bar.slot(6).unwrap().cooling);

        let rendered: String = bar
            .render_line(180, true, ColorDepth::Ansi16)
            .spans
            .into_iter()
            .map(|sp| sp.content.into_owned())
            .collect();
        assert!(rendered.contains("Fire (4s)"), "{rendered}");
        assert!(rendered.contains("Lock (84%)"), "{rendered}");
        assert!(rendered.contains("Wpn Hold (Hot)"), "{rendered}");
    }

    #[test]
    fn wave207_engineering_and_transit_ship_deck_action_bar_wires_career_badge_and_recommended_drill()
     {
        let eng = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::ShipDeck),
            in_engineering: true,
            under_way: true,
            sim_career_badge: Some("2/3"),
            sim_recommended_drill_id: Some("gauntlet"),
            sim_recommended_drill_label: Some("Chase Gold: Gauntlet"),
            sim_recommended_next_medal: Some("Gold"),
            ..Default::default()
        })
        .expect("engineering bar");

        assert_eq!(eng.slot(1).unwrap().badge.as_deref(), Some("2/3"));
        assert_eq!(eng.slot(2).unwrap().label, "Chase Gold: Gauntlet");
        assert_eq!(eng.slot(2).unwrap().badge.as_deref(), Some("Gold"));
        assert_eq!(
            eng.slot(2).unwrap().command,
            ActionSlotCommand::Prefill("SIM DRILL gauntlet".to_string())
        );
        // Under way swaps docked-only Ashore to Bridge return route
        assert_eq!(eng.slot(7).unwrap().label, "Bridge");
        assert_eq!(
            eng.slot(7).unwrap().command,
            ActionSlotCommand::Prefill("go passage".to_string())
        );

        let transit_bridge = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::ShipDeck),
            under_way: true,
            sim_career_badge: Some("2/3"),
            ..Default::default()
        })
        .expect("transit bridge bar");
        assert_eq!(transit_bridge.slot(7).unwrap().label, "Eng Sim");
        assert_eq!(
            transit_bridge.slot(7).unwrap().badge.as_deref(),
            Some("2/3")
        );
        assert_eq!(
            transit_bridge.slot(7).unwrap().command,
            ActionSlotCommand::Prefill("go passage".to_string())
        );
    }

    #[test]
    fn wave209_ground_combat_action_bar_cycles_live_hostiles_and_shows_lock_index() {
        let frame = serde_json::json!({
            "lock_designator": "H1",
            "lock_percent": 84,
            "contacts": [
                { "designator": "F1", "friendly": true, "relation": "friend", "reads_dead": false },
                { "designator": "H1", "friendly": false, "relation": "hostile", "reads_dead": false },
                { "designator": "W9", "friendly": false, "relation": "hostile", "reads_dead": true },
                { "designator": "H2", "friendly": false, "relation": "hostile", "reads_dead": false },
                { "designator": "U3", "friendly": false, "relation": "unknown", "reads_dead": null }
            ]
        });

        assert_eq!(locked_hostile_index(&frame), Some((1, 3)));
        assert_eq!(
            cycle_hostile_designator(&frame, 1),
            Some(("H2".to_string(), 2, 3))
        );
        assert_eq!(
            cycle_hostile_designator(&frame, -1),
            Some(("U3".to_string(), 3, 3))
        );

        let bar = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::GroundCombat),
            lock_badge: Some("1/3 · 84%"),
            next_lock_designator: Some("H2"),
            ..Default::default()
        })
        .expect("ground combat bar");

        let lock_slot = bar.slot(3).expect("slot 3");
        assert_eq!(lock_slot.label, "Next Lock");
        // B-451: with nothing locked and nothing to lock the slot asks for a name; the server
        // refuses `LOCK nearest` as an order.
        let bare = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::GroundCombat),
            ..Default::default()
        })
        .expect("ground combat bar");
        let lock = bare.slot(3).expect("slot 3");
        assert_eq!(lock.label, "Lock");
        assert_eq!(lock.command, ActionSlotCommand::Prefill("lock ".into()));
        assert_eq!(lock_slot.badge.as_deref(), Some("1/3 · 84%"));
        assert_eq!(
            lock_slot.command,
            ActionSlotCommand::Prefill("lock H2".to_string())
        );
    }
}
