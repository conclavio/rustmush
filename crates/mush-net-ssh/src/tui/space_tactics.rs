//! Waves Z–LR Space Combat fire-control, orbital radar/contact overview,
//! torpedo defense, asteroid mining collar, derelict salvage/tow, engagement
//! log, and 6-DOF docking telemetry + safety guards for the SSH Kitty/TUI client.

use std::collections::VecDeque;

use serde_json::Value;

// ---------------------------------------------------------------------------
// Decoded space.cockpit & space.holotank models
// ---------------------------------------------------------------------------

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SpacePdcMode {
    Auto,
    Manual,
    Off,
    Offense,
}

impl SpacePdcMode {
    #[must_use]
    pub fn parse(raw: &str) -> Option<Self> {
        match raw.trim().to_ascii_uppercase().as_str() {
            "AUTO" | "AUTOMATIC" => Some(Self::Auto),
            "MAN" | "MANUAL" | "POINT" => Some(Self::Manual),
            "OFF" | "DISABLED" => Some(Self::Off),
            "OFFENSE" | "OFFENSIVE" => Some(Self::Offense),
            _ => None,
        }
    }

    #[must_use]
    pub const fn label(self) -> &'static str {
        match self {
            Self::Auto => "Auto",
            Self::Manual => "Manual",
            Self::Off => "Off",
            Self::Offense => "Offense",
        }
    }

    /// Wave LN / LM: any PDC mode other than `Auto` needs an explicit warning
    /// when hostile torpedoes are inbound.
    #[must_use]
    pub const fn needs_torpedo_warning(self) -> bool {
        !matches!(self, Self::Auto)
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SpaceMountRow {
    pub id: String,
    pub family: String, // "laser" | "tubes" | "spinal" | "point_defence"
    pub state: String,  // "ready" | "cycling" | "empty" | "too_hot" | "past_reach" | "down"
    pub ready_in_ms: i64,
    pub mode: Option<String>, // "offense" | "defense"
    pub rounds: Option<i64>,
    pub rounds_max: Option<i64>,
    pub damage: Option<i64>,
}

impl SpaceMountRow {
    /// Wave GR / HB / GX: zero-round mounts are treated as dry/empty even if the
    /// raw state field did not flip yet.
    #[must_use]
    pub fn is_dry(&self) -> bool {
        self.state == "empty" || self.rounds.is_some_and(|r| r <= 0)
    }

    #[must_use]
    pub fn is_down(&self) -> bool {
        self.state == "down"
    }

    #[must_use]
    pub fn is_ready_usable(&self) -> bool {
        self.state == "ready" && !self.is_dry() && !self.is_down()
    }

    #[must_use]
    pub fn is_offensive_ready(&self) -> bool {
        if !self.is_ready_usable() {
            return false;
        }
        if self.family == "point_defence" {
            return false;
        }
        if self.family == "laser"
            && self.mode.as_deref().is_some_and(|m| {
                m.eq_ignore_ascii_case("defense") || m.eq_ignore_ascii_case("defence")
            })
        {
            return false;
        }
        true
    }
}

#[derive(Clone, Debug, PartialEq)]
pub struct SpaceHeldLock {
    pub id: String,
    pub label: String,
    pub range_m: f64,
    pub facet: String,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SpaceMiningState {
    pub matched_rock: Option<String>,
    pub approaching_rock: Option<String>,
    pub active_drones: i64,
    pub laser_rock: Option<String>,
    /// Mining bloom, 0 to 1000. It is not hull heat (B-215).
    pub bloom_permille: Option<i64>,
}

#[derive(Clone, Debug, Default, PartialEq)]
pub struct OrbitalContact {
    pub id: String,
    pub label: String,
    pub kind: String,     // "ship" | "derelict" | "torpedo" | "rock"
    pub relation: String, // "hostile" | "friendly" | "ally" | "neutral" | "unknown"
    pub locked: bool,
    pub burning: bool,
    pub range_km: f64,
    pub bearing_deg: f64,
    pub pitch_deg: f64,
    pub closing_mps: f64,
    pub dz_km: f64,
    pub burn_g: f64,
    pub tti_s: Option<f64>,
}

impl OrbitalContact {
    #[must_use]
    pub fn is_derelict(&self) -> bool {
        self.kind.eq_ignore_ascii_case("derelict")
    }

    #[must_use]
    pub fn is_rock(&self) -> bool {
        self.kind.eq_ignore_ascii_case("rock")
    }

    #[must_use]
    pub fn is_torpedo(&self) -> bool {
        self.kind.eq_ignore_ascii_case("torpedo")
    }

    #[must_use]
    pub fn is_friendly(&self) -> bool {
        matches!(
            self.relation.to_ascii_lowercase().as_str(),
            "friendly" | "friend" | "ally" | "own"
        )
    }

    /// True ONLY for contacts explicitly flagged hostile/enemy/foe (B-07).
    #[must_use]
    pub fn is_hostile(&self) -> bool {
        matches!(
            self.relation.to_ascii_lowercase().as_str(),
            "hostile" | "enemy" | "foe"
        )
    }

    /// Wave HL–LR + B-07: derelicts, asteroid rocks, friendlies, neutrals, and
    /// unknown contacts are non-threats and must never be fired on as targets.
    #[must_use]
    pub fn is_non_threat(&self) -> bool {
        self.is_derelict() || self.is_rock() || !self.is_hostile()
    }

    /// What the contact list and the lock line call a contact that is no threat, or `None` for
    /// a hostile one.
    #[must_use]
    pub fn non_threat_word(&self) -> Option<&'static str> {
        if self.is_derelict() {
            Some("Hulk")
        } else if self.is_friendly() {
            Some("Ally")
        } else if self.is_rock() {
            Some("Rock")
        } else if self.is_hostile() {
            None
        } else if self.relation.eq_ignore_ascii_case("neutral") {
            Some("Neutral")
        } else {
            Some("Unknown")
        }
    }

    #[must_use]
    pub fn is_hostile_ship(&self) -> bool {
        !self.is_non_threat() && !self.is_torpedo()
    }
}

/// True when `id` names a cluster asteroid pocket (`A`, `B`, or `C`) accepted by
/// `+helm/match` and `+helm/approach` (B-09 / B-30).
#[must_use]
pub fn is_cluster_pocket_id(id: &str) -> bool {
    matches!(id.trim().to_ascii_uppercase().as_str(), "A" | "B" | "C")
}

/// The steps of the throttle that `w` and `s` go through, in permille.
const THROTTLE_STEPS: [i64; 4] = [0, 350, 700, 1000];

/// The order for one step more or less thrust, or `None` at the end of the scale. More goes ahead,
/// and less keeps the way that she burns. A frame can say 699 for 700, so a step counts from a
/// little beside it.
#[must_use]
pub fn throttle_step_order(at_permille: i64, more: bool) -> Option<String> {
    let step = if more {
        THROTTLE_STEPS
            .iter()
            .find(|&&step| step > at_permille.saturating_add(25))
    } else {
        THROTTLE_STEPS
            .iter()
            .rfind(|&&step| step < at_permille.saturating_sub(25))
    };
    step.map(|&step| {
        let same = if more || step == 0 { "" } else { ",same" };
        format!("+helm/thrust {step}{same}")
    })
}

/// The bridge as `space.cockpit` gives it (doc 53 unit CL.8). No line of text sets any of it.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct SpaceBridge {
    /// `docked`, `passage`, `free_flight`, `cluster`, `bubble` or `adrift`; empty before a frame.
    pub mode: String,
    /// The player's own station; `None` for a person who holds none.
    pub seat: Option<String>,
    pub guidance: Option<String>,
    pub autopilot: Option<String>,
    /// The derelict on the tow line, and the one in the collar, as `#42`.
    pub tow: Option<String>,
    pub clamp: Option<String>,
    /// Whether an approach flies the ship now.
    pub approach_flies: bool,
    /// The ship that hails, customs or an interdictor, by its id among the contacts. `None` when none does, and
    /// when the sensors do not hold it.
    pub hailed_by: Option<String>,
}

impl SpaceBridge {
    fn decode(space: &Value) -> Self {
        let word = |path: &str| {
            space
                .pointer(path)
                .and_then(Value::as_str)
                .map(ToOwned::to_owned)
        };
        Self {
            mode: word("/mode").unwrap_or_default(),
            seat: word("/bridge/seat"),
            guidance: word("/bridge/guidance"),
            autopilot: word("/bridge/autopilot"),
            tow: word("/tow/hull_id"),
            clamp: word("/clamp/hull_id"),
            approach_flies: space["hold"]["flies"] == true,
            hailed_by: if space["picket"]["hailed"] == true {
                word("/picket/by")
            } else if space["interdictor"]["state"] == "hails" {
                word("/interdictor/id")
            } else {
                None
            },
        }
    }

    /// Whether the ship is in an encounter, where guidance steers against the lock (Q-53-15).
    #[must_use]
    pub fn in_encounter(&self) -> bool {
        self.mode == "bubble"
    }

    /// Whether an order steers the ship against her lock. `+helm/thrust 0` ends it, also while she
    /// coasts.
    #[must_use]
    pub fn lock_guided(&self) -> bool {
        self.in_encounter() && matches!(self.guidance.as_deref(), Some("intercept" | "match"))
    }

    /// Whether the pilot has the throttle: in an encounter or in free flight, while nothing steers
    /// her for them.
    #[must_use]
    pub fn flown_by_hand(&self) -> bool {
        matches!(self.mode.as_str(), "bubble" | "free_flight")
            && self.autopilot.is_none()
            && !self.lock_guided()
            && !self.approach_flies
    }

    /// Who the player is on the bridge and what the ship is doing, or `None` before a frame.
    #[must_use]
    pub fn text(&self) -> Option<String> {
        let mode = match self.mode.as_str() {
            "docked" => "Docked",
            "passage" => "Passage",
            "free_flight" => "Free flight",
            "cluster" => "At a cluster",
            "bubble" => "In a bubble",
            "adrift" => "Adrift",
            _ => return None,
        };
        let mut text = format!("Seat:{}", self.seat.as_deref().unwrap_or("none"));
        if let Some(hull) = &self.tow {
            text.push_str(&format!("  Tow:{hull}"));
        } else if let Some(hull) = &self.clamp {
            text.push_str(&format!("  Clamp:{hull}"));
        }
        text.push_str(&format!("  {mode}"));
        if let Some(guidance) = &self.guidance {
            text.push_str(&format!(" ({guidance})"));
        }
        if let Some(to) = &self.autopilot {
            text.push_str(&format!(" to {to}"));
        }
        Some(text)
    }
}

/// What keeps the ship beside a disabled one, in a sentence, or `None`: the wait after an encounter,
/// an approach or a collar. `age_s` is the age of the frame, so the seconds count on between two
/// frames. It says nothing of a voyage that does not wait, since the frame does not say why, and
/// nothing when an older server has no such keys. The web and Unity hold the same rule, and all
/// three read `web/src/lib/fixtures/space/voyage_waits.json` in their tests.
#[must_use]
pub fn voyage_wait_words(space: &Value, age_s: u64) -> Option<String> {
    let age = i64::try_from(age_s).unwrap_or(i64::MAX);
    let left = |told: &Value| told.as_i64().map(|s| s.saturating_sub(age).max(0));
    match left(&space["goes_on_in_s"]) {
        Some(0) => return Some("The voyage goes on in a moment.".to_owned()),
        Some(s) => return Some(format!("The voyage goes on in {s} s.")),
        None => {}
    }
    let hold = space.get("hold").filter(|hold| hold.is_object())?;
    let flies = hold["flies"] == true;
    let time = left(&hold["left_s"]).filter(|s| *s > 0).map(|s| {
        if !flies && space["clamp"].is_object() && !space["tow"].is_object() {
            format!("No tow line yet: the collar lets go in {s} s.")
        } else {
            format!("Approach holds the ship here for {s} s more.")
        }
    });
    let words: Vec<String> = flies
        .then(|| "The ship approaches.".to_owned())
        .into_iter()
        .chain(time)
        .collect();
    (!words.is_empty()).then(|| words.join(" "))
}

#[derive(Clone, Debug, Default, PartialEq)]
pub struct SpaceFireSnapshot {
    pub callsign: String,
    pub mounts: Vec<SpaceMountRow>,
    pub lock_id: Option<String>,
    pub lock: Option<SpaceHeldLock>,
    pub emcon: String,
    pub thrust_permille: i64,
    pub site_id: Option<String>,
    pub mining: Option<SpaceMiningState>,
    pub hull_pct: Option<i64>,
    /// Whether the server says the ship is out of the fight (`disabled`, or the word in
    /// `hull_status`). A ship can be at 43% and disabled, or at 0% and still working.
    pub disabled: Option<bool>,
    pub bridge: SpaceBridge,
    pub heat_permille: Option<i64>,
    /// Every damaged subsystem, in a bubble or out (B-220), with the ms left on its patch: 0
    /// when the patch holds, `None` when no crew is on it.
    pub damaged: Vec<(String, Option<i64>)>,
    pub delta_v_mps: Option<f64>,
    pub pdc_mode: Option<SpacePdcMode>,
    pub yaw_deg: Option<f64>,
    pub pitch_deg: Option<f64>,
    pub roll_deg: Option<f64>,
    pub speed_mps: Option<f64>,
    pub prograde_bearing_deg: Option<f64>,
    pub prograde_pitch_deg: Option<f64>,
}

/// The ship's damage as the feed lists it; a server without the list sends only `crits`.
fn decode_damage(space: &Value) -> Vec<(String, Option<i64>)> {
    let patches = space.get("patches").and_then(Value::as_array);
    space
        .get("damaged_subsystems")
        .or_else(|| space.get("crits"))
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter_map(Value::as_str)
        .map(|slug| {
            let patch = patches
                .into_iter()
                .flatten()
                .find(|p| p.get("subsystem").and_then(Value::as_str) == Some(slug))
                .and_then(|p| p.get("remaining_ms").and_then(Value::as_i64));
            (slug.to_string(), patch)
        })
        .collect()
}

impl SpaceFireSnapshot {
    /// The ship's damage in a few words (`drive, pdc (12s), radiator (patched)`), or `None`.
    #[must_use]
    pub fn damage_text(&self) -> Option<String> {
        let parts: Vec<String> = self
            .damaged
            .iter()
            .map(|(slug, patch)| match patch {
                None => slug.clone(),
                Some(ms) if *ms > 0 => format!("{slug} ({}s)", (ms + 999) / 1000),
                Some(_) => format!("{slug} (patched)"),
            })
            .collect();
        (!parts.is_empty()).then(|| parts.join(", "))
    }

    #[must_use]
    pub fn decode(space: &Value) -> Self {
        let mut snap = Self {
            callsign: space
                .get("callsign")
                .and_then(Value::as_str)
                .unwrap_or("")
                .to_string(),
            emcon: space
                .get("emcon")
                .and_then(Value::as_str)
                .unwrap_or("standard")
                .to_string(),
            thrust_permille: space
                .get("thrust_permille")
                .and_then(Value::as_i64)
                .unwrap_or(0),
            site_id: space
                .get("site_id")
                .and_then(Value::as_str)
                .filter(|s| !s.is_empty())
                .map(ToOwned::to_owned),
            hull_pct: space.get("hull_pct").and_then(Value::as_i64),
            disabled: space.get("disabled").and_then(Value::as_bool).or_else(|| {
                space
                    .get("hull_status")
                    .and_then(Value::as_str)
                    .map(|word| word == "disabled")
            }),
            bridge: SpaceBridge::decode(space),
            heat_permille: space.get("heat_permille").and_then(Value::as_i64),
            damaged: decode_damage(space),
            delta_v_mps: space.get("delta_v_mps").and_then(Value::as_f64),
            pdc_mode: space
                .get("pdc_mode")
                .and_then(Value::as_str)
                .and_then(SpacePdcMode::parse),
            yaw_deg: space.get("yaw_deg").and_then(Value::as_f64),
            pitch_deg: space.get("pitch_deg").and_then(Value::as_f64),
            roll_deg: space.get("roll_deg").and_then(Value::as_f64),
            speed_mps: space.get("speed_mps").and_then(Value::as_f64),
            prograde_bearing_deg: space.get("prograde_bearing_deg").and_then(Value::as_f64),
            prograde_pitch_deg: space.get("prograde_pitch_deg").and_then(Value::as_f64),
            ..Self::default()
        };

        if let Some(fire) = space.get("fire").filter(|v| v.is_object()) {
            snap.lock_id = fire
                .get("lock_id")
                .and_then(Value::as_str)
                .filter(|s| !s.is_empty())
                .map(ToOwned::to_owned);
            if let Some(lock) = fire.get("lock").filter(|v| v.is_object()) {
                let id = lock
                    .get("id")
                    .and_then(Value::as_str)
                    .unwrap_or("")
                    .to_string();
                let label = lock
                    .get("label")
                    .and_then(Value::as_str)
                    .unwrap_or(&id)
                    .to_string();
                let range_m = lock.get("range_m").and_then(Value::as_f64).unwrap_or(0.0);
                let facet = lock
                    .get("facet")
                    .and_then(Value::as_str)
                    .unwrap_or("front")
                    .to_string();
                if !id.is_empty() {
                    if snap.lock_id.is_none() {
                        snap.lock_id = Some(id.clone());
                    }
                    snap.lock = Some(SpaceHeldLock {
                        id,
                        label,
                        range_m,
                        facet,
                    });
                }
            }
            if let Some(mounts) = fire.get("mounts").and_then(Value::as_array) {
                for m in mounts {
                    let Some(id) = m.get("id").and_then(Value::as_str) else {
                        continue;
                    };
                    snap.mounts.push(SpaceMountRow {
                        id: id.to_string(),
                        family: m
                            .get("family")
                            .and_then(Value::as_str)
                            .unwrap_or("laser")
                            .to_string(),
                        state: m
                            .get("state")
                            .and_then(Value::as_str)
                            .unwrap_or("ready")
                            .to_string(),
                        ready_in_ms: m.get("ready_in_ms").and_then(Value::as_i64).unwrap_or(0),
                        mode: m.get("mode").and_then(Value::as_str).map(ToOwned::to_owned),
                        rounds: m.get("rounds").and_then(Value::as_i64),
                        rounds_max: m.get("rounds_max").and_then(Value::as_i64),
                        damage: m.get("damage").and_then(Value::as_i64),
                    });
                }
            }
        }

        if let Some(m) = space.get("mining").filter(|v| v.is_object()) {
            snap.mining = Some(SpaceMiningState {
                matched_rock: m
                    .get("matched_rock")
                    .and_then(Value::as_str)
                    .filter(|s| !s.is_empty())
                    .map(ToOwned::to_owned),
                approaching_rock: m
                    .get("approaching_rock")
                    .and_then(Value::as_str)
                    .filter(|s| !s.is_empty())
                    .map(ToOwned::to_owned),
                active_drones: m.get("active_drones").and_then(Value::as_i64).unwrap_or(0),
                bloom_permille: m.get("bloom_permille").and_then(Value::as_i64),
                laser_rock: m
                    .get("laser")
                    .and_then(|l| l.as_str().or_else(|| l.get("rock").and_then(Value::as_str)))
                    .filter(|s| !s.is_empty())
                    .map(ToOwned::to_owned),
            });
        } else if space.get("matched_rock").is_some() || space.get("active_drones").is_some() {
            snap.mining = Some(SpaceMiningState {
                matched_rock: space
                    .get("matched_rock")
                    .and_then(Value::as_str)
                    .filter(|s| !s.is_empty())
                    .map(ToOwned::to_owned),
                approaching_rock: None,
                active_drones: space
                    .get("active_drones")
                    .and_then(Value::as_i64)
                    .unwrap_or(0),
                laser_rock: None,
                bloom_permille: None,
            });
        }

        snap
    }

    #[must_use]
    pub fn is_wrecked(&self) -> bool {
        self.disabled
            .unwrap_or_else(|| self.hull_pct.is_some_and(|h| h <= 0))
    }

    #[must_use]
    pub fn heat_pct(&self) -> Option<i64> {
        self.heat_permille.map(|h| (h + 5) / 10)
    }
}

/// The heading and the pitch of a point, in degrees, as `+helm/heading` takes them.
fn bearing_pitch([x, y, z]: [f64; 3]) -> (f64, f64) {
    let bearing = y.atan2(x).to_degrees().rem_euclid(360.0);
    (bearing, z.atan2(x.hypot(y).max(1e-6)).to_degrees())
}

fn heading_order(bearing: f64, pitch: f64) -> String {
    let bearing = (bearing.round() as i64).rem_euclid(360);
    format!("+helm/heading {bearing},{}", pitch.round() as i64)
}

/// The order that points the ship along her course, or against it. `None` while she makes less than
/// 5 m/s.
#[must_use]
pub fn course_order(snap: &SpaceFireSnapshot, against: bool) -> Option<String> {
    let (bearing, pitch) = (snap.prograde_bearing_deg?, snap.prograde_pitch_deg?);
    if snap.speed_mps.is_some_and(|speed| speed < 5.0) {
        return None;
    }
    Some(if against {
        heading_order(bearing + 180.0, -pitch)
    } else {
        heading_order(bearing, pitch)
    })
}

/// The order that points the ship at her lock.
#[must_use]
pub fn aim_order(snap: &SpaceFireSnapshot, contacts: &[OrbitalContact]) -> Option<String> {
    let lock = snap.lock_id.as_deref()?;
    let target = contacts
        .iter()
        .find(|c| c.id.eq_ignore_ascii_case(lock) && !c.is_rock() && !c.is_torpedo())?;
    Some(heading_order(target.bearing_deg, target.pitch_deg))
}

/// Nearer to a rock than this she launches no collector drones (`tacsim::space::sortie`).
pub const DRONE_LAUNCH_STANDOFF_KM: f64 = 0.25;

/// Extract merged orbital contacts from `space.holotank` (3D coordinates/velocities)
/// and `space.cockpit` (bearings/pitches/locks).
#[must_use]
pub fn extract_orbital_contacts(
    space: Option<&Value>,
    holotank: Option<&Value>,
) -> Vec<OrbitalContact> {
    let lock_id = space
        .and_then(|s| s.pointer("/fire/lock_id").and_then(Value::as_str))
        .or_else(|| space.and_then(|s| s.pointer("/fire/lock/id").and_then(Value::as_str)));

    let mut contacts: Vec<OrbitalContact> = Vec::new();
    if let Some(holo) = holotank
        && let Some(arr) = holo.get("contacts").and_then(Value::as_array)
    {
        let (ox, oy, oz, ovx, ovy, ovz) = arr
            .iter()
            .find(|c| c.get("you").and_then(Value::as_bool) == Some(true))
            .map(|c| {
                (
                    c.get("x_km").and_then(Value::as_f64).unwrap_or(0.0),
                    c.get("y_km").and_then(Value::as_f64).unwrap_or(0.0),
                    c.get("z_km").and_then(Value::as_f64).unwrap_or(0.0),
                    c.get("vx_kms").and_then(Value::as_f64).unwrap_or(0.0),
                    c.get("vy_kms").and_then(Value::as_f64).unwrap_or(0.0),
                    c.get("vz_kms").and_then(Value::as_f64).unwrap_or(0.0),
                )
            })
            .unwrap_or((0.0, 0.0, 0.0, 0.0, 0.0, 0.0));

        for c in arr {
            if c.get("you").and_then(Value::as_bool) == Some(true) {
                continue;
            }
            let Some(id) = c.get("id").and_then(Value::as_str) else {
                continue;
            };
            let dx = c.get("x_km").and_then(Value::as_f64).unwrap_or(0.0) - ox;
            let dy = c.get("y_km").and_then(Value::as_f64).unwrap_or(0.0) - oy;
            let dz = c.get("z_km").and_then(Value::as_f64).unwrap_or(0.0) - oz;
            let range_km = (dx * dx + dy * dy + dz * dz).sqrt();
            let rvx = c.get("vx_kms").and_then(Value::as_f64).unwrap_or(0.0) - ovx;
            let rvy = c.get("vy_kms").and_then(Value::as_f64).unwrap_or(0.0) - ovy;
            let rvz = c.get("vz_kms").and_then(Value::as_f64).unwrap_or(0.0) - ovz;
            // Positive closing speed when moving toward own ship.
            let closing_mps = if range_km > 1e-6 {
                -((dx * rvx + dy * rvy + dz * rvz) / range_km) * 1000.0
            } else {
                0.0
            };
            let ax = c.get("ax_mps2").and_then(Value::as_f64).unwrap_or(0.0);
            let ay = c.get("ay_mps2").and_then(Value::as_f64).unwrap_or(0.0);
            let az = c.get("az_mps2").and_then(Value::as_f64).unwrap_or(0.0);
            let burn_g = (ax * ax + ay * ay + az * az).sqrt() / 9.80665;
            let (bearing_deg, pitch_deg) = bearing_pitch([dx, dy, dz]);
            let locked = c.get("locked").and_then(Value::as_bool) == Some(true)
                || lock_id.is_some_and(|l| l.eq_ignore_ascii_case(id));

            contacts.push(OrbitalContact {
                id: id.to_string(),
                label: c
                    .get("label")
                    .or_else(|| c.get("alias"))
                    .and_then(Value::as_str)
                    .unwrap_or(id)
                    .to_string(),
                kind: c
                    .get("kind")
                    .and_then(Value::as_str)
                    .unwrap_or("ship")
                    .to_string(),
                relation: c
                    .get("relation")
                    .and_then(Value::as_str)
                    .unwrap_or("unknown")
                    .to_string(),
                locked,
                burning: burn_g >= 0.05,
                range_km,
                bearing_deg,
                pitch_deg,
                closing_mps,
                dz_km: dz,
                burn_g,
                tti_s: None,
            });
        }
    }

    // Merge any contacts present only in `space.cockpit.contacts[]`
    if let Some(sc) = space
        && let Some(arr) = sc.get("contacts").and_then(Value::as_array)
    {
        for c in arr {
            let Some(id) = c.get("id").and_then(Value::as_str) else {
                continue;
            };
            if let Some(existing) = contacts.iter_mut().find(|e| e.id.eq_ignore_ascii_case(id)) {
                if c.get("locked").and_then(Value::as_bool) == Some(true) {
                    existing.locked = true;
                }
                if c.get("burning").and_then(Value::as_bool) == Some(true) {
                    existing.burning = true;
                }
                if let Some(tti) = c.get("tti_s").and_then(Value::as_f64) {
                    existing.tti_s = Some(tti);
                }
                continue;
            }
            contacts.push(OrbitalContact {
                id: id.to_string(),
                label: c
                    .get("label")
                    .and_then(Value::as_str)
                    .unwrap_or(id)
                    .to_string(),
                kind: c
                    .get("kind")
                    .and_then(Value::as_str)
                    .unwrap_or("ship")
                    .to_string(),
                relation: c
                    .get("relation")
                    .and_then(Value::as_str)
                    .unwrap_or("unknown")
                    .to_string(),
                locked: c.get("locked").and_then(Value::as_bool) == Some(true)
                    || lock_id.is_some_and(|l| l.eq_ignore_ascii_case(id)),
                burning: c.get("burning").and_then(Value::as_bool) == Some(true),
                range_km: 0.0,
                bearing_deg: c.get("bearing_deg").and_then(Value::as_f64).unwrap_or(0.0),
                pitch_deg: c.get("pitch_deg").and_then(Value::as_f64).unwrap_or(0.0),
                closing_mps: 0.0,
                dz_km: 0.0,
                burn_g: 0.0,
                tti_s: c.get("tti_s").and_then(Value::as_f64),
            });
        }
    }

    contacts.sort_by(|a, b| a.range_km.total_cmp(&b.range_km));
    contacts
}

// ---------------------------------------------------------------------------
// Alerts, Torpedo Threat, Reticle, Weapon Triad & Alpha Strike
// ---------------------------------------------------------------------------

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SpaceAlertSeverity {
    Danger,
    Warn,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SpaceAlert {
    pub severity: SpaceAlertSeverity,
    pub label: String,
    pub detail: String,
}

/// Waves AW, HD, LH, LM, LN, LR: evaluate prioritized Space Combat alerts.
#[must_use]
pub fn evaluate_space_alerts(snap: &SpaceFireSnapshot) -> Vec<SpaceAlert> {
    if snap.is_wrecked() {
        let hull = snap.hull_pct.unwrap_or(0);
        return vec![SpaceAlert {
            severity: SpaceAlertSeverity::Danger,
            label: "Hull Wrecked".to_string(),
            detail: format!("{hull}% integrity — systems offline"),
        }];
    }
    let mut alerts = Vec::new();
    if let Some(hull) = snap.hull_pct
        && hull < 30
    {
        alerts.push(SpaceAlert {
            severity: SpaceAlertSeverity::Danger,
            label: "Hull Critical".to_string(),
            detail: format!("{hull}%"),
        });
    }
    if let Some(heat) = snap.heat_permille
        && heat >= 850
    {
        alerts.push(SpaceAlert {
            severity: if heat >= 950 {
                SpaceAlertSeverity::Danger
            } else {
                SpaceAlertSeverity::Warn
            },
            label: "Thermal Overload".to_string(),
            detail: format!("{}%", (heat + 5) / 10),
        });
    }
    let down: Vec<&str> = snap
        .mounts
        .iter()
        .filter(|m| m.is_down())
        .map(|m| m.id.as_str())
        .collect();
    if !down.is_empty() {
        alerts.push(SpaceAlert {
            severity: SpaceAlertSeverity::Danger,
            label: "Mount Offline".to_string(),
            detail: down.into_iter().take(2).collect::<Vec<_>>().join(", "),
        });
    }
    // Wave HB / GR: zero-round mounts are dry, not hot.
    let hot: Vec<&str> = snap
        .mounts
        .iter()
        .filter(|m| m.state == "too_hot" && !m.is_dry())
        .map(|m| m.id.as_str())
        .collect();
    if !hot.is_empty() {
        alerts.push(SpaceAlert {
            severity: SpaceAlertSeverity::Warn,
            label: "Mounts Hot".to_string(),
            detail: hot.into_iter().take(2).collect::<Vec<_>>().join(", "),
        });
    }
    let dry: Vec<&str> = snap
        .mounts
        .iter()
        .filter(|m| !m.is_down() && m.is_dry())
        .map(|m| m.id.as_str())
        .collect();
    if !dry.is_empty() {
        alerts.push(SpaceAlert {
            severity: SpaceAlertSeverity::Warn,
            label: "Ordnance Dry".to_string(),
            detail: dry.into_iter().take(2).collect::<Vec<_>>().join(", "),
        });
    }
    if let Some(dv) = snap.delta_v_mps {
        if dv <= 0.0 {
            alerts.push(SpaceAlert {
                severity: SpaceAlertSeverity::Danger,
                label: "Propellant Exhausted".to_string(),
                detail: "0 m/s".to_string(),
            });
        } else if dv < 35.0 {
            alerts.push(SpaceAlert {
                severity: SpaceAlertSeverity::Danger,
                label: "Bingo Delta-V".to_string(),
                detail: format!("{dv:.0} m/s"),
            });
        } else if dv < 100.0 {
            alerts.push(SpaceAlert {
                severity: SpaceAlertSeverity::Warn,
                label: "Low Delta-V".to_string(),
                detail: format!("{dv:.0} m/s"),
            });
        }
    }
    alerts
}

#[derive(Clone, Debug, Default, PartialEq)]
pub struct TorpedoThreatSummary {
    pub inbound_count: usize,
    pub outbound_count: usize,
    pub inbound_in_pdc: usize,
    pub min_inbound_tti_s: Option<f64>,
    pub pdc_warning: Option<&'static str>,
    pub zero_defense_lasers: bool,
}

fn normalize_torpedo_id(val: Option<&Value>) -> String {
    let raw = match val {
        Some(Value::String(s)) => s.trim().to_ascii_lowercase(),
        Some(Value::Number(n)) => n.to_string(),
        _ => return String::new(),
    };
    raw.strip_prefix("torp.").unwrap_or(&raw).to_string()
}

fn own_holotank_pos(holotank: Option<&Value>) -> (f64, f64, f64) {
    holotank
        .and_then(|h| h.get("contacts").and_then(Value::as_array))
        .and_then(|cs| {
            cs.iter()
                .find(|c| c.get("you").and_then(Value::as_bool) == Some(true))
        })
        .map_or((0.0, 0.0, 0.0), |c| {
            (
                c.get("x_km").and_then(Value::as_f64).unwrap_or(0.0),
                c.get("y_km").and_then(Value::as_f64).unwrap_or(0.0),
                c.get("z_km").and_then(Value::as_f64).unwrap_or(0.0),
            )
        })
}

/// Waves AN, BB, BD, BL, BP, LN, LM + B-61: count inbound vs friendly outbound
/// torpedoes authoritatively from `space.cockpit` (which carries true `relation`
/// and `torp.<id>`), enrich PDC distance from `space.holotank` relative to own
/// ship position, and never assume relationless holotank torpedoes are hostile.
#[must_use]
pub fn summarize_torpedo_threat(
    snap: &SpaceFireSnapshot,
    space: Option<&Value>,
    holotank: Option<&Value>,
    docking_active: bool,
) -> TorpedoThreatSummary {
    if snap.is_wrecked() || docking_active {
        return TorpedoThreatSummary::default();
    }
    let pdc_range_km = holotank
        .and_then(|h| h.get("pdc_range_km").and_then(Value::as_f64))
        .unwrap_or(50.0);
    let (own_x, own_y, own_z) = own_holotank_pos(holotank);

    // Index holotank torpedoes by normalized id (handles both numeric `17` and `"torp.17"`).
    let mut holo_dist_by_id: std::collections::HashMap<String, f64> =
        std::collections::HashMap::new();
    let mut holo_explicit: Vec<(String, String, f64, Option<f64>)> = Vec::new();
    if let Some(holo) = holotank
        && let Some(torps) = holo.get("torpedoes").and_then(Value::as_array)
    {
        for t in torps {
            let norm_id = normalize_torpedo_id(t.get("id"));
            let dx = t.get("x_km").and_then(Value::as_f64).unwrap_or(0.0) - own_x;
            let dy = t.get("y_km").and_then(Value::as_f64).unwrap_or(0.0) - own_y;
            let dz = t.get("z_km").and_then(Value::as_f64).unwrap_or(0.0) - own_z;
            let dist_km = (dx * dx + dy * dy + dz * dz).sqrt();
            if !norm_id.is_empty() {
                holo_dist_by_id.insert(norm_id.clone(), dist_km);
            }
            if let Some(rel) = t.get("relation").and_then(Value::as_str) {
                holo_explicit.push((
                    norm_id,
                    rel.to_ascii_lowercase(),
                    dist_km,
                    t.get("tti_s").and_then(Value::as_f64),
                ));
            }
        }
    }

    let mut seen = std::collections::HashSet::new();
    let mut summary = TorpedoThreatSummary::default();

    // 1. Authoritative torpedo IFF comes from `space.cockpit` contacts (`kind == "torpedo"`).
    if let Some(sc) = space
        && let Some(contacts) = sc.get("contacts").and_then(Value::as_array)
    {
        for c in contacts {
            if c.get("kind").and_then(Value::as_str) != Some("torpedo") {
                continue;
            }
            let norm_id = normalize_torpedo_id(c.get("id"));
            if !norm_id.is_empty() && !seen.insert(norm_id.clone()) {
                continue;
            }
            let rel = c
                .get("relation")
                .and_then(Value::as_str)
                .unwrap_or("")
                .to_ascii_lowercase();
            if matches!(rel.as_str(), "friendly" | "friend" | "ally" | "own") {
                summary.outbound_count += 1;
            } else if matches!(rel.as_str(), "hostile" | "enemy" | "foe") {
                summary.inbound_count += 1;
                let dist_km = c
                    .get("distance_km")
                    .and_then(Value::as_f64)
                    .or_else(|| c.get("range_m").and_then(Value::as_f64).map(|m| m / 1000.0))
                    .or_else(|| holo_dist_by_id.get(&norm_id).copied());
                if dist_km.is_some_and(|d| d <= pdc_range_km) {
                    summary.inbound_in_pdc += 1;
                }
                if let Some(tti) = c.get("tti_s").and_then(Value::as_f64) {
                    summary.min_inbound_tti_s = Some(match summary.min_inbound_tti_s {
                        Some(cur) => cur.min(tti),
                        None => tti,
                    });
                }
            }
        }
    }

    // 2. Holotank torpedoes with an EXPLICIT `relation` not already seen in cockpit.
    for (norm_id, rel, dist_km, tti_s) in holo_explicit {
        if !norm_id.is_empty() && !seen.insert(norm_id) {
            continue;
        }
        if matches!(rel.as_str(), "friendly" | "friend" | "ally" | "own") {
            summary.outbound_count += 1;
        } else if matches!(rel.as_str(), "hostile" | "enemy" | "foe") {
            summary.inbound_count += 1;
            if dist_km <= pdc_range_km {
                summary.inbound_in_pdc += 1;
            }
            if let Some(tti) = tti_s {
                summary.min_inbound_tti_s = Some(match summary.min_inbound_tti_s {
                    Some(cur) => cur.min(tti),
                    None => tti,
                });
            }
        }
    }

    if summary.inbound_count > 0 {
        summary.pdc_warning = match snap.pdc_mode {
            Some(SpacePdcMode::Off) => Some("Point-defense off!"),
            Some(SpacePdcMode::Offense) => Some("Point-defense offense!"),
            Some(SpacePdcMode::Manual) => Some("Point-defense manual!"),
            _ => None,
        };
        let has_lasers = snap
            .mounts
            .iter()
            .any(|m| m.family == "laser" && !m.is_down());
        let def_lasers = snap
            .mounts
            .iter()
            .filter(|m| {
                m.family == "laser"
                    && !m.is_down()
                    && m.mode.as_deref().is_some_and(|mode| {
                        mode.eq_ignore_ascii_case("defense") || mode.eq_ignore_ascii_case("defence")
                    })
            })
            .count();
        summary.zero_defense_lasers = has_lasers && def_lasers == 0;
    }

    summary
}

/// Waves BE, HF, HT, LR: the orders of an alpha strike: one for each kind of mount that is ready.
/// Whether each may be given is the answer of its row.
#[must_use]
pub fn evaluate_space_alpha_strike(snap: &SpaceFireSnapshot, salvo: u8) -> Vec<String> {
    if snap.lock_id.is_none() {
        return Vec::new();
    }
    let mut cmds = Vec::new();
    if snap
        .mounts
        .iter()
        .any(|m| m.family == "laser" && m.is_offensive_ready())
    {
        cmds.push("+tac/beam".to_string());
    }
    if snap
        .mounts
        .iter()
        .any(|m| m.family == "spinal" && m.is_offensive_ready())
    {
        cmds.push("+tac/railgun".to_string());
    }
    if let Some(torp_stock) = snap
        .mounts
        .iter()
        .filter(|m| m.family == "tubes" && m.is_offensive_ready())
        .map(|m| m.rounds.unwrap_or(1))
        .max()
        && torp_stock > 0
    {
        let n = i64::from(salvo.clamp(1, 4)).min(torp_stock);
        if n > 1 {
            cmds.push(format!("+tac/torp ={n}"));
        } else {
            cmds.push("+tac/torp".to_string());
        }
    }
    cmds
}

/// The cluster rock `+helm/match` and `+helm/approach` act on: a pocket held as the lock, the
/// rock `Tab` chose, or the nearest one.
#[must_use]
pub fn target_rock<'a>(
    contacts: &'a [OrbitalContact],
    lock_id: Option<&str>,
    chosen: Option<&str>,
) -> Option<&'a str> {
    let rocks = || {
        contacts
            .iter()
            .filter(|c| c.is_rock() && is_cluster_pocket_id(&c.id))
    };
    let named =
        |id: Option<&str>| rocks().find(|c| id.is_some_and(|i| c.id.eq_ignore_ascii_case(i)));
    named(lock_id)
        .or_else(|| named(chosen))
        .or_else(|| rocks().min_by(|a, b| a.range_km.total_cmp(&b.range_km)))
        .map(|c| c.id.as_str())
}

/// Cycle EMCON posture (`ghost -> passive -> standard -> combat -> ghost`), recognizing
/// server `"STD"` abbreviation (B-103).
#[must_use]
pub fn next_space_emcon(current: &str) -> &'static str {
    match current.trim().to_ascii_lowercase().as_str() {
        "ghost" => "passive",
        "passive" => "standard",
        "std" | "standard" => "combat",
        "combat" => "ghost",
        _ => "standard",
    }
}

/// Cycle orbital targets for `Tab` / `Shift+Tab`, skipping rocks when `exclude_rocks` (`0 dV`).
#[must_use]
pub fn pick_next_orbital_target<'a>(
    contacts: &'a [OrbitalContact],
    current_lock: Option<&str>,
    dir: i8,
    exclude_rocks: bool,
) -> Option<&'a OrbitalContact> {
    let pool: Vec<&OrbitalContact> = contacts
        .iter()
        .filter(|c| !c.is_torpedo() && (!exclude_rocks || !c.is_rock()))
        .collect();
    if pool.is_empty() {
        return None;
    }
    let idx = current_lock.and_then(|cur| pool.iter().position(|c| c.id.eq_ignore_ascii_case(cur)));
    let next = match idx {
        Some(i) if dir >= 0 => (i + 1) % pool.len(),
        Some(i) => (i + pool.len() - 1) % pool.len(),
        None if dir >= 0 => 0,
        None => pool.len() - 1,
    };
    Some(pool[next])
}

/// Evaluate the compact Space Bridge Center Reticle line (Waves CI–LR).
#[must_use]
pub fn evaluate_space_reticle_line(
    snap: &SpaceFireSnapshot,
    contacts: &[OrbitalContact],
    torp: &TorpedoThreatSummary,
    docking_active: bool,
) -> String {
    if snap.is_wrecked() {
        return "Hull Wrecked · Systems Offline".to_string();
    }
    if docking_active {
        return "6-DOF Docking Active · Weapons & Torch Locked".to_string();
    }
    if torp.inbound_count > 0 {
        let tti = torp
            .min_inbound_tti_s
            .map(|t| format!(" T-{t:.0}s"))
            .unwrap_or_default();
        let warn = torp
            .pdc_warning
            .map(|w| format!(" [{w}]"))
            .unwrap_or_default();
        let def = if torp.zero_defense_lasers {
            " [0 Def Lasers]"
        } else {
            ""
        };
        return format!("Incoming Torpedoes: {}{tti}{warn}{def}", torp.inbound_count);
    }
    if let Some(lock) = &snap.lock {
        let locked_c = contacts
            .iter()
            .find(|c| c.id.eq_ignore_ascii_case(&lock.id));
        let non_threat_tag = locked_c.and_then(OrbitalContact::non_threat_word);
        let range_str = if lock.range_m >= 1000.0 {
            format!("{:.1}km", lock.range_m / 1000.0)
        } else {
            format!("{:.0}m", lock.range_m)
        };
        if let Some(tag) = non_threat_tag {
            return format!("Lock {} [{tag}] · {range_str}", lock.label);
        }
        let closing = locked_c
            .map(|c| format!(" · {:+.0}m/s", c.closing_mps))
            .unwrap_or_default();
        let alt = locked_c
            .filter(|c| c.dz_km.abs() >= 1.0)
            .map(|c| {
                if c.dz_km > 0.0 {
                    format!(" ↑{:.0}km", c.dz_km)
                } else {
                    format!(" ↓{:.0}km", -c.dz_km)
                }
            })
            .unwrap_or_default();
        return format!(
            "Lock {} · {range_str}{closing}{alt} · Band [{}]",
            lock.label, lock.facet
        );
    }
    let hdg = snap.yaw_deg.unwrap_or(0.0);
    let spd = mush_pixel::space_cockpit::ship_speed_text(snap.speed_mps.unwrap_or(0.0));
    let foes = contacts.iter().filter(|c| c.is_hostile_ship()).count();
    if foes > 0 {
        format!("Hdg {hdg:03.0}° · {spd} · {foes} hostile(s) [Tab: Lock]")
    } else {
        format!("Hdg {hdg:03.0}° · {spd} · Clear")
    }
}

// ---------------------------------------------------------------------------
// 6-DOF Docking Telemetry & Safety Guards (Waves AF, BU, CQ, DE, DS, HY, LP, LR)
// ---------------------------------------------------------------------------

pub const DOCK_GATE_LAT_MM: i64 = 250;
pub const DOCK_GATE_LAT_VEL_MMPS: i64 = 300;
pub const DOCK_GATE_ATT_MDEG: i64 = 2_000;
pub const DOCK_GATE_RATE_MDEG_S: i64 = 500;
pub const DOCK_GATE_ROLL_MDEG: i64 = 3_000;
pub const DOCK_GATE_CLOS_MIN_MMPS: i64 = 100;
pub const DOCK_GATE_CLOS_MAX_MMPS: i64 = 800;
pub const DOCK_GATE_RNG_MAX_MM: i64 = 500;
pub const DOCK_SCRAPE_DIST_MM: i64 = 1_200;

#[derive(Clone, Debug, PartialEq)]
pub struct DockingTelemetry {
    pub lat_ok: bool,
    pub att_ok: bool,
    pub roll_ok: bool,
    pub clos_ok: bool,
    pub rng_ok: bool,
    pub gates_green: u8,
    pub capture_ready: bool,
    pub overspeed: bool,
    pub collar_scrape_danger: bool,
    pub touchdown_eta_s: Option<f64>,
    pub remaining_sec: f64,
    pub timer_danger: bool,
    pub coach_hint: &'static str,
}

/// Evaluate true 5-gate 6-DOF docking telemetry (including linear drift velocities,
/// angular rates `[pitch, yaw, roll]`, range gate, over-speed block, collar-scrape danger,
/// and coaching).
#[must_use]
pub fn evaluate_docking_telemetry(
    pose: &mush_pixel::docking::DockingCameraPose,
    rates_mdeg_s: [i32; 3],
    frame_count: usize,
    max_frames: usize,
) -> DockingTelemetry {
    let lat_ok = pose.dx_mm.abs() <= DOCK_GATE_LAT_MM
        && pose.dy_mm.abs() <= DOCK_GATE_LAT_MM
        && pose.vx_mmps.abs() <= DOCK_GATE_LAT_VEL_MMPS
        && pose.vy_mmps.abs() <= DOCK_GATE_LAT_VEL_MMPS;
    let att_ok = pose.pitch_mdeg.abs() <= DOCK_GATE_ATT_MDEG
        && pose.yaw_mdeg.abs() <= DOCK_GATE_ATT_MDEG
        && i64::from(rates_mdeg_s[0].abs()) <= DOCK_GATE_RATE_MDEG_S
        && i64::from(rates_mdeg_s[1].abs()) <= DOCK_GATE_RATE_MDEG_S;
    let roll_ok = pose.roll_mdeg.abs() <= DOCK_GATE_ROLL_MDEG
        && i64::from(rates_mdeg_s[2].abs()) <= DOCK_GATE_RATE_MDEG_S;
    let clos_ok = (DOCK_GATE_CLOS_MIN_MMPS..=DOCK_GATE_CLOS_MAX_MMPS).contains(&pose.vz_mmps);
    let rng_ok = (0..=DOCK_GATE_RNG_MAX_MM).contains(&pose.dz_mm);

    let gates_green = u8::from(lat_ok)
        + u8::from(att_ok)
        + u8::from(roll_ok)
        + u8::from(clos_ok)
        + u8::from(rng_ok);
    let capture_ready = gates_green == 5;
    let overspeed = pose.vz_mmps > DOCK_GATE_CLOS_MAX_MMPS;
    let collar_scrape_danger = overspeed && pose.dz_mm <= DOCK_SCRAPE_DIST_MM;
    let touchdown_eta_s = if pose.vz_mmps > 20 && pose.dz_mm > 0 {
        Some((pose.dz_mm as f64) / (pose.vz_mmps as f64))
    } else {
        None
    };
    let rem_frames = max_frames.saturating_sub(frame_count);
    let remaining_sec = (rem_frames as f64) / 60.0;
    let timer_danger = remaining_sec <= 10.0;

    let coach_hint = if collar_scrape_danger {
        "Brake now [F]! Over-speed inside collar"
    } else if overspeed {
        "Brake closure [F] below 0.80 m/s"
    } else if !att_ok {
        "Zero pitch/yaw [Arrows] & rates"
    } else if !roll_ok {
        "Align roll index [Q/E]"
    } else if !lat_ok {
        "Center lateral pip [WASD]"
    } else if pose.vz_mmps < DOCK_GATE_CLOS_MIN_MMPS {
        "Pulse closure forward [R]"
    } else if !rng_ok {
        "Hold steady to collar capture"
    } else {
        "All 5 gates green — clamping!"
    };

    DockingTelemetry {
        lat_ok,
        att_ok,
        roll_ok,
        clos_ok,
        rng_ok,
        gates_green,
        capture_ready,
        overspeed,
        collar_scrape_danger,
        touchdown_eta_s,
        remaining_sec,
        timer_danger,
        coach_hint,
    }
}

// ---------------------------------------------------------------------------
// Space Engagement Log (Waves AA, CO, ER, FL, IJ, JG)
// ---------------------------------------------------------------------------

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SpaceEventCategory {
    Weapon,
    Pdc,
    Alert,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SpaceCombatEvent {
    pub category: SpaceEventCategory,
    pub text: String,
}

/// 24-entry ring buffer of the fight, from `space.cockpit` alone: its combat rows (Q-53-16), and what
/// changed in it. No line of text is read for it.
#[derive(Clone, Debug, Default)]
pub struct SpaceEngagementLog {
    entries: VecDeque<SpaceCombatEvent>,
    /// The number of the last row taken, by ship.
    last_row: std::collections::BTreeMap<String, u64>,
    last_frame: Value,
}

/// What the log says when a `space.cockpit` differs from the one `before` it, each line with its tag
/// (CL.8e). The web and Unity hold the same rule, and all three read
/// `web/src/lib/fixtures/space/bridge_changes.json` in their tests.
#[must_use]
pub fn cockpit_changes(before: &Value, after: &Value) -> Vec<(&'static str, String)> {
    let mut out = Vec::new();
    if !before.is_object() || !after.is_object() || before["callsign"] != after["callsign"] {
        return out;
    }
    // The word of `path` in both frames, when both say it and it is another.
    let changed = |path: &str| {
        let was = before.pointer(path)?.as_str()?;
        let is = after.pointer(path)?.as_str()?;
        (was != is).then_some((was, is))
    };
    match changed("/mode") {
        Some((_, "bubble")) => {
            out.push((
                "Contact",
                "Contact: the ship is in an encounter.".to_owned(),
            ));
        }
        Some((_, "adrift")) => {
            out.push(("Contact", "Drive offline. The hull is adrift.".to_owned()))
        }
        Some(("bubble", _)) => out.push(("Contact", "The encounter is over.".to_owned())),
        _ => {}
    }
    let (was, is) = (&before["picket"], &after["picket"]);
    if was.is_object() && is.is_object() {
        let hailed = is["hailed"] == true;
        let now = |order: &str| is["pending"] == order && was["pending"] != order;
        let line = if !hailed {
            (was["hailed"] == true).then_some("The customs picket no longer holds the ship.")
        } else if now("submit") {
            Some("Inspection ordered: hold your heave-to for the ruling.")
        } else if now("run") {
            Some("Run ordered: the corvette is logging it.")
        } else {
            (was["hailed"] != true)
                .then_some("Customs hails: heave to under 10 m/s and submit for inspection.")
        };
        out.extend(line.map(|line| ("Picket", line.to_owned())));
    }
    let (was, is) = (&before["fire"], &after["fire"]);
    if was.is_object() && is.is_object() && was["lock_id"] != is["lock_id"] {
        let id = is["lock_id"].as_str();
        let line = id.map_or("Target lock cleared.".to_owned(), |id| {
            format!(
                "Target lock on {}.",
                is["lock"]["label"].as_str().unwrap_or(id)
            )
        });
        out.push(("Lock", line));
    }
    if let Some((_, mode)) = changed("/pdc_mode") {
        let mode = if mode == "AUTO" {
            "automatic"
        } else {
            "manual"
        };
        out.push(("Point Def", format!("Point defense is {mode}.")));
    }
    if let Some((_, posture)) = changed("/emcon") {
        let posture = posture.to_ascii_lowercase();
        let posture = if posture == "std" {
            "standard"
        } else {
            &posture
        };
        out.push(("Helm", format!("EMCON is {posture}.")));
    }
    if let Some((_, mode)) = changed("/bridge/guidance") {
        out.push(("Helm", format!("Guidance is {mode}.")));
    }
    out
}

impl SpaceEngagementLog {
    pub const CAP: usize = 24;

    /// Take what a `space.cockpit` frame says that the last one did not: its changes, and the combat
    /// rows that the log has not taken yet.
    pub fn observe_frame(&mut self, frame: &Value) {
        for (tag, line) in cockpit_changes(&self.last_frame, frame) {
            let category = match tag {
                "Point Def" => SpaceEventCategory::Pdc,
                "Lock" => SpaceEventCategory::Weapon,
                _ => SpaceEventCategory::Alert,
            };
            self.push(category, &line);
        }
        self.last_frame = frame.clone();
        let ship = frame["callsign"].as_str().unwrap_or_default();
        let mut last = self.last_row.get(ship).copied().unwrap_or(0);
        for row in frame["combat"].as_array().into_iter().flatten() {
            let (Some(seq), Some(text)) = (row["seq"].as_u64(), row["text"].as_str()) else {
                continue;
            };
            if seq <= last {
                continue;
            }
            last = seq;
            let category = if row["stopped_by"].is_string() {
                SpaceEventCategory::Pdc
            } else {
                SpaceEventCategory::Weapon
            };
            self.push(category, text);
        }
        self.last_row.insert(ship.to_owned(), last);
    }

    fn push(&mut self, category: SpaceEventCategory, text: &str) {
        if self.entries.len() >= Self::CAP {
            self.entries.pop_front();
        }
        self.entries.push_back(SpaceCombatEvent {
            category,
            text: text.to_owned(),
        });
    }

    #[must_use]
    pub fn entries(&self) -> &VecDeque<SpaceCombatEvent> {
        &self.entries
    }

    #[must_use]
    pub fn format_export(&self) -> String {
        if self.entries.is_empty() {
            return "Space Engagement Log: (no events)".to_string();
        }
        let mut out = String::from("Space Engagement Log:\n");
        for e in &self.entries {
            let tag = match e.category {
                SpaceEventCategory::Weapon => "WPN",
                SpaceEventCategory::Pdc => "PDC",
                SpaceEventCategory::Alert => "ALT",
            };
            out.push_str(&format!("[{tag}] {}\n", e.text));
        }
        out
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn the_reticle_clocks_a_ship_under_way_in_kilometers_a_second() {
        let line = |speed: f64| {
            let snap = SpaceFireSnapshot::decode(&json!({ "yaw_deg": 45, "speed_mps": speed }));
            evaluate_space_reticle_line(&snap, &[], &TorpedoThreatSummary::default(), false)
        };
        assert_eq!(line(240.0), "Hdg 045° · 240 m/s · Clear");
        assert_eq!(line(62_412.0), "Hdg 045° · 62.4 km/s · Clear");
    }

    #[test]
    fn space_wrecked_returns_sole_wreck_alert() {
        let raw = json!({
            "hull_pct": 0,
            "heat_permille": 960,
            "delta_v_mps": 0.0,
            "pdc_mode": "OFF",
            "fire": {
                "lock_id": "foe-1",
                "mounts": [{ "id": "L1", "family": "laser", "state": "ready", "mode": "offense" }]
            }
        });
        let snap = SpaceFireSnapshot::decode(&raw);
        let alerts = evaluate_space_alerts(&snap);
        assert_eq!(alerts.len(), 1);
        assert_eq!(alerts[0].label, "Hull Wrecked");
    }

    /// B-145: the server's `disabled` says when a ship is out of the fight, not its hull figure.
    #[test]
    fn b145_a_disabled_ship_is_wrecked_at_any_hull() {
        let read = |raw: Value| SpaceFireSnapshot::decode(&raw);
        let holed = read(json!({ "hull_pct": 43, "disabled": true, "hull_status": "disabled" }));
        assert!(holed.is_wrecked());
        assert_eq!(
            evaluate_space_alerts(&holed)[0].detail,
            "43% integrity — systems offline"
        );
        assert!(read(json!({ "hull_pct": 43, "hull_status": "disabled" })).is_wrecked());
        let working = json!({ "hull_pct": 0, "disabled": false, "hull_status": "operational" });
        assert!(!read(working).is_wrecked());
        assert!(
            read(json!({ "hull_pct": 0 })).is_wrecked(),
            "no status: the figure"
        );
        assert!(!read(json!({ "hull_pct": 12 })).is_wrecked());
    }

    #[test]
    fn torpedo_threat_warns_on_pdc_off_offense_manual_and_dedupes() {
        let raw = json!({
            "hull_pct": 85,
            "pdc_mode": "OFFENSE",
            "contacts": [{ "id": "t1", "kind": "torpedo", "relation": "hostile", "tti_s": 12.0 }],
            "fire": {
                "mounts": [{ "id": "L1", "family": "laser", "state": "ready", "mode": "offense" }]
            }
        });
        let holo = json!({
            "pdc_range_km": 50.0,
            "torpedoes": [
                { "id": "t1", "relation": "hostile", "x_km": 20.0, "y_km": 0.0, "z_km": 0.0, "tti_s": 10.0 },
                { "id": "t2", "relation": "friendly", "x_km": 15.0, "y_km": 0.0, "z_km": 0.0, "tti_s": 8.0 }
            ]
        });
        let snap = SpaceFireSnapshot::decode(&raw);
        let torp = summarize_torpedo_threat(&snap, Some(&raw), Some(&holo), false);
        assert_eq!(torp.inbound_count, 1);
        assert_eq!(torp.outbound_count, 1);
        assert_eq!(torp.inbound_in_pdc, 1);
        assert_eq!(torp.pdc_warning, Some("Point-defense offense!"));
        assert!(torp.zero_defense_lasers);
    }

    #[test]
    fn zero_round_mounts_are_no_part_of_an_alpha_strike() {
        let raw = json!({
            "hull_pct": 90,
            "delta_v_mps": 250.0,
            "fire": {
                "lock_id": "enemy-1",
                "lock": { "id": "enemy-1", "label": "Corsair", "range_m": 12000.0, "facet": "rear" },
                "mounts": [
                    { "id": "L1", "family": "laser", "state": "ready", "mode": "offense" },
                    { "id": "T1", "family": "tubes", "state": "ready", "rounds": 0, "rounds_max": 4 },
                    { "id": "R1", "family": "spinal", "state": "ready", "rounds": 2, "rounds_max": 10 }
                ]
            }
        });
        let snap = SpaceFireSnapshot::decode(&raw);
        let cmds = evaluate_space_alpha_strike(&snap, 2);
        assert_eq!(cmds, vec!["+tac/beam", "+tac/railgun"]);
    }

    #[test]
    fn docking_telemetry_enforces_velocity_rate_and_overspeed_gates() {
        let mut pose = mush_pixel::docking::DockingCameraPose {
            dx_mm: 50,
            dy_mm: -40,
            dz_mm: 300,
            vx_mmps: 450, // exceeds 300 mm/s lateral drift limit!
            vy_mmps: 0,
            vz_mmps: 950, // exceeds 800 mm/s over-speed limit inside 1200mm collar!
            pitch_mdeg: 100,
            yaw_mdeg: 100,
            roll_mdeg: 100,
        };
        let tel = evaluate_docking_telemetry(&pose, [0, 0, 0], 3300, 3600);
        assert!(!tel.lat_ok, "lateral drift > 300mm/s must fail LAT gate");
        assert!(tel.overspeed);
        assert!(tel.collar_scrape_danger);
        assert!(tel.timer_danger);
        assert!(!tel.capture_ready);

        pose.vx_mmps = 50;
        pose.vz_mmps = 400;
        let ok = evaluate_docking_telemetry(&pose, [0, 0, 0], 600, 3600);
        assert_eq!(ok.gates_green, 5);
        assert!(ok.capture_ready);
        assert!(!ok.overspeed);
    }

    #[test]
    fn engagement_log_takes_each_combat_row_once_and_exports_report() {
        let mut log = SpaceEngagementLog::default();
        let row = |seq: u64, stopped_by: Option<&str>, text: &str| json!({ "seq": seq, "stopped_by": stopped_by, "text": text });
        let hit = row(7, None, "A laser shot from your ship hit Raider.");
        let stop = row(8, Some("laser"), "Your ship's laser stopped a torpedo.");
        log.observe_frame(&json!({ "callsign": "Lark", "combat": [hit] }));
        log.observe_frame(&json!({ "callsign": "Lark", "combat": [hit, stop] }));
        log.observe_frame(&json!({ "callsign": "Lark", "combat": [hit, stop] }));
        // Another ship numbers her rows for herself.
        log.observe_frame(
            &json!({ "callsign": "Kestrel", "combat": [row(2, None, "Raider was hit.")] }),
        );
        log.observe_frame(&json!({ "callsign": "Kestrel", "pdc_mode": "MAN", "mode": "passage" }));
        log.observe_frame(&json!({ "callsign": "Kestrel", "pdc_mode": "AUTO", "mode": "bubble" }));
        assert_eq!(
            log.format_export(),
            "Space Engagement Log:\n\
             [WPN] A laser shot from your ship hit Raider.\n\
             [PDC] Your ship's laser stopped a torpedo.\n\
             [WPN] Raider was hit.\n\
             [ALT] Contact: the ship is in an encounter.\n\
             [PDC] Point defense is automatic.\n"
        );
    }

    /// One table holds what the three clients say while something keeps the ship.
    #[test]
    fn what_keeps_the_ship_is_said_as_on_the_other_clients() {
        let table = super::super::space_orders::testing::space_sample("voyage_waits.json");
        for case in table["cases"].as_array().expect("cases") {
            let age_s = case["after_s"].as_f64().expect("seconds") as u64;
            let words = voyage_wait_words(&case["frame"], age_s);
            assert_eq!(words.as_deref(), case["says"].as_str(), "{case}");
        }
    }

    /// One table holds what the log says of a change in the frame, for the three clients.
    #[test]
    fn cl8e_the_log_says_what_changed_as_the_other_clients_do() {
        let table = super::super::space_orders::testing::space_sample("bridge_changes.json");
        let cases = table["cases"].as_array().expect("cases");
        assert!(cases.len() > 12);
        for case in cases {
            let said = cockpit_changes(&case["before"], &case["after"]);
            assert_eq!(json!(said), case["lines"], "{}", case["name"]);
        }
    }

    /// The server's own frame fills the log.
    #[test]
    fn engagement_log_reads_the_servers_frame() {
        let frame: Value = serde_json::from_str(include_str!(
            "../../../../web/src/lib/fixtures/space/space_cockpit.json"
        ))
        .expect("the sample");
        let mut log = SpaceEngagementLog::default();
        log.observe_frame(&frame);
        let rows = frame["combat"].as_array().expect("rows");
        assert!(!rows.is_empty());
        assert_eq!(log.entries().len(), rows.len());
    }

    #[test]
    fn b61_b07_b103_b145_server_shaped_torpedoes_iff_std_emcon_and_no_fire() {
        // Real server shape: holotank has numeric id and NO relation; cockpit has torp.<id> + relation
        let space = json!({
            "hull_pct": 100,
            "pdc_mode": "AUTO",
            "emcon": "STD",
            "contacts": [
                { "id": "torp.17", "kind": "torpedo", "relation": "friend", "tti_s": 12.0 },
                { "id": "torp.18", "kind": "torpedo", "relation": "hostile", "tti_s": 9.0 }
            ]
        });
        let holo = json!({
            "pdc_range_km": 50.0,
            "contacts": [
                { "id": "you", "you": true, "x_km": 200.0, "y_km": 0.0, "z_km": 0.0 }
            ],
            "torpedoes": [
                { "id": 17, "x_km": 205.0, "y_km": 0.0, "z_km": 0.0 },
                { "id": 18, "x_km": 220.0, "y_km": 0.0, "z_km": 0.0 }
            ]
        });
        let snap = SpaceFireSnapshot::decode(&space);
        let torp = summarize_torpedo_threat(&snap, Some(&space), Some(&holo), false);
        assert_eq!(torp.outbound_count, 1, "own salvo must count outbound once");
        assert_eq!(
            torp.inbound_count, 1,
            "hostile torpedo must count inbound once"
        );
        assert_eq!(
            torp.inbound_in_pdc, 1,
            "PDC range must measure from own ship (200,0,0), not origin"
        );

        // B-103: STD advances to combat
        assert_eq!(next_space_emcon("STD"), "combat");
        assert_eq!(next_space_emcon("combat"), "ghost");
        assert_eq!(next_space_emcon("ghost"), "passive");
        assert_eq!(next_space_emcon("passive"), "standard");

        // B-07: neutral and unknown contacts are non-threats
        let neutral = OrbitalContact {
            id: "n1".into(),
            relation: "neutral".into(),
            ..Default::default()
        };
        let unknown = OrbitalContact {
            id: "u1".into(),
            relation: String::new(),
            ..Default::default()
        };
        assert!(neutral.is_non_threat());
        assert!(unknown.is_non_threat());
    }
}
