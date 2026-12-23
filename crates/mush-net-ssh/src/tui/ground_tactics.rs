//! Waves X–LR Ground Combat tactical engine, safety guards, advisory
//! evaluators, and Simulator Lobby helpers for the SSH Kitty/TUI client.
//!
//! Strictly honors the arena observer rule (doc 16 §1): reads ONLY the held
//! `arena.cockpit` v10 JSON frame and never joins external world state.

use serde_json::Value;

// ---------------------------------------------------------------------------
// Core safety-guard predicates (Waves F*–LR)
// ---------------------------------------------------------------------------

/// Whether the player's own ground unit is wrecked/destroyed.
#[must_use]
pub fn is_ground_wrecked(frame: &Value) -> bool {
    frame.get("wreck").and_then(Value::as_bool) == Some(true)
}

/// Reactor power state (`"online"`, `"starting"`, `"offline"` / `"off"`).
#[must_use]
pub fn ground_power_state(frame: &Value) -> &str {
    frame
        .get("power")
        .and_then(Value::as_str)
        .unwrap_or("online")
}

/// Whether reactor power is NOT online (`off` / `offline` / `starting`).
#[must_use]
pub fn is_ground_power_not_online(frame: &Value) -> bool {
    let p = ground_power_state(frame).to_ascii_lowercase();
    p == "off" || p == "offline" || p == "starting"
}

/// Whether reactor power is completely cold (`off` / `offline`, startup needed).
#[must_use]
pub fn is_ground_reactor_cold(frame: &Value) -> bool {
    let p = ground_power_state(frame).to_ascii_lowercase();
    p == "off" || p == "offline"
}

/// Whether the unit is immobile (damaged drive/tracks/legs).
#[must_use]
pub fn is_ground_immobile(frame: &Value) -> bool {
    frame.get("immobile").and_then(Value::as_bool) == Some(true)
}

/// Whether the unit's movement path is currently blocked (`HELD`).
#[must_use]
pub fn is_ground_blocked(frame: &Value) -> bool {
    frame.get("blocked").and_then(Value::as_bool) == Some(true)
}

/// Whether weapon fire gate is currently `FIRE FREE` (`weapons_free != false`).
#[must_use]
pub fn is_ground_weapons_free(frame: &Value) -> bool {
    frame
        .get("weapons_free")
        .and_then(Value::as_bool)
        .unwrap_or(true)
}

/// Whether the unit is armed with at least one weapon entry.
#[must_use]
pub fn is_ground_armed(frame: &Value) -> bool {
    if frame.get("armed").and_then(Value::as_bool) == Some(false) {
        return false;
    }
    frame
        .get("weapons")
        .and_then(Value::as_array)
        .is_some_and(|w| !w.is_empty())
}

/// Whether a single weapon has ammunition available (or infinite ammo when `rounds_max == 0`).
#[must_use]
pub fn weapon_has_ammo(w: &Value) -> bool {
    let max = w.get("rounds_max").and_then(Value::as_i64).unwrap_or(0);
    if max <= 0 {
        return true;
    }
    w.get("rounds").and_then(Value::as_i64).unwrap_or(0) > 0
}

/// Whether EVERY weapon on the platform is out of finite ammunition (or platform is unarmed).
#[must_use]
pub fn is_ground_all_dry(frame: &Value) -> bool {
    if !is_ground_armed(frame) {
        return true;
    }
    let Some(weapons) = frame.get("weapons").and_then(Value::as_array) else {
        return true;
    };
    !weapons.iter().any(weapon_has_ammo)
}

/// Whether propulsion / throttle orders are blocked (wrecked, reactor not online, or immobile).
#[must_use]
pub fn is_ground_motion_blocked(frame: &Value) -> bool {
    is_ground_wrecked(frame) || is_ground_power_not_online(frame) || is_ground_immobile(frame)
}

/// Whether steering / heading orders are blocked (wrecked or reactor not online).
#[must_use]
pub fn is_ground_steering_blocked(frame: &Value) -> bool {
    is_ground_wrecked(frame) || is_ground_power_not_online(frame)
}

/// Whether offensive weapons firing is blocked on own-unit state alone.
#[must_use]
pub fn is_ground_weapons_blocked(frame: &Value) -> bool {
    is_ground_wrecked(frame)
        || is_ground_power_not_online(frame)
        || !is_ground_armed(frame)
        || is_ground_all_dry(frame)
}

// ---------------------------------------------------------------------------
// Contact IFF classification & live hostile cycling
// ---------------------------------------------------------------------------

/// Normalized IFF relation for a ground contact.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum GroundRelation {
    Hostile,
    Friendly,
    Neutral,
    Unknown,
}

#[must_use]
pub fn contact_relation(c: &Value) -> GroundRelation {
    if c.get("friendly").and_then(Value::as_bool) == Some(true) {
        return GroundRelation::Friendly;
    }
    match c
        .get("relation")
        .and_then(Value::as_str)
        .unwrap_or("")
        .to_ascii_lowercase()
        .as_str()
    {
        "friendly" | "ally" | "own" => GroundRelation::Friendly,
        "neutral" => GroundRelation::Neutral,
        "hostile" | "enemy" | "foe" => GroundRelation::Hostile,
        _ => GroundRelation::Unknown,
    }
}

#[must_use]
pub fn contact_reads_dead(c: &Value) -> bool {
    c.get("reads_dead").and_then(Value::as_bool) == Some(true)
        || c.get("health")
            .and_then(Value::as_str)
            .is_some_and(|h| h.eq_ignore_ascii_case("wreck") || h.eq_ignore_ascii_case("destroyed"))
}

/// Whether a contact is a valid live hostile / unknown target (NOT wrecked, friendly, or neutral).
#[must_use]
pub fn is_live_hostile_contact(c: &Value) -> bool {
    if contact_reads_dead(c) {
        return false;
    }
    !matches!(
        contact_relation(c),
        GroundRelation::Friendly | GroundRelation::Neutral
    )
}

/// Find the currently locked contact object in `frame.contacts` by `lock_designator`.
#[must_use]
pub fn locked_contact(frame: &Value) -> Option<&Value> {
    let des = frame.get("lock_designator").and_then(Value::as_str)?;
    frame
        .get("contacts")
        .and_then(Value::as_array)?
        .iter()
        .find(|c| {
            c.get("designator")
                .and_then(Value::as_str)
                .is_some_and(|d| d.eq_ignore_ascii_case(des))
        })
}

/// Reason a currently locked contact is a non-threat (Waves HI–LR non-threat IFF isolation).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum NonThreatReason {
    Wreck,
    Friendly,
    Neutral,
}

impl NonThreatReason {
    /// What the lock is, after `<name> is `.
    #[must_use]
    pub const fn words(self) -> &'static str {
        match self {
            Self::Wreck => "a wreck",
            Self::Friendly => "friendly",
            Self::Neutral => "neutral",
        }
    }
}

#[must_use]
pub fn locked_non_threat_reason(frame: &Value) -> Option<NonThreatReason> {
    let c = locked_contact(frame)?;
    if contact_reads_dead(c) {
        return Some(NonThreatReason::Wreck);
    }
    match contact_relation(c) {
        GroundRelation::Friendly => Some(NonThreatReason::Friendly),
        GroundRelation::Neutral => Some(NonThreatReason::Neutral),
        GroundRelation::Hostile | GroundRelation::Unknown => None,
    }
}

/// Whether firing at the current lock is blocked due to own state OR non-threat IFF lock.
#[must_use]
pub fn is_ground_fire_blocked_at_lock(frame: &Value) -> bool {
    is_ground_weapons_blocked(frame) || locked_non_threat_reason(frame).is_some()
}

/// Whether a volley has nothing to do at the current lock: own state, or a wreck. A friendly
/// or a neutral may be fired on (Q-CF-9), so a volley is still planned; the fire keys ask for
/// a second press first (Q-53-14).
#[must_use]
pub fn is_ground_volley_blocked(frame: &Value) -> bool {
    is_ground_weapons_blocked(frame)
        || locked_non_threat_reason(frame) == Some(NonThreatReason::Wreck)
}

/// Live hostile contacts sorted nearest-first by `range_m`.
#[must_use]
pub fn list_live_hostiles(frame: &Value) -> Vec<&Value> {
    let mut out: Vec<&Value> = frame
        .get("contacts")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter(|c| is_live_hostile_contact(c))
        .collect();
    out.sort_by(|a, b| {
        let ra = a.get("range_m").and_then(Value::as_f64).unwrap_or(f64::MAX);
        let rb = b.get("range_m").and_then(Value::as_f64).unwrap_or(f64::MAX);
        ra.total_cmp(&rb)
    });
    out
}

/// Pick next/previous live hostile designator (`dir >= 0` forward, `< 0` reverse).
#[must_use]
pub fn pick_next_hostile_designator(
    frame: &Value,
    current: Option<&str>,
    dir: i8,
) -> Option<String> {
    let list: Vec<&str> = list_live_hostiles(frame)
        .into_iter()
        .filter_map(|c| c.get("designator").and_then(Value::as_str))
        .collect();
    if list.is_empty() {
        return None;
    }
    let idx = current.and_then(|cur| list.iter().position(|d| d.eq_ignore_ascii_case(cur)));
    let next = match idx {
        Some(i) if dir >= 0 => (i + 1) % list.len(),
        Some(i) => (i + list.len() - 1) % list.len(),
        None if dir >= 0 => 0,
        None => list.len() - 1,
    };
    Some(list[next].to_string())
}

/// Pick the best live hostile contact (highest hit odds, tie-breaking on nearest range).
#[must_use]
pub fn pick_best_hostile_designator(frame: &Value) -> Option<String> {
    let mut best: Option<(&str, i64, f64)> = None;
    for c in list_live_hostiles(frame) {
        let Some(des) = c.get("designator").and_then(Value::as_str) else {
            continue;
        };
        let max_odds = c
            .get("odds")
            .and_then(Value::as_array)
            .into_iter()
            .flatten()
            .filter_map(|o| o.get("percent").and_then(Value::as_i64))
            .max()
            .unwrap_or(0);
        let range = c.get("range_m").and_then(Value::as_f64).unwrap_or(f64::MAX);
        let better = match best {
            None => true,
            Some((_, bo, br)) => max_odds > bo || (max_odds == bo && range < br),
        };
        if better {
            best = Some((des, max_odds, range));
        }
    }
    best.map(|(d, _, _)| d.to_string())
}

// ---------------------------------------------------------------------------
// Clock bearing, hull integrity & directional armor quads
// ---------------------------------------------------------------------------

/// Format relative degrees (`-180..=180` or `0..360`) as a 12-hour clock position (`"12h"`, `"3h"`, ...).
#[must_use]
pub fn format_clock_position(relative_deg: f64) -> String {
    let norm = relative_deg.rem_euclid(360.0);
    let hour = (((norm + 15.0) / 30.0).floor() as i64) % 12;
    let clock = if hour == 0 { 12 } else { hour };
    format!("{clock}h")
}

/// Format relative arc badge (`"Ahead"`, `"Stbd"`, `"Port"`, `"Astern"`).
#[must_use]
pub fn format_relative_arc(relative_deg: f64) -> &'static str {
    let mut rel = relative_deg.rem_euclid(360.0);
    if rel > 180.0 {
        rel -= 360.0;
    }
    if rel.abs() <= 45.0 {
        "Ahead"
    } else if rel.abs() >= 135.0 {
        "Astern"
    } else if rel > 0.0 {
        "Stbd"
    } else {
        "Port"
    }
}

/// Aggregate own hull integrity percentage (`0..=100`) across all sections' internals.
#[must_use]
pub fn compute_own_hull_integrity_pct(frame: &Value) -> Option<i64> {
    if is_ground_wrecked(frame) {
        return Some(0);
    }
    let sections = frame.get("sections").and_then(Value::as_array)?;
    let mut left = 0i64;
    let mut max = 0i64;
    for sec in sections {
        let smax = sec
            .get("internals_max")
            .and_then(Value::as_i64)
            .unwrap_or(0);
        if smax <= 0 {
            continue;
        }
        max += smax;
        let dead = sec
            .get("condition")
            .and_then(Value::as_str)
            .is_some_and(|c| c.eq_ignore_ascii_case("destroyed"));
        if !dead {
            left += sec
                .get("internals")
                .and_then(Value::as_i64)
                .unwrap_or(0)
                .clamp(0, smax);
        }
    }
    if max <= 0 {
        return None;
    }
    Some(((left * 100) + max / 2) / max)
}

/// Directional armor percentages (`F`, `L`, `R`, `A`) across all section facets.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ArmorQuads {
    pub front: i64,
    pub left: i64,
    pub right: i64,
    pub rear: i64,
}

#[must_use]
pub fn evaluate_armor_quads(frame: &Value) -> Option<ArmorQuads> {
    let sections = frame.get("sections").and_then(Value::as_array)?;
    let mut sums = [(0i64, 0i64); 4]; // F, L, R, A
    let mut any = false;
    for sec in sections {
        let Some(facets) = sec.get("facets").and_then(Value::as_array) else {
            continue;
        };
        for f in facets {
            let id = f
                .get("id")
                .and_then(Value::as_str)
                .unwrap_or("")
                .to_ascii_lowercase();
            let slot = if id.contains("front") || id.contains("fore") || id == "f" {
                0
            } else if id.contains("left") || id.contains("port") || id == "l" {
                1
            } else if id.contains("right") || id.contains("stbd") || id == "r" {
                2
            } else if id.contains("rear") || id.contains("aft") || id == "back" || id == "a" {
                3
            } else {
                continue;
            };
            let max = f.get("armor_max").and_then(Value::as_i64).unwrap_or(0);
            if max <= 0 {
                continue;
            }
            let cur = f
                .get("armor")
                .and_then(Value::as_i64)
                .unwrap_or(0)
                .clamp(0, max);
            sums[slot].0 += cur;
            sums[slot].1 += max;
            any = true;
        }
    }
    if !any {
        return None;
    }
    let pct = |(c, m): (i64, i64)| -> i64 { if m <= 0 { 100 } else { ((c * 100) + m / 2) / m } };
    Some(ArmorQuads {
        front: pct(sums[0]),
        left: pct(sums[1]),
        right: pct(sums[2]),
        rear: pct(sums[3]),
    })
}

// ---------------------------------------------------------------------------
// Thermal telemetry & safe volley planning (Waves BF, LI, LT)
// ---------------------------------------------------------------------------

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ThermalTone {
    Nominal,
    Warm,
    Critical,
    Overheat,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ThermalTelemetry {
    pub current: i64,
    pub max: i64,
    pub pct: i64,
    pub headroom: i64,
    pub overheated: bool,
    pub ready_volley_heat: i64,
    pub volley_projected_pct: i64,
    pub volley_would_overheat: bool,
    pub tone: ThermalTone,
}

/// Evaluate current thermal budget and projected volley heat.
/// Wave LI guard: excludes weapon volley heat when wrecked, reactor not online,
/// unarmed, all-dry, or locked on a non-threat contact.
#[must_use]
pub fn evaluate_thermal_telemetry(frame: &Value) -> Option<ThermalTelemetry> {
    let h = frame.get("heat").filter(|v| v.is_object())?;
    let max = h.get("max").and_then(Value::as_i64).unwrap_or(0);
    if max <= 0 {
        return None;
    }
    let current = h.get("heat").and_then(Value::as_i64).unwrap_or(0).max(0);
    let overheated = h.get("overheated").and_then(Value::as_bool) == Some(true) || current >= max;
    let pct = ((current * 100) + max / 2) / max;
    let headroom = (max - current).max(0);

    let ready_volley_heat = if is_ground_volley_blocked(frame) {
        0
    } else {
        frame
            .get("weapons")
            .and_then(Value::as_array)
            .into_iter()
            .flatten()
            .filter(|w| w.get("ready").and_then(Value::as_bool) == Some(true) && weapon_has_ammo(w))
            .map(|w| {
                w.get("heat_per_shot")
                    .and_then(Value::as_i64)
                    .unwrap_or(0)
                    .max(0)
            })
            .sum()
    };
    let proj_total = current.saturating_add(ready_volley_heat);
    let volley_projected_pct = ((proj_total * 100) + max / 2) / max;
    // B-40: server `arena/heat.rs:143` triggers overheat strictly on `> max`.
    let volley_would_overheat = ready_volley_heat > 0 && proj_total > max;
    let tone = if overheated {
        ThermalTone::Overheat
    } else if pct >= 85 {
        ThermalTone::Critical
    } else if pct >= 60 {
        ThermalTone::Warm
    } else {
        ThermalTone::Nominal
    };
    Some(ThermalTelemetry {
        current,
        max,
        pct,
        headroom,
        overheated,
        ready_volley_heat,
        volley_projected_pct,
        volley_would_overheat,
        tone,
    })
}

/// Safe volley plan (Wave BF / LT): selects ready, loaded weapons that fit inside
/// remaining thermal headroom (highest hit-% first), falling back to `FIRE ALL`
/// when full volley is thermally safe.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct GroundVolleyPlan {
    /// Commands to emit (e.g. `["FIRE ALL"]` or `["FIRE cannon", "FIRE mg"]`).
    pub commands: Vec<String>,
    /// How many ready loaded weapons are included.
    pub included: usize,
    /// Total ready loaded weapons available.
    pub total_ready: usize,
    /// Whether weapons were trimmed to avoid overheating.
    pub trimmed_for_heat: bool,
}

#[must_use]
pub fn evaluate_ground_volley_plan(frame: &Value) -> Option<GroundVolleyPlan> {
    if is_ground_volley_blocked(frame) {
        return None;
    }
    let weapons = frame.get("weapons").and_then(Value::as_array)?;
    let mut ready: Vec<(&str, i64, i64)> = weapons
        .iter()
        .filter(|w| w.get("ready").and_then(Value::as_bool) == Some(true) && weapon_has_ammo(w))
        .filter_map(|w| {
            let id = w.get("id").and_then(Value::as_str)?;
            let pct = w.get("percent").and_then(Value::as_i64).unwrap_or(0);
            let heat = w
                .get("heat_per_shot")
                .and_then(Value::as_i64)
                .unwrap_or(0)
                .max(0);
            Some((id, pct, heat))
        })
        .collect();
    if ready.is_empty() {
        return None;
    }
    let total_ready = ready.len();
    let thermal = evaluate_thermal_telemetry(frame);
    let Some(t) = thermal else {
        return Some(GroundVolleyPlan {
            commands: vec!["FIRE ALL".to_string()],
            included: total_ready,
            total_ready,
            trimmed_for_heat: false,
        });
    };
    if t.overheated {
        // Still allow cold (0-heat) guns when overheated.
        let cold: Vec<String> = ready
            .iter()
            .filter(|(_, _, h)| *h == 0)
            .map(|(id, _, _)| format!("FIRE {id}"))
            .collect();
        if cold.is_empty() {
            return None;
        }
        return Some(GroundVolleyPlan {
            included: cold.len(),
            commands: cold,
            total_ready,
            trimmed_for_heat: true,
        });
    }
    if !t.volley_would_overheat {
        return Some(GroundVolleyPlan {
            commands: vec!["FIRE ALL".to_string()],
            included: total_ready,
            total_ready,
            trimmed_for_heat: false,
        });
    }
    // Sort by highest hit chance, then lowest heat cost.
    ready.sort_by(|a, b| b.1.cmp(&a.1).then_with(|| a.2.cmp(&b.2)));
    // B-40: reaching exactly `max` (using full `headroom`) does NOT overheat.
    let safe_budget = t.headroom;
    let mut used = 0i64;
    let mut cmds = Vec::new();
    for (id, _, heat) in ready {
        if heat == 0 || used.saturating_add(heat) <= safe_budget {
            used = used.saturating_add(heat);
            cmds.push(format!("FIRE {id}"));
        }
    }
    if cmds.is_empty() {
        return None;
    }
    Some(GroundVolleyPlan {
        included: cmds.len(),
        commands: cmds,
        total_ready,
        trimmed_for_heat: true,
    })
}

/// Pick the best ready loaded weapon ID against the locked target (highest `percent`).
#[must_use]
pub fn pick_best_ground_weapon_id(frame: &Value) -> Option<String> {
    if is_ground_fire_blocked_at_lock(frame) {
        return None;
    }
    frame
        .get("weapons")
        .and_then(Value::as_array)?
        .iter()
        .filter(|w| weapon_has_ammo(w))
        .filter_map(|w| {
            let id = w.get("id").and_then(Value::as_str)?;
            let ready = w.get("ready").and_then(Value::as_bool) == Some(true);
            let pct = w.get("percent").and_then(Value::as_i64).unwrap_or(-1);
            Some((id, ready, pct))
        })
        .max_by(|a, b| a.1.cmp(&b.1).then_with(|| a.2.cmp(&b.2)))
        .map(|(id, _, _)| id.to_string())
}

// ---------------------------------------------------------------------------
// Critical Ground Combat Alerts (Waves AL, BD, BE, BW, HC, LH, LQ)
// ---------------------------------------------------------------------------

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum AlertSeverity {
    Critical,
    Warn,
    Info,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct GroundAlert {
    pub severity: AlertSeverity,
    pub label: String,
    pub action_label: Option<String>,
    pub action_commands: Vec<String>,
}

/// Evaluate prioritized critical alerts for a seated `arena.cockpit` frame.
/// Wave LH guard: short-circuits to empty `Vec` when wrecked (caller shows
/// Wreck Debrief instead of live alerts).
/// Wave LQ guard: suppresses Vent action when already idle, suppresses Full Stop
/// when already stopped, omits `FIRE HOLD` on unarmed hulls.
#[must_use]
pub fn evaluate_ground_alerts(frame: &Value) -> Vec<GroundAlert> {
    if is_ground_wrecked(frame) {
        return Vec::new();
    }
    let mut alerts = Vec::new();
    let armed = is_ground_armed(frame);
    let all_dry = is_ground_all_dry(frame);
    let power_not_online = is_ground_power_not_online(frame);
    let speed_kph = frame
        .get("speed_kph")
        .and_then(Value::as_f64)
        .unwrap_or(0.0);
    let stopped = speed_kph.abs() < 0.5;
    let immobile = is_ground_immobile(frame);
    let weapons_free = is_ground_weapons_free(frame);

    // 1. Reactor Cold / Starting
    if is_ground_reactor_cold(frame) {
        alerts.push(GroundAlert {
            severity: AlertSeverity::Critical,
            label: "Reactor Cold".to_string(),
            action_label: Some("Startup [z]".to_string()),
            action_commands: vec!["STARTUP".to_string()],
        });
    } else if power_not_online {
        alerts.push(GroundAlert {
            severity: AlertSeverity::Warn,
            label: "Reactor Starting".to_string(),
            action_label: None,
            action_commands: Vec::new(),
        });
    }

    // 2. Thermal Overload / Heat Critical
    if let Some(t) = evaluate_thermal_telemetry(frame)
        && (t.overheated || t.pct >= 85)
    {
        let vent_already_idle =
            (!weapons_free || !armed) && (stopped || immobile || power_not_online);
        let (act_lbl, act_cmds) = if vent_already_idle {
            (None, Vec::new())
        } else if armed && weapons_free {
            let mut cmds = vec!["FIRE HOLD".to_string()];
            if !stopped && !immobile && !power_not_online {
                cmds.push("SPEED 0".to_string());
            }
            (Some("Vent [f/x]".to_string()), cmds)
        } else {
            (
                Some("Vent Stop [x]".to_string()),
                vec!["SPEED 0".to_string()],
            )
        };
        alerts.push(GroundAlert {
            severity: if t.overheated {
                AlertSeverity::Critical
            } else {
                AlertSeverity::Warn
            },
            label: if t.overheated {
                format!("Overheated {}%", t.pct)
            } else {
                format!("Heat Critical {}%", t.pct)
            },
            action_label: act_lbl,
            action_commands: act_cmds,
        });
    }

    // 3. Hull Critical (<35%)
    if let Some(hull) = compute_own_hull_integrity_pct(frame)
        && hull < 35
    {
        alerts.push(GroundAlert {
            severity: AlertSeverity::Critical,
            label: format!("Hull Critical {hull}%"),
            action_label: None,
            action_commands: Vec::new(),
        });
    }

    // 4. Immobilized / Path Blocked
    if immobile {
        alerts.push(GroundAlert {
            severity: AlertSeverity::Critical,
            label: "Drive Immobilized".to_string(),
            action_label: None,
            action_commands: Vec::new(),
        });
    } else if is_ground_blocked(frame) && !power_not_online {
        let stop_already_idle = stopped;
        alerts.push(GroundAlert {
            severity: AlertSeverity::Warn,
            label: "Path Blocked".to_string(),
            action_label: (!stop_already_idle).then(|| "All Stop [x]".to_string()),
            action_commands: if stop_already_idle {
                Vec::new()
            } else {
                vec!["SPEED 0".to_string()]
            },
        });
    }

    // 5. Sensors Jammed (EW receiver degraded < 85%)
    if let Some(reach) = frame
        .pointer("/receiver/reach_percent")
        .and_then(Value::as_i64)
        && reach < 85
    {
        alerts.push(GroundAlert {
            severity: AlertSeverity::Warn,
            label: format!("Sensors Jammed {reach}%"),
            action_label: None,
            action_commands: Vec::new(),
        });
    }

    // 6. Non-Threat Lock (Wreck / Friendly / Neutral)
    if let Some(reason) = locked_non_threat_reason(frame) {
        let label = match reason {
            NonThreatReason::Wreck => "Target Wrecked",
            NonThreatReason::Friendly => "Friendly Locked",
            NonThreatReason::Neutral => "Neutral Locked",
        };
        let next = pick_next_hostile_designator(frame, None, 1);
        alerts.push(GroundAlert {
            severity: AlertSeverity::Warn,
            label: label.to_string(),
            action_label: next.as_ref().map(|d| format!("Lock {d} [Tab]")),
            action_commands: next.map(|d| vec![format!("LOCK {d}")]).unwrap_or_default(),
        });
    } else if let Some(lock) = locked_contact(frame) {
        // 7. Stale target plot (>= 10s)
        let age_s = lock.get("age_s").and_then(Value::as_f64).unwrap_or(0.0);
        if age_s >= 10.0
            && let Some(des) = lock.get("designator").and_then(Value::as_str)
        {
            alerts.push(GroundAlert {
                severity: AlertSeverity::Info,
                label: format!("Stale Plot {des} ({:.0}s)", age_s),
                action_label: Some("Scan [n]".to_string()),
                action_commands: vec![format!("SCAN {des}")],
            });
        }
    }

    // 8. Hold Fire Active (suppressed when unarmed/all-dry/cold)
    if !weapons_free && armed && !all_dry && !power_not_online {
        alerts.push(GroundAlert {
            severity: AlertSeverity::Info,
            label: "Hold Fire Active".to_string(),
            action_label: Some("Weapons Free [f]".to_string()),
            action_commands: vec!["FIRE FREE".to_string()],
        });
    }

    // 9. Ammo Dry / Low Ammo
    if armed {
        if all_dry {
            alerts.push(GroundAlert {
                severity: AlertSeverity::Critical,
                label: "Ordnance Dry".to_string(),
                action_label: None,
                action_commands: Vec::new(),
            });
        } else if let Some(weapons) = frame.get("weapons").and_then(Value::as_array) {
            let finite: Vec<(i64, i64)> = weapons
                .iter()
                .filter_map(|w| {
                    let max = w.get("rounds_max").and_then(Value::as_i64)?;
                    (max > 0).then(|| (w.get("rounds").and_then(Value::as_i64).unwrap_or(0), max))
                })
                .collect();
            if !finite.is_empty() {
                let sum_r: i64 = finite.iter().map(|(r, _)| *r).sum();
                let sum_m: i64 = finite.iter().map(|(_, m)| *m).sum();
                if sum_m > 0 && sum_r * 100 <= sum_m * 20 {
                    alerts.push(GroundAlert {
                        severity: AlertSeverity::Warn,
                        label: format!("Low Ammo {sum_r}/{sum_m}"),
                        action_label: None,
                        action_commands: Vec::new(),
                    });
                }
            }
        }
    }

    alerts
}

// ---------------------------------------------------------------------------
// Locked Target Dossier & Tactical Advisories
// ---------------------------------------------------------------------------

#[derive(Clone, Debug, PartialEq)]
pub struct LockedTargetDossier {
    pub designator: String,
    pub class_name: String,
    pub relation: GroundRelation,
    pub range_m: f64,
    pub band: String,
    pub bearing_deg: f64,
    pub clock: String,
    pub arc: &'static str,
    pub aspect: String,
    pub moving: bool,
    pub reads_dead: bool,
    pub age_s: f64,
    pub stale_plot: bool,
    pub hit_percent: Option<i64>,
    pub best_weapon_id: Option<String>,
    pub fatal_sections: Vec<String>,
    pub kill_shot: bool,
}

#[must_use]
pub fn evaluate_locked_dossier(frame: &Value) -> Option<LockedTargetDossier> {
    let c = locked_contact(frame)?;
    let designator = c.get("designator").and_then(Value::as_str)?.to_string();
    let class_name = c
        .get("class")
        .and_then(Value::as_str)
        .unwrap_or("unknown")
        .to_string();
    let relation = contact_relation(c);
    let reads_dead = contact_reads_dead(c);
    let non_threat =
        reads_dead || matches!(relation, GroundRelation::Friendly | GroundRelation::Neutral);
    let range_m = c.get("range_m").and_then(Value::as_f64).unwrap_or(0.0);
    let band = c
        .get("band")
        .and_then(Value::as_str)
        .unwrap_or("")
        .to_string();
    let bearing_deg = c.get("bearing_deg").and_then(Value::as_f64).unwrap_or(0.0);
    let relative_deg = c.get("relative_deg").and_then(Value::as_f64).unwrap_or(0.0);
    let aspect = c
        .get("aspect")
        .and_then(Value::as_str)
        .unwrap_or("")
        .to_string();
    let moving = c.get("moving").and_then(Value::as_bool) == Some(true);
    let age_s = c.get("age_s").and_then(Value::as_f64).unwrap_or(0.0);
    let fatal_vocab: Vec<String> = c
        .get("fatal")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter_map(Value::as_str)
        .map(|s| s.trim().to_ascii_lowercase())
        .filter(|s| !s.is_empty())
        .collect();
    // B-109: collect ONLY fatal sections that actually read `"red"` or `"destroyed"` in the
    // contact's `condition` scan reading (`scan_tables[condition.table]` + `condition.bands`),
    // matching `web/src/lib/tacsim/groundCombatTactics.ts:820-829`.
    let mut fatal_sections: Vec<String> = Vec::new();
    if !fatal_vocab.is_empty() {
        if let Some(cond) = c.get("condition").filter(|v| v.is_object())
            && let Some(table_idx) = cond.get("table").and_then(Value::as_u64)
            && let Some(bands) = cond.get("bands").and_then(Value::as_str)
            && let Some(table) = frame
                .get("scan_tables")
                .and_then(Value::as_array)
                .and_then(|ts| ts.get(table_idx as usize))
                .and_then(Value::as_array)
        {
            for (word_val, letter) in table.iter().zip(bands.chars()) {
                if !matches!(letter, 'r' | 'R' | 'x' | 'X') {
                    continue;
                }
                if let Some(word) = word_val.as_str()
                    && fatal_vocab
                        .iter()
                        .any(|f| f == &word.trim().to_ascii_lowercase())
                {
                    fatal_sections.push(word.to_string());
                }
            }
        } else if let Some(secs) = c.get("sections").and_then(Value::as_array) {
            for s in secs {
                let band = s
                    .get("band")
                    .or_else(|| s.get("condition"))
                    .and_then(Value::as_str)
                    .unwrap_or("");
                if !matches!(
                    band.to_ascii_lowercase().as_str(),
                    "red" | "critical" | "destroyed"
                ) {
                    continue;
                }
                if let Some(word) = s
                    .get("word")
                    .or_else(|| s.get("id"))
                    .and_then(Value::as_str)
                    && fatal_vocab
                        .iter()
                        .any(|f| f == &word.trim().to_ascii_lowercase())
                {
                    fatal_sections.push(word.to_string());
                }
            }
        }
    }
    let armed_loaded = is_ground_armed(frame) && !is_ground_all_dry(frame);
    let hit_percent = if non_threat || !armed_loaded || is_ground_wrecked(frame) {
        None
    } else {
        frame.get("lock_percent").and_then(Value::as_i64)
    };
    let best_weapon_id = if non_threat {
        None
    } else {
        pick_best_ground_weapon_id(frame)
    };
    let kill_shot = !non_threat && armed_loaded && !fatal_sections.is_empty();
    Some(LockedTargetDossier {
        designator,
        class_name,
        relation,
        range_m,
        band,
        bearing_deg,
        clock: format_clock_position(relative_deg),
        arc: format_relative_arc(relative_deg),
        aspect,
        moving,
        reads_dead,
        age_s,
        stale_plot: age_s >= 8.0,
        hit_percent,
        best_weapon_id,
        fatal_sections,
        kill_shot,
    })
}

/// Format compact `ship_sim` onboard drill / PAR / ghost / transit badge for pixel HUDs.
#[must_use]
pub fn format_ship_sim_banner(frame: &Value) -> Option<String> {
    let sim = frame.get("ship_sim").filter(|v| v.is_object())?;
    let mut parts = Vec::new();
    if let Some(title) = sim
        .get("drill_title")
        .and_then(Value::as_str)
        .filter(|s| !s.is_empty())
    {
        parts.push(format!("Drill: {title}"));
    } else if let Some(hull) = sim
        .get("hull_name")
        .and_then(Value::as_str)
        .filter(|s| !s.is_empty())
    {
        parts.push(format!("Sim Bay: {hull}"));
    }
    if let Some(target_s) = sim.get("target_s").and_then(Value::as_f64)
        && target_s > 0.0
    {
        parts.push(format!("Par {target_s:.0}s"));
    }
    if let Some(best) = sim.get("my_best_score").and_then(Value::as_i64) {
        let medal = sim
            .get("my_best_medal")
            .and_then(Value::as_str)
            .unwrap_or("");
        if medal.is_empty() {
            parts.push(format!("PB {best}"));
        } else {
            parts.push(format!("PB {best} ({medal})"));
        }
    }
    if let Some(leader) = sim
        .get("leader_pilot")
        .and_then(Value::as_str)
        .filter(|s| !s.is_empty())
        && let Some(score) = sim.get("leader_score").and_then(Value::as_i64)
    {
        parts.push(format!("#1 {leader} {score}"));
    }
    if let Some(dest) = sim
        .get("voyage_dest")
        .and_then(Value::as_str)
        .filter(|s| !s.is_empty())
    {
        let pct = sim.get("voyage_pct").and_then(Value::as_i64).unwrap_or(0);
        let lag = sim
            .get("relay_delay_s")
            .and_then(Value::as_u64)
            .unwrap_or(0);
        if lag > 0 {
            parts.push(format!("Transit -> {dest} {pct}% (~{lag}s lag)"));
        } else {
            parts.push(format!("Transit -> {dest} {pct}%"));
        }
    }
    if parts.is_empty() {
        None
    } else {
        Some(parts.join(" · "))
    }
}

/// Format a clipboard-ready Post-Combat Wreck Debrief summary (Wave AP / CK).
#[must_use]
pub fn format_ground_wreck_debrief(frame: &Value) -> String {
    let cs = frame
        .get("callsign")
        .and_then(Value::as_str)
        .unwrap_or("Unit");
    let match_id = frame.get("match").and_then(Value::as_i64).unwrap_or(0);
    let t_s = frame.get("t_ms").and_then(Value::as_i64).unwrap_or(0) / 1000;
    let mode = frame
        .get("mode")
        .and_then(Value::as_str)
        .unwrap_or("skirmish");
    let live_foes = list_live_hostiles(frame).len();
    let lost_secs: Vec<&str> = frame
        .get("sections")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter(|s| {
            s.get("condition")
                .and_then(Value::as_str)
                .is_some_and(|c| c.eq_ignore_ascii_case("destroyed"))
        })
        .filter_map(|s| s.get("id").and_then(Value::as_str))
        .collect();
    let lost_str = if lost_secs.is_empty() {
        "none".to_string()
    } else {
        lost_secs.join(", ")
    };
    format!(
        "Match #{match_id} ({mode}) · {cs} Hull Wrecked at {t_s}s · Lost sections: {lost_str} · Hostiles remaining: {live_foes}"
    )
}

/// Whether this hull actually carries an ECM pod (`ecm: "on" | "off"`, not `null`, B-145).
#[must_use]
pub fn has_ground_ecm_pod(frame: &Value) -> bool {
    matches!(
        frame
            .get("ecm")
            .and_then(Value::as_str)
            .map(str::to_ascii_lowercase)
            .as_deref(),
        Some("on" | "off")
    )
}

/// Build stance preset commands (`"ambush"` or `"assault"`), respecting Wave LO/LB + B-145 guards.
#[must_use]
pub fn build_ground_stance_commands(frame: &Value, stance: &str) -> Vec<String> {
    if is_ground_wrecked(frame) {
        return Vec::new();
    }
    match stance {
        "ambush" => {
            let mut cmds = Vec::new();
            if !is_ground_power_not_online(frame) && has_ground_ecm_pod(frame) {
                cmds.push("EMCON off".to_string());
            }
            if is_ground_armed(frame) && is_ground_weapons_free(frame) {
                cmds.push("FIRE HOLD".to_string());
            }
            if !is_ground_motion_blocked(frame) {
                cmds.push("SPEED 0".to_string());
            }
            cmds
        }
        "assault" => {
            if is_ground_power_not_online(frame) {
                return Vec::new();
            }
            let mut cmds = Vec::new();
            if has_ground_ecm_pod(frame) {
                cmds.push("EMCON on".to_string());
            }
            if is_ground_armed(frame) && !is_ground_all_dry(frame) && !is_ground_weapons_free(frame)
            {
                cmds.push("FIRE FREE".to_string());
            }
            cmds
        }
        _ => Vec::new(),
    }
}

/// The Evade Break: the heading to reverse to (degrees) and the top speed (kph), or `None` for a
/// wreck, a cold hull or an immobile one.
#[must_use]
pub fn evade_break(frame: &Value) -> Option<(i64, i64)> {
    if is_ground_motion_blocked(frame) {
        return None;
    }
    let hdg = frame
        .get("heading_deg")
        .and_then(Value::as_f64)
        .unwrap_or(0.0);
    let rev_hdg = ((hdg + 180.0).rem_euclid(360.0)).round() as i64;
    let max_kph = frame
        .get("max_speed_kph")
        .and_then(Value::as_f64)
        .unwrap_or(40.0)
        .round() as i64;
    Some((rev_hdg, max_kph))
}

/// The [`evade_break`] as the lines a pilot would type.
#[must_use]
pub fn build_evade_break_commands(frame: &Value) -> Vec<String> {
    evade_break(frame).map_or_else(Vec::new, |(deg, kph)| {
        vec![format!("HEADING {deg}"), format!("SPEED {kph}")]
    })
}

/// Summarize sensor force tally (`hostiles` live, `friendlies` live, `wrecks`).
#[must_use]
pub fn summarize_force_balance(frame: &Value) -> (usize, usize, usize) {
    let mut foes = 0usize;
    let mut allies = 0usize;
    let mut wrecks = 0usize;
    for c in frame
        .get("contacts")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
    {
        if contact_reads_dead(c) {
            wrecks += 1;
        } else {
            match contact_relation(c) {
                GroundRelation::Friendly => allies += 1,
                GroundRelation::Hostile | GroundRelation::Unknown => foes += 1,
                GroundRelation::Neutral => {}
            }
        }
    }
    (foes, allies, wrecks)
}

// ---------------------------------------------------------------------------
// Simulator Lobby Helpers (Waves AE, AK, HZ, JM, KG)
// ---------------------------------------------------------------------------

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct SimChassisDossier {
    pub id: &'static str,
    pub title: &'static str,
    pub armor: &'static str,
    pub weapons: &'static str,
    pub optics: &'static str,
    pub role: &'static str,
}

pub const SIM_CHASSIS_DOSSIERS: &[SimChassisDossier] = &[
    SimChassisDossier {
        id: "line_tank",
        title: "Line Tank",
        armor: "Front 400 / Turret 350",
        weapons: "105mm Cannon + Coax MG",
        optics: "Visual Mk1",
        role: "Balanced armored line brawler",
    },
    SimChassisDossier {
        id: "line_tank_laser",
        title: "Laser Tank",
        armor: "Front 400 / Turret 350",
        weapons: "105mm Cannon + Mk1 Laser + Coax MG",
        optics: "Visual Mk1",
        role: "Thermal-managed energy/ballistic hunter",
    },
    SimChassisDossier {
        id: "heavy_mk1",
        title: "Heavy Mk1",
        armor: "Front 700 / Turret 550",
        weapons: "105mm Cannon + LRM + Coax MG",
        optics: "Visual Mk1",
        role: "Heavy breakthrough juggernaut",
    },
    SimChassisDossier {
        id: "biped_mk1",
        title: "Biped Mk1",
        armor: "Torso 450 / Legs 260",
        weapons: "Arm 105mm Cannon + Coax MG",
        optics: "Visual Mk1",
        role: "Agile all-terrain combat walker",
    },
    SimChassisDossier {
        id: "biped_mk2",
        title: "Biped Mk2",
        armor: "Torso 520 / Legs 300",
        weapons: "105mm Cannon + Mk1 Laser + Coax MG",
        optics: "Thermal Mk1",
        role: "Heavy thermal-optics assault mech",
    },
    SimChassisDossier {
        id: "scout_mk1",
        title: "Scout Mk1",
        armor: "Front 200 / Turret 150",
        weapons: "30mm Autocannon + Coax MG",
        optics: "Visual Mk1",
        role: "High-speed flanker & recon car",
    },
];

pub const SIM_AI_CLASS_TIERS: &[(&str, &str)] = &[
    ("0", "Class 0"),
    ("I", "Class I"),
    ("II", "Class II"),
    ("III", "Class III"),
];

pub const SIM_DOCTRINE_PROFILES: &[&str] = &[
    "Line",
    "Hunter",
    "Sniper",
    "Skirmisher",
    "Sentry",
    "Rearguard",
];

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SimHistoryReplayEntry {
    pub match_id: i64,
    pub badge: &'static str,
}

/// Whether `line` opens a fresh `SIM HISTORY` answer: the header over its rows, or the
/// sentence that there are none (`tacsim::match_::record::history_lines`).
#[must_use]
pub fn is_sim_history_header(line: &str) -> bool {
    let line = line.trim();
    line == "The center's last match:"
        || (line.starts_with("The center's last ") && line.ends_with(" matches, newest first:"))
        || line == "The center has no finished match on record."
}

/// Parse `SIM HISTORY` lines (`#42  red wins [hold]  3m12s  4 v 4`) into replay entries.
#[must_use]
pub fn parse_sim_history_lines(text: &str) -> Vec<SimHistoryReplayEntry> {
    let mut out = Vec::new();
    let mut seen = std::collections::HashSet::new();
    for raw in text.lines() {
        let trimmed = raw.trim();
        let Some(rest) = trimmed.strip_prefix('#') else {
            continue;
        };
        let mut parts = rest.split_whitespace();
        let Some(id_str) = parts.next() else {
            continue;
        };
        let Ok(match_id) = id_str.parse::<i64>() else {
            continue;
        };
        if match_id <= 0 || !seen.insert(match_id) {
            continue;
        }
        let low = rest.to_ascii_lowercase();
        let looks_history = low.contains(" v ")
            || low.contains("wins")
            || low.contains("draw")
            || low.contains("aborted")
            || low.contains("void");
        if !looks_history {
            continue;
        }
        let badge = if low.contains("[hold]") {
            "Hold"
        } else {
            // The winner leads the row; the reason in brackets names the other side too.
            match parts.next().map(str::to_ascii_lowercase).as_deref() {
                Some("red") => "Red",
                Some("blue") => "Blue",
                _ => "Match",
            }
        };
        out.push(SimHistoryReplayEntry { match_id, badge });
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn wrecked_unit_short_circuits_alerts_fire_motion_and_stance() {
        let frame = json!({
            "wreck": true,
            "power": "off",
            "heat": { "heat": 95, "max": 100, "overheated": true },
            "weapons_free": false,
            "weapons": [{ "id": "main", "ready": true, "rounds": 10, "rounds_max": 20, "heat_per_shot": 20 }],
            "contacts": [{ "designator": "AA", "relation": "hostile", "range_m": 400 }]
        });
        assert!(evaluate_ground_alerts(&frame).is_empty());
        assert!(is_ground_fire_blocked_at_lock(&frame));
        assert!(is_ground_motion_blocked(&frame));
        assert!(evaluate_ground_volley_plan(&frame).is_none());
        assert!(build_ground_stance_commands(&frame, "ambush").is_empty());
        assert!(build_evade_break_commands(&frame).is_empty());
        assert_eq!(compute_own_hull_integrity_pct(&frame), Some(0));
    }

    #[test]
    fn non_threat_iff_lock_blocks_fire_and_raises_next_hostile_alert() {
        let frame = json!({
            "power": "online",
            "weapons_free": true,
            "lock_designator": "FR",
            "lock_percent": 90,
            "weapons": [{ "id": "main", "ready": true, "rounds": 8, "rounds_max": 10, "percent": 90, "heat_per_shot": 10 }],
            "contacts": [
                { "designator": "FR", "relation": "friendly", "range_m": 150 },
                { "designator": "EN", "relation": "hostile", "range_m": 320, "odds": [{ "weapon": "main", "percent": 75 }] }
            ]
        });
        assert_eq!(
            locked_non_threat_reason(&frame),
            Some(NonThreatReason::Friendly)
        );
        assert!(is_ground_fire_blocked_at_lock(&frame));
        // Q-53-14: a volley is planned all the same; the keys ask again before they send it.
        assert_eq!(
            evaluate_ground_volley_plan(&frame).map(|p| p.commands),
            Some(vec!["FIRE ALL".to_string()])
        );
        let dossier = evaluate_locked_dossier(&frame).unwrap();
        assert_eq!(dossier.hit_percent, None);
        assert!(dossier.best_weapon_id.is_none());
        let alerts = evaluate_ground_alerts(&frame);
        assert!(
            alerts
                .iter()
                .any(|a| a.label == "Friendly Locked" && a.action_commands == vec!["LOCK EN"])
        );
    }

    #[test]
    fn safe_volley_trims_weapons_to_avoid_overheat_and_unarmed_suppresses_hold_fire() {
        let hot = json!({
            "power": "online",
            "weapons_free": true,
            "heat": { "heat": 75, "max": 100, "overheated": false },
            "weapons": [
                { "id": "laser", "ready": true, "rounds": 0, "rounds_max": 0, "percent": 85, "heat_per_shot": 20 },
                { "id": "cannon", "ready": true, "rounds": 5, "rounds_max": 10, "percent": 60, "heat_per_shot": 15 },
                { "id": "mg", "ready": true, "rounds": 100, "rounds_max": 200, "percent": 70, "heat_per_shot": 0 }
            ]
        });
        let plan = evaluate_ground_volley_plan(&hot).unwrap();
        assert!(plan.trimmed_for_heat);
        assert_eq!(plan.commands, vec!["FIRE laser", "FIRE mg"]);

        let unarmed = json!({
            "power": "online",
            "weapons_free": false,
            "armed": false,
            "weapons": [],
            "heat": { "heat": 90, "max": 100, "overheated": false },
            "speed_kph": 20.0
        });
        let alerts = evaluate_ground_alerts(&unarmed);
        assert!(!alerts.iter().any(|a| a.label == "Hold Fire Active"));
        let heat_alert = alerts
            .iter()
            .find(|a| a.label.contains("Heat Critical"))
            .unwrap();
        assert_eq!(heat_alert.action_commands, vec!["SPEED 0"]);
    }

    #[test]
    fn parses_sim_history_and_formats_clock_and_ship_sim_banner() {
        assert_eq!(format_clock_position(0.0), "12h");
        assert_eq!(format_clock_position(90.0), "3h");
        assert_eq!(format_clock_position(-90.0), "9h");
        assert_eq!(format_clock_position(180.0), "6h");

        let history = "#42 red wins [hold] 3m12s 4 v 4\n#41 blue wins 2m05s 2 v 2";
        let rows = parse_sim_history_lines(history);
        assert_eq!(rows.len(), 2);
        assert_eq!(rows[0].match_id, 42);
        assert_eq!(rows[0].badge, "Hold");
        let blue = parse_sim_history_lines("  #12  blue won (red eliminated)  4 m 32 s  2 v 2");
        assert_eq!(blue[0].badge, "Blue");

        let frame = json!({
            "ship_sim": {
                "drill_title": "Gunnery",
                "target_s": 90.0,
                "my_best_score": 840,
                "my_best_medal": "Gold",
                "leader_pilot": "Vex",
                "leader_score": 910,
                "voyage_dest": "Stickney",
                "voyage_pct": 64,
                "relay_delay_s": 42
            }
        });
        let banner = format_ship_sim_banner(&frame).unwrap();
        assert!(banner.contains("Gunnery"));
        assert!(banner.contains("Par 90s"));
        assert!(banner.contains("PB 840 (Gold)"));
        assert!(banner.contains("#1 Vex 910"));
        assert!(banner.contains("Stickney 64% (~42s lag)"));
    }

    #[test]
    fn b40_b109_b145_exact_heat_red_fatal_kill_shot_and_null_ecm() {
        // B-40: hitting exact `max` (60 + 40 == 100) does NOT overheat; 60 + 41 > 100 DOES
        let exact = json!({
            "power": "online",
            "heat": { "heat": 60, "max": 100, "overheated": false },
            "weapons": [{ "id": "ac", "ready": true, "heat_per_shot": 40, "percent": 75 }]
        });
        let t_exact = evaluate_thermal_telemetry(&exact).expect("thermal");
        assert!(!t_exact.volley_would_overheat);

        let over = json!({
            "power": "online",
            "heat": { "heat": 60, "max": 100, "overheated": false },
            "weapons": [{ "id": "ac", "ready": true, "heat_per_shot": 41, "percent": 75 }]
        });
        let t_over = evaluate_thermal_telemetry(&over).expect("thermal");
        assert!(t_over.volley_would_overheat);

        // B-109: green fatal section must NOT trigger kill_shot; red fatal section MUST
        let base_green = json!({
            "power": "online",
            "ecm": null,
            "lock_designator": "FOE-1",
            "lock_percent": 80,
            "scan_tables": [["hull", "drive", "turret"]],
            "weapons": [{ "id": "ac", "ready": true, "percent": 80 }],
            "contacts": [{
                "designator": "FOE-1",
                "relation": "hostile",
                "range_m": 400.0,
                "fatal": ["hull"],
                "condition": { "table": 0, "bands": "ggg" }
            }]
        });
        let d_green = evaluate_locked_dossier(&base_green).expect("dossier");
        assert!(!d_green.kill_shot);
        assert!(d_green.fatal_sections.is_empty());

        let base_red = json!({
            "power": "online",
            "ecm": null,
            "lock_designator": "FOE-1",
            "lock_percent": 80,
            "scan_tables": [["hull", "drive", "turret"]],
            "weapons": [{ "id": "ac", "ready": true, "percent": 80 }],
            "contacts": [{
                "designator": "FOE-1",
                "relation": "hostile",
                "range_m": 400.0,
                "fatal": ["hull"],
                "condition": { "table": 0, "bands": "rgg" }
            }]
        });
        let d_red = evaluate_locked_dossier(&base_red).expect("dossier");
        assert!(d_red.kill_shot);
        assert_eq!(d_red.fatal_sections, vec!["hull"]);

        // B-145: null ECM means no pod -> stance presets emit NO EMCON command
        assert!(!has_ground_ecm_pod(&base_green));
        let ambush = build_ground_stance_commands(&base_green, "ambush");
        assert!(!ambush.iter().any(|c| c.contains("EMCON")));
        let assault = build_ground_stance_commands(&base_green, "assault");
        assert!(!assault.iter().any(|c| c.contains("EMCON")));
    }
}
