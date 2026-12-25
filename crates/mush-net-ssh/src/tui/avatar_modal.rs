//! **Character Avatar Customizer Modal & `tacsim.avatar` Sync** (Wave N).
//!
//! Mirrors `crates/tacsim/src/avatar.rs` playable archetypes, per-archetype
//! face/hair/bangs bounds, color palettes, gear, and the canonical `v1:...`
//! wire string emitted via `+avatar/set` / `+avatar/reset`. The tests hold the
//! names, the bounds and the colors to `web/src/lib/fixtures/looks.json`, the
//! sample that the server's tests and the other clients' read.
//! Also caches room occupant avatars from `"tacsim.avatar"` Keyframe & Delta
//! frames so `StationWalkPicture` renders customized suit/accent sprite tints
//! in both 2.5D Cutaway and 1P Corridor Kitty views.

use std::collections::HashMap;

use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Clear, Paragraph, Wrap};
use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;
use super::keys::Key;
use super::render::wrap_spans;

/// Panel feed name carrying room occupant avatar profiles.
pub const AVATAR_FEED: &str = "tacsim.avatar";

/// Playable character archetype metadata matching `crates/tacsim/src/avatar.rs`.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ArchetypeDef {
    pub wire_id: &'static str,
    pub label: &'static str,
    pub max_face: u8,
    pub max_hair: u8,
    pub max_bangs: u8,
    /// Whether the tips of the hair can have a color of their own.
    pub tips: bool,
    pub default_hair: u8,
    pub default_gear: u8,
    /// The gear this body can wear: its bit, and its name here.
    pub gear: &'static [(u8, &'static str)],
}

impl ArchetypeDef {
    fn gear_mask(&self) -> u8 {
        self.gear.iter().map(|(bit, _)| bit).sum()
    }
}

pub const PLAYABLE_ARCHETYPES: [ArchetypeDef; 6] = [
    ArchetypeDef {
        wire_id: "trooper_m",
        label: "Stellar Trooper (M)",
        max_face: 5,
        max_hair: 7,
        max_bangs: 0,
        tips: true,
        default_hair: 7,
        default_gear: 4,
        gear: &[
            (1, "Helmet"),
            (2, "Visor Glass"),
            (4, "Backpack"),
            (32, "Field Wear"),
        ],
    },
    ArchetypeDef {
        wire_id: "trooper_f",
        label: "Stellar Trooper (F)",
        max_face: 2,
        max_hair: 2,
        max_bangs: 1,
        tips: true,
        default_hair: 0,
        default_gear: 4,
        gear: &[
            (1, "Helmet"),
            (2, "Visor Glass"),
            (4, "Backpack"),
            (16, "Earrings"),
            (32, "Field Wear"),
        ],
    },
    ArchetypeDef {
        wire_id: "cyber_m",
        label: "Street Fighter (M)",
        max_face: 2,
        max_hair: 2,
        max_bangs: 3,
        tips: true,
        default_hair: 0,
        default_gear: 4 | 8 | 16,
        gear: &[
            (1, "Cyber Mask"),
            (2, "Mask Glass"),
            (4, "Backpack"),
            (8, "Jacket"),
            (16, "Belts & Bracers"),
            (32, "Field Wear"),
        ],
    },
    ArchetypeDef {
        wire_id: "cyber_f",
        label: "Street Fighter (F)",
        max_face: 4,
        max_hair: 2,
        max_bangs: 1,
        tips: true,
        default_hair: 0,
        default_gear: 4 | 8 | 16,
        gear: &[
            (1, "Cyber Mask"),
            (2, "Mask Glass"),
            (4, "Backpack"),
            (8, "Jacket"),
            (16, "Belts & Earrings"),
            (32, "Field Wear"),
        ],
    },
    ArchetypeDef {
        wire_id: "astra",
        label: "Stellar Girl Astra",
        max_face: 1,
        max_hair: 3,
        max_bangs: 1,
        tips: false,
        default_hair: 0,
        default_gear: 16,
        gear: &[
            (1, "Hood"),
            (2, "Alt Ornament"),
            (8, "Scarf"),
            (16, "Head Ornament"),
        ],
    },
    ArchetypeDef {
        wire_id: "celeste",
        label: "Stellar Girl Celeste",
        max_face: 1,
        max_hair: 2,
        max_bangs: 1,
        tips: false,
        default_hair: 0,
        default_gear: 8,
        gear: &[(8, "Over-Cloak")],
    },
];

pub const PRIMARY_COLOR_PRESETS: [(&str, &str); 8] = [
    ("Slate Blue", "365a82"),
    ("Carbon Black", "222832"),
    ("Orbital White", "cfd8e3"),
    ("Deep Crimson", "9c2b34"),
    ("Moss Green", "3e5e46"),
    ("Cobalt Core", "26498c"),
    ("Amethyst", "5d3880"),
    ("Rust Amber", "9b5b2a"),
];

pub const ACCENT_COLOR_PRESETS: [(&str, &str); 8] = [
    ("Ice Cyan", "33ddff"),
    ("Mint Signal", "38f09c"),
    ("Solar Gold", "ffbb38"),
    ("Plasma Red", "ff4655"),
    ("Neon Violet", "be64ff"),
    ("Azure Pulse", "4d8cff"),
    ("Laser Lime", "a4f038"),
    ("Arctic White", "e8f5ff"),
];

/// The outfits, with the suit color of each. The last takes the player's own.
const OUTFITS: [(&str, Option<&str>); 6] = [
    ("Standard", Some("365a82")),
    ("Stealth Dark", Some("242a34")),
    ("Deep Blue", Some("264c8f")),
    ("Crimson", Some("8f2a36")),
    ("Emerald", Some("2d6448")),
    ("Custom Trim", None),
];
/// The outfit that shows the player's own two colors.
const CUSTOM_OUTFIT: u8 = 5;
/// The trim of every other outfit.
const PLAIN_TRIM: &str = "b6cadc";

const HAIR_COLOR_LABELS: [&str; 12] = [
    "Obsidian", "Espresso", "Chestnut", "Auburn", "Copper", "Blonde", "Silver", "Frost", "Cyan",
    "Cobalt", "Violet", "Crimson",
];

const EYE_COLOR_LABELS: [&str; 12] = [
    "Brown",
    "Blue",
    "Green",
    "Gray",
    "Amber",
    "Violet",
    "Crimson",
    "Arcane",
    "Cosmic Nova",
    "Cosmic Nebula",
    "Cosmic Eclipse",
    "Cyber Synth",
];

/// Client-side validated copy of a `v1:...` character avatar profile.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct AvatarProfile {
    pub archetype_idx: usize,
    pub face: u8,
    pub hair: u8,
    pub bangs: u8,
    pub hair_color: u8,
    pub hair_tip: u8,
    pub eyes: u8,
    pub outfit: u8,
    pub gear: u8,
    pub primary_hex: String,
    pub accent_hex: String,
}

impl Default for AvatarProfile {
    fn default() -> Self {
        Self::default_for(1) // Trooper Female
    }
}

impl AvatarProfile {
    #[must_use]
    pub fn default_for(archetype_idx: usize) -> Self {
        let idx = archetype_idx.min(PLAYABLE_ARCHETYPES.len() - 1);
        let def = PLAYABLE_ARCHETYPES[idx];
        Self {
            archetype_idx: idx,
            face: 0,
            hair: def.default_hair,
            bangs: 0,
            hair_color: 1,
            hair_tip: 0,
            eyes: 1,
            outfit: 0,
            gear: def.default_gear,
            primary_hex: "365a82".to_string(),
            accent_hex: "33ddff".to_string(),
        }
    }

    #[must_use]
    pub fn archetype(&self) -> ArchetypeDef {
        PLAYABLE_ARCHETYPES[self.archetype_idx.min(PLAYABLE_ARCHETYPES.len() - 1)]
    }

    /// Clamp per-archetype fields after switching archetype.
    pub fn clamp_to_archetype(&mut self) {
        let def = self.archetype();
        self.face = self.face.min(def.max_face);
        self.hair = self.hair.min(def.max_hair);
        self.bangs = self.bangs.min(def.max_bangs);
        self.hair_color = self.hair_color.min(11);
        self.hair_tip = self.hair_tip.min(12);
        self.eyes = self.eyes.min(11);
        self.outfit = self.outfit.min(CUSTOM_OUTFIT);
        self.gear &= def.gear_mask();
    }

    /// The color of the suit: the outfit's, or the player's own in the custom one.
    #[must_use]
    pub fn suit_hex(&self) -> &str {
        OUTFITS
            .get(usize::from(self.outfit))
            .and_then(|(_, hex)| *hex)
            .unwrap_or(&self.primary_hex)
    }

    /// The color of its trim: a plain one, or the player's own in the custom outfit.
    #[must_use]
    pub fn trim_hex(&self) -> &str {
        if self.outfit == CUSTOM_OUTFIT {
            &self.accent_hex
        } else {
            PLAIN_TRIM
        }
    }

    /// Serialize into canonical `v1:...` wire format accepted by `+avatar/set`.
    #[must_use]
    pub fn to_wire(&self) -> String {
        let def = self.archetype();
        format!(
            "v1:a={};f={};h={};b={};hc={};ht={};e={};o={};g={};p={};x={}",
            def.wire_id,
            self.face.min(def.max_face),
            self.hair.min(def.max_hair),
            self.bangs.min(def.max_bangs),
            self.hair_color.min(11),
            self.hair_tip.min(12),
            self.eyes.min(11),
            self.outfit.min(CUSTOM_OUTFIT),
            self.gear & def.gear_mask(),
            self.primary_hex,
            self.accent_hex,
        )
    }

    /// Parse a canonical `v1:...` wire token string. `None` for what the server
    /// refuses to save.
    #[must_use]
    pub fn parse(raw: &str) -> Option<Self> {
        let trimmed = raw.trim();
        if trimmed.is_empty() || trimmed.len() > 160 {
            return None;
        }
        let body = match trimmed.strip_prefix("v1:") {
            Some(body) => body,
            None if trimmed.contains(':') => return None,
            None => trimmed,
        };
        let mut archetype_idx = 1; // Trooper Female
        let mut fields = Vec::new();
        for pair in body.split(';').map(str::trim).filter(|p| !p.is_empty()) {
            let (key, val) = pair.split_once('=')?;
            let (key, val) = (key.trim().to_ascii_lowercase(), val.trim());
            if key == "a" || key == "archetype" {
                archetype_idx = PLAYABLE_ARCHETYPES
                    .iter()
                    .position(|a| a.wire_id.eq_ignore_ascii_case(val))?;
            } else {
                fields.push((key, val));
            }
        }
        let mut prof = Self::default_for(archetype_idx);
        let def = prof.archetype();
        let index = |val: &str, max: u8| val.parse::<u8>().ok().filter(|n| *n <= max);
        let hex = |val: &str| {
            let clean = val.trim_start_matches('#');
            let ok = clean.len() == 6 && clean.bytes().all(|b| b.is_ascii_hexdigit());
            ok.then(|| clean.to_ascii_lowercase())
        };
        for (key, val) in fields {
            match key.as_str() {
                "f" | "face" => prof.face = index(val, def.max_face)?,
                "h" | "hair" => prof.hair = index(val, def.max_hair)?,
                "b" | "bangs" => prof.bangs = index(val, def.max_bangs)?,
                "hc" | "hair_color" => prof.hair_color = index(val, 11)?,
                "ht" | "hair_tip" => prof.hair_tip = index(val, 12)?,
                "e" | "eyes" => prof.eyes = index(val, 11)?,
                "o" | "outfit" => prof.outfit = index(val, CUSTOM_OUTFIT)?,
                "g" | "gear" => prof.gear = index(val, 63)?,
                "p" | "primary" => prof.primary_hex = hex(val)?,
                "x" | "accent" => prof.accent_hex = hex(val)?,
                _ => return None,
            }
        }
        prof.clamp_to_archetype();
        Some(prof)
    }
}

/// What people read when they look at this player, in its two parts. The server
/// sends both, and `look` prints the same two.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct LookParts {
    /// The game's line about the saved look.
    pub line: Option<String>,
    /// The description the player wrote, which comes below it.
    pub own: Option<String>,
}

impl LookParts {
    /// Both parts as text, each named, wrapped to `width` columns.
    #[must_use]
    pub fn rows(&self, width: usize) -> Vec<Line<'static>> {
        let head = Style::default()
            .fg(Color::Cyan)
            .add_modifier(Modifier::BOLD);
        let mut rows = vec![Line::from(Span::styled(
            "What people read when they look at you",
            head,
        ))];
        let line = self
            .line
            .as_deref()
            .unwrap_or("none, as you have no saved look.");
        let own = self.own.as_deref().unwrap_or("you have written none.");
        for (name, text) in [
            ("First, the game's line about your saved look: ", line),
            ("Below it, your own description: ", own),
        ] {
            let spans = [
                Span::styled(name, Style::default().fg(Color::DarkGray)),
                Span::raw(text.to_owned()),
            ];
            rows.extend(wrap_spans(&spans, width).into_iter().map(Line::from));
        }
        rows
    }
}

/// Outcome of handling a key inside [`AvatarModalState`].
#[derive(Debug, Default)]
pub struct AvatarKeyOutcome {
    pub consumed: bool,
    pub redraw: bool,
    pub commands: Vec<String>,
    pub close_notice: Option<String>,
    /// A line to put in the input box, not sent.
    pub prefill_input: Option<String>,
}

/// Interactive Character Avatar Customizer modal + live room avatar cache.
#[derive(Clone, Debug, Default)]
pub struct AvatarModalState {
    pub open: bool,
    pub self_id: Option<String>,
    pub saved_self: AvatarProfile,
    pub draft: AvatarProfile,
    pub room_avatars: HashMap<String, AvatarProfile>,
    /// `None` until the server has sent them.
    pub parts: Option<LookParts>,
    pub cursor: usize,
    pub rng_step: u64,
    pub status_line: String,
}

/// The rows above the gear: the body, the head and the colors.
const LOOK_ROWS: usize = 10;

impl AvatarModalState {
    /// Open the modal pre-loaded with the player's latest saved profile.
    pub fn open_modal(&mut self) {
        self.draft = self.saved_self.clone();
        self.cursor = 0;
        self.status_line.clear();
        self.open = true;
    }

    pub fn close_modal(&mut self) {
        self.open = false;
    }

    /// Clear all cached avatar state on character switch or reconnect (B-38).
    pub fn reset(&mut self) {
        self.open = false;
        self.self_id = None;
        self.saved_self = AvatarProfile::default();
        self.draft = AvatarProfile::default();
        self.room_avatars.clear();
        self.parts = None;
        self.cursor = 0;
        self.status_line.clear();
    }

    /// Take what a frame says of the two parts. A change brings the one that changed.
    fn take_parts(&mut self, data: &Value) {
        let text = |part: &Value| part.as_str().map(sanitize);
        if let Some(line) = data.get("self_line") {
            self.parts.get_or_insert_default().line = text(line);
        }
        if let Some(own) = data.get("self_description") {
            self.parts.get_or_insert_default().own = text(own);
        }
    }

    /// Apply a `"tacsim.avatar"` `Keyframe` payload.
    pub fn apply_keyframe(&mut self, data: &Value) {
        let Some(obj) = data.as_object() else {
            return;
        };
        self.self_id = obj.get("self_id").and_then(Value::as_str).map(sanitize);
        self.take_parts(data);
        if let Some(raw) = obj.get("self_avatar").and_then(Value::as_str)
            && let Some(parsed) = AvatarProfile::parse(raw)
        {
            self.saved_self = parsed.clone();
            if !self.open {
                self.draft = parsed;
            }
        } else {
            self.saved_self = AvatarProfile::default();
            if !self.open {
                self.draft = AvatarProfile::default();
            }
        }
        self.room_avatars.clear();
        if let Some(map) = obj.get("avatars").and_then(Value::as_object) {
            for (oid, val) in map {
                if let Some(raw) = val.as_str()
                    && let Some(parsed) = AvatarProfile::parse(raw)
                {
                    self.room_avatars.insert(sanitize(oid), parsed);
                }
            }
        }
    }

    /// Apply a `"tacsim.avatar"` `Delta` payload.
    pub fn apply_delta(&mut self, data: &Value) {
        self.take_parts(data);
        let Some(updates) = data.get("updates").and_then(Value::as_object) else {
            return;
        };
        for (oid, val) in updates {
            let clean_id = sanitize(oid);
            if val.is_null() {
                self.room_avatars.remove(&clean_id);
                if self.self_id.as_deref() == Some(clean_id.as_str()) {
                    self.saved_self = AvatarProfile::default();
                }
            } else if let Some(raw) = val.as_str()
                && let Some(parsed) = AvatarProfile::parse(raw)
            {
                if self.self_id.as_deref() == Some(clean_id.as_str()) {
                    self.saved_self = parsed.clone();
                }
                self.room_avatars.insert(clean_id, parsed);
            }
        }
    }

    /// Return `(suit color, trim color)` for the local player's avatar (if customized or loaded).
    #[must_use]
    pub fn self_tint_hex(&self) -> Option<(&str, &str)> {
        if self.self_id.is_none() && self.room_avatars.is_empty() && !self.open {
            return None;
        }
        let src = if self.open {
            &self.draft
        } else {
            &self.saved_self
        };
        Some((src.suit_hex(), src.trim_hex()))
    }

    /// Build a `(actor_id -> (suit color, trim color))` tint map for `PortWalkState`.
    #[must_use]
    pub fn room_tints(&self) -> HashMap<String, (String, String)> {
        self.room_avatars
            .iter()
            .map(|(k, p)| {
                (
                    k.clone(),
                    (p.suit_hex().to_owned(), p.trim_hex().to_owned()),
                )
            })
            .collect()
    }

    /// Handle a key press while the Avatar Customizer modal is open.
    pub fn handle_key(&mut self, key: Key) -> AvatarKeyOutcome {
        let mut out = AvatarKeyOutcome {
            consumed: true,
            redraw: true,
            ..Default::default()
        };
        match key {
            Key::Esc | Key::Char('q') => {
                self.open = false;
            }
            Key::Up | Key::Char('k') => {
                self.cursor = self.cursor.saturating_sub(1);
            }
            Key::Down | Key::Char('j') => {
                let last = LOOK_ROWS + self.draft.archetype().gear.len() - 1;
                self.cursor = (self.cursor + 1).min(last);
            }
            Key::Left | Key::Char('h') => self.step_field(-1),
            Key::Right | Key::Char('l' | ' ') => self.step_field(1),
            Key::Char('r' | 'R') => {
                self.randomize_draft();
                self.status_line = "Randomized look (press Enter or s to save).".to_string();
            }
            // The player's own words are written in the input box, as any other line is.
            Key::Char('d' | 'D') => {
                let own = self.parts.as_ref().and_then(|parts| parts.own.as_deref());
                let own = own.unwrap_or_default().replace('\n', " ");
                out.prefill_input = Some(format!("@desc me={own}"));
                self.open = false;
            }
            Key::Char('x' | 'X') => {
                self.draft = AvatarProfile::default();
                self.saved_self = self.draft.clone();
                out.commands.push("+avatar/reset".to_string());
                self.status_line = "Sent +avatar/reset.".to_string();
            }
            Key::Enter | Key::Char('s' | 'S') => {
                self.draft.clamp_to_archetype();
                let wire = self.draft.to_wire();
                self.saved_self = self.draft.clone();
                if let Some(ref sid) = self.self_id {
                    self.room_avatars.insert(sid.clone(), self.draft.clone());
                }
                out.commands.push(format!("+avatar/set {wire}"));
                out.close_notice = Some(format!("Saved avatar: {}", self.draft.archetype().label));
                self.open = false;
            }
            _ => {}
        }
        out
    }

    fn step_field(&mut self, delta: i8) {
        let def = self.draft.archetype();
        let wrap = |cur: u8, max: u8, d: i8| -> u8 {
            let span = u16::from(max) + 1;
            if span <= 1 {
                return 0;
            }
            let c = u16::from(cur.min(max));
            let next = if d >= 0 {
                (c + 1) % span
            } else {
                (c + span - 1) % span
            };
            u8::try_from(next).unwrap_or(0)
        };
        match self.cursor {
            0 => {
                let len = PLAYABLE_ARCHETYPES.len();
                self.draft.archetype_idx = if delta >= 0 {
                    (self.draft.archetype_idx + 1) % len
                } else {
                    (self.draft.archetype_idx + len - 1) % len
                };
                let next_def = self.draft.archetype();
                self.draft.gear = next_def.default_gear;
                if self.draft.hair == 0 {
                    self.draft.hair = next_def.default_hair;
                }
                self.draft.clamp_to_archetype();
            }
            1 => self.draft.face = wrap(self.draft.face, def.max_face, delta),
            2 => self.draft.hair = wrap(self.draft.hair, def.max_hair, delta),
            3 => self.draft.bangs = wrap(self.draft.bangs, def.max_bangs, delta),
            4 => self.draft.hair_color = wrap(self.draft.hair_color, 11, delta),
            5 if def.tips => self.draft.hair_tip = wrap(self.draft.hair_tip, 12, delta),
            5 => {}
            6 => self.draft.eyes = wrap(self.draft.eyes, 11, delta),
            7 => self.draft.outfit = wrap(self.draft.outfit, 5, delta),
            8 => {
                let cur = PRIMARY_COLOR_PRESETS
                    .iter()
                    .position(|(_, h)| h.eq_ignore_ascii_case(&self.draft.primary_hex))
                    .unwrap_or(0);
                let len = PRIMARY_COLOR_PRESETS.len();
                let next = if delta >= 0 {
                    (cur + 1) % len
                } else {
                    (cur + len - 1) % len
                };
                self.draft.primary_hex = PRIMARY_COLOR_PRESETS[next].1.to_string();
                // Only this outfit shows the player's own colors.
                self.draft.outfit = CUSTOM_OUTFIT;
            }
            9 => {
                let cur = ACCENT_COLOR_PRESETS
                    .iter()
                    .position(|(_, h)| h.eq_ignore_ascii_case(&self.draft.accent_hex))
                    .unwrap_or(0);
                let len = ACCENT_COLOR_PRESETS.len();
                let next = if delta >= 0 {
                    (cur + 1) % len
                } else {
                    (cur + len - 1) % len
                };
                self.draft.accent_hex = ACCENT_COLOR_PRESETS[next].1.to_string();
                self.draft.outfit = CUSTOM_OUTFIT;
            }
            row => {
                if let Some(&(bit, _)) = def.gear.get(row - LOOK_ROWS) {
                    self.draft.gear ^= bit;
                }
            }
        }
    }

    fn randomize_draft(&mut self) {
        self.rng_step = self
            .rng_step
            .wrapping_mul(6_364_136_223_846_793_005)
            .wrapping_add(1_442_695_040_888_963_407);
        let s = self.rng_step;
        let arch_idx = (s as usize) % PLAYABLE_ARCHETYPES.len();
        let def = PLAYABLE_ARCHETYPES[arch_idx];
        self.draft = AvatarProfile {
            archetype_idx: arch_idx,
            face: ((s >> 8) as u8) % (def.max_face + 1),
            hair: ((s >> 16) as u8) % (def.max_hair + 1),
            bangs: ((s >> 24) as u8) % (def.max_bangs + 1),
            hair_color: ((s >> 32) as u8) % 12,
            hair_tip: ((s >> 40) as u8) % 13,
            eyes: ((s >> 44) as u8) % 12,
            outfit: ((s >> 48) as u8) % 6,
            gear: (((s >> 52) as u8) & 63) | (def.default_gear & 4),
            primary_hex: PRIMARY_COLOR_PRESETS[((s >> 56) as usize) % PRIMARY_COLOR_PRESETS.len()]
                .1
                .to_string(),
            accent_hex: ACCENT_COLOR_PRESETS[((s >> 60) as usize) % ACCENT_COLOR_PRESETS.len()]
                .1
                .to_string(),
        };
        self.draft.clamp_to_archetype();
    }

    /// Draw the centered Character Avatar Customizer modal.
    pub fn draw(&self, frame: &mut Frame<'_>, area: Rect) {
        if !self.open || area.width < 4 || area.height < 3 {
            return;
        }
        if area.width < 40 || area.height < 16 {
            frame.render_widget(Clear, area);
            let block = Block::default()
                .borders(Borders::ALL)
                .border_style(Style::default().fg(Color::Cyan))
                .title(" Avatar Customizer ");
            let inner = block.inner(area);
            frame.render_widget(block, area);
            frame.render_widget(
                Paragraph::new(Line::from(Span::styled(
                    "Esc: close — resize window to view",
                    Style::default().fg(Color::Yellow),
                )))
                .wrap(Wrap { trim: true }),
                inner,
            );
            return;
        }
        // The spec is up to 80 characters long.
        let w = area.width.min(84);
        let h = area.height.min(30);
        let popup = Rect {
            x: area.x + (area.width.saturating_sub(w)) / 2,
            y: area.y + (area.height.saturating_sub(h)) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, popup);
        let block = Block::default()
            .borders(Borders::ALL)
            .border_style(Style::default().fg(Color::Cyan))
            .title(" Character Avatar Customizer (+avatar) ");
        let inner = block.inner(popup);
        frame.render_widget(block, popup);

        let parts = self
            .parts
            .as_ref()
            .map_or_else(Vec::new, |parts| parts.rows(usize::from(inner.width)));
        // The rows to change keep eight lines on a short terminal, and scroll there.
        let parts_height = u16::try_from(parts.len())
            .unwrap_or(u16::MAX)
            .min(inner.height.saturating_sub(10));
        let [body_area, parts_area, footer_area] = Layout::vertical([
            Constraint::Min(0),
            Constraint::Length(parts_height),
            Constraint::Length(2),
        ])
        .areas(inner);
        frame.render_widget(Paragraph::new(parts), parts_area);

        let def = self.draft.archetype();
        let hair_lbl = HAIR_COLOR_LABELS
            .get(usize::from(self.draft.hair_color))
            .copied()
            .unwrap_or("Custom");
        let tip_lbl = if !def.tips || self.draft.hair_tip == 0 {
            "None"
        } else {
            HAIR_COLOR_LABELS
                .get(usize::from(self.draft.hair_tip - 1))
                .copied()
                .unwrap_or("Tint")
        };
        let eye_lbl = EYE_COLOR_LABELS
            .get(usize::from(self.draft.eyes))
            .copied()
            .unwrap_or("Amber");
        let prim_lbl = PRIMARY_COLOR_PRESETS
            .iter()
            .find(|(_, h)| h.eq_ignore_ascii_case(&self.draft.primary_hex))
            .map_or("Custom", |(l, _)| *l);
        let acc_lbl = ACCENT_COLOR_PRESETS
            .iter()
            .find(|(_, h)| h.eq_ignore_ascii_case(&self.draft.accent_hex))
            .map_or("Custom", |(l, _)| *l);
        let outfit_lbl = OUTFITS
            .get(usize::from(self.draft.outfit))
            .map_or("Custom Trim", |(l, _)| *l);

        let rows: Vec<(String, String)> = vec![
            ("Archetype".into(), format!("< {} >", def.label)),
            (
                "Face / Skin".into(),
                format!("< {} / {} >", self.draft.face + 1, def.max_face + 1),
            ),
            (
                "Hairstyle".into(),
                format!("< {} / {} >", self.draft.hair + 1, def.max_hair + 1),
            ),
            (
                "Bangs".into(),
                format!("< {} / {} >", self.draft.bangs + 1, def.max_bangs + 1),
            ),
            ("Hair Color".into(), format!("< {hair_lbl} >")),
            ("Hair Tips".into(), format!("< {tip_lbl} >")),
            ("Eye Color".into(), format!("< {eye_lbl} >")),
            ("Outfit".into(), format!("< {outfit_lbl} >")),
            (
                "Suit Primary".into(),
                format!("< {prim_lbl} (#{}) >", self.draft.primary_hex),
            ),
            (
                "Suit Accent".into(),
                format!("< {acc_lbl} (#{}) >", self.draft.accent_hex),
            ),
        ];

        let mut lines: Vec<Line<'static>> = Vec::with_capacity(LOOK_ROWS + def.gear.len());
        for (idx, (k, v)) in rows.into_iter().enumerate() {
            let sel = idx == self.cursor;
            let st = if sel {
                Style::default()
                    .fg(Color::Yellow)
                    .add_modifier(Modifier::BOLD)
            } else {
                Style::default().fg(Color::White)
            };
            let prefix = if sel { "> " } else { "  " };
            lines.push(Line::from(Span::styled(format!("{prefix}{k:<16} {v}"), st)));
        }
        for (gi, &(bit, name)) in def.gear.iter().enumerate() {
            let idx = LOOK_ROWS + gi;
            let sel = idx == self.cursor;
            let on = (self.draft.gear & bit) != 0;
            let check = if on { "[x]" } else { "[ ]" };
            let st = if sel {
                Style::default()
                    .fg(Color::Green)
                    .add_modifier(Modifier::BOLD)
            } else if on {
                Style::default().fg(Color::Cyan)
            } else {
                Style::default().fg(Color::DarkGray)
            };
            let prefix = if sel { "> " } else { "  " };
            lines.push(Line::from(Span::styled(
                format!("{prefix}Gear: {check} {name}"),
                st,
            )));
        }

        let max_rows = usize::from(body_area.height);
        let start = if self.cursor >= max_rows {
            self.cursor + 1 - max_rows
        } else {
            0
        };
        let visible: Vec<Line<'static>> = lines.into_iter().skip(start).take(max_rows).collect();
        frame.render_widget(Paragraph::new(visible), body_area);

        let wire_preview = if self.status_line.is_empty() {
            format!("Spec: {}", self.draft.to_wire())
        } else {
            self.status_line.clone()
        };
        let footer = vec![
            Line::from(Span::styled(
                wire_preview,
                Style::default().fg(Color::DarkGray),
            )),
            Line::from(Span::styled(
                "Arrows change  r random  x reset  d describe  Enter save  Esc close",
                Style::default().fg(Color::Cyan),
            )),
        ];
        frame.render_widget(Paragraph::new(footer), footer_area);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn avatar_profile_wire_round_trip_and_keyframe_delta_sync() {
        let mut modal = AvatarModalState::default();
        modal.apply_keyframe(&json!({
            "schema_version": 1,
            "self_id": "#42",
            "self_avatar": "v1:a=astra;f=1;h=2;b=1;hc=5;ht=2;e=3;o=4;g=16;p=a8323c;x=f0b83c",
            "avatars": {
                "#42": "v1:a=astra;f=1;h=2;b=1;hc=5;ht=2;e=3;o=4;g=16;p=a8323c;x=f0b83c",
                "#77": "v1:a=cyber_m;f=0;h=1;b=2;hc=0;ht=0;e=1;o=0;g=28;p=2e8b57;x=5ce6a0"
            }
        }));
        assert_eq!(modal.saved_self.archetype().wire_id, "astra");
        assert_eq!(modal.saved_self.primary_hex, "a8323c");
        assert_eq!(modal.room_avatars.len(), 2);

        modal.open_modal();
        // Step archetype from astra (4) -> celeste (5) and save
        let _ = modal.handle_key(Key::Right);
        let save = modal.handle_key(Key::Enter);
        assert!(!modal.open);
        assert_eq!(save.commands.len(), 1);
        assert!(save.commands[0].starts_with("+avatar/set v1:a=celeste;"));

        // Delta clears #77
        modal.apply_delta(&json!({
            "updates": { "#77": null }
        }));
        assert!(!modal.room_avatars.contains_key("#77"));
    }

    /// CL.14a: the sample of looks that the server's tests, the web's and Unity's read too.
    #[test]
    fn the_pickers_and_the_tints_are_those_of_the_sample_of_looks() {
        let sample: Value =
            serde_json::from_str(include_str!("../../../../web/src/lib/fixtures/looks.json"))
                .expect("the sample is JSON");
        let rows = |list: &str| sample[list].as_array().expect("a list").clone();
        let column = |list: &str, key: &str| -> Vec<Value> {
            rows(list).iter().map(|row| row[key].clone()).collect()
        };
        assert_eq!(rows("bodies").len(), PLAYABLE_ARCHETYPES.len());
        for (body, def) in rows("bodies").iter().zip(PLAYABLE_ARCHETYPES) {
            let gear: serde_json::Map<String, Value> = def
                .gear
                .iter()
                .map(|(bit, name)| (bit.to_string(), json!(name)))
                .collect();
            let ours = json!({
                "id": def.wire_id,
                "max_face": def.max_face,
                "max_hair": def.max_hair,
                "max_bangs": def.max_bangs,
                "tips": def.tips,
                "first_hair": def.default_hair,
                "first_gear": def.default_gear,
                "gear": gear,
            });
            assert_eq!(body, &ours);
        }
        assert_eq!(column("hair", "name"), HAIR_COLOR_LABELS);
        assert_eq!(column("eyes", "name"), EYE_COLOR_LABELS);
        assert_eq!(column("outfits", "name"), OUTFITS.map(|(name, _)| name));
        assert_eq!(column("outfits", "hex"), OUTFITS.map(|(_, hex)| json!(hex)));
        for (list, ours) in [
            ("suit_colors", PRIMARY_COLOR_PRESETS),
            ("trim_colors", ACCENT_COLOR_PRESETS),
        ] {
            assert_eq!(column(list, "name"), ours.map(|(name, _)| name));
            assert_eq!(column(list, "hex"), ours.map(|(_, hex)| hex));
        }

        let mut modal = AvatarModalState::default();
        for look in rows("looks") {
            let saved = look["saved"].as_str().expect("saved");
            let read = AvatarProfile::parse(saved).expect("a saved look reads");
            assert_eq!(read.to_wire(), saved);
            modal.apply_keyframe(&json!({
                "self_id": "#1", "self_avatar": saved, "avatars": { "#2": saved },
            }));
            let color = |of: &str| look["picture"][of].as_str().expect("a color");
            let (suit, trim) = (color("suit"), color("trim"));
            assert_eq!(modal.self_tint_hex(), Some((suit, trim)), "{saved}");
            let theirs = &modal.room_tints()["#2"];
            assert_eq!(
                (theirs.0.as_str(), theirs.1.as_str()),
                (suit, trim),
                "{saved}"
            );
        }
        for refused in rows("refused") {
            let raw = refused.as_str().expect("text");
            assert_eq!(AvatarProfile::parse(raw), None, "{raw}");
        }
    }

    /// CL.14a: a color picked here is one that the others see, and a gear row is one that the body has.
    #[test]
    fn a_color_picked_is_worn_and_a_body_offers_only_its_own_gear() {
        let mut modal = AvatarModalState::default();
        modal.open_modal();
        modal.cursor = 8;
        let _ = modal.handle_key(Key::Right);
        assert_eq!(modal.self_tint_hex().map(|(suit, _)| suit), Some("222832"));
        let save = modal.handle_key(Key::Enter);
        assert!(save.commands[0].contains(";o=5;"), "{:?}", save.commands);

        for _ in 0..200 {
            modal.randomize_draft();
            let def = modal.draft.archetype();
            assert_eq!(modal.draft.gear & !def.gear_mask(), 0, "{}", def.wire_id);
        }
        // Down to the last row and past it: a body with one piece of gear has eleven rows.
        modal.draft = AvatarProfile::default_for(5);
        for _ in 0..20 {
            let _ = modal.handle_key(Key::Down);
        }
        assert_eq!(modal.cursor, 10);
        let _ = modal.handle_key(Key::Right);
        assert_eq!(modal.draft.gear, 0);
        // Its hair has one color, so its row of tips has no other to offer. What was picked for
        // another body stays in the look, and shows again there.
        modal.open = true;
        modal.draft.hair_tip = 5;
        modal.cursor = 5;
        let _ = modal.handle_key(Key::Right);
        assert_eq!(modal.draft.hair_tip, 5);
        let shown = |modal: &AvatarModalState| {
            let mut term = ratatui::Terminal::new(ratatui::backend::TestBackend::new(120, 40))
                .expect("a terminal");
            term.draw(|frame| modal.draw(frame, frame.area()))
                .expect("a frame");
            term.backend().to_string()
        };
        assert!(!shown(&modal).contains("Copper"), "{}", shown(&modal));
        modal.draft.archetype_idx = 1;
        assert!(shown(&modal).contains("Copper"), "{}", shown(&modal));
        modal.draft = AvatarProfile::default_for(5);
        // The first body has no plain hair: it starts with its own style, as it does elsewhere.
        modal.cursor = 0;
        let _ = modal.handle_key(Key::Right);
        assert_eq!((modal.draft.archetype_idx, modal.draft.hair), (0, 7));
    }

    #[test]
    fn b38_reset_clears_character_state_and_small_terminal_draws() {
        let mut modal = AvatarModalState::default();
        modal.apply_keyframe(&json!({
            "self_id": "#42",
            "self_avatar": "v1:a=astra;p=a8323c;x=f0b83c",
            "avatars": { "#42": "v1:a=astra;p=a8323c;x=f0b83c" }
        }));
        assert_eq!(modal.saved_self.archetype().wire_id, "astra");
        modal.open_modal();

        // Character switch reset wipes all prior state
        modal.reset();
        assert!(!modal.open);
        assert!(modal.self_id.is_none());
        assert!(modal.room_avatars.is_empty());
        assert_eq!(modal.saved_self, AvatarProfile::default());

        // Keyframe with null self_avatar resets saved_self back to default
        modal.apply_keyframe(&json!({
            "self_id": "#99",
            "self_avatar": null,
            "avatars": {}
        }));
        assert_eq!(modal.saved_self, AvatarProfile::default());

        // B-145: short terminal still renders a visible close hint
        modal.open_modal();
        let backend = ratatui::backend::TestBackend::new(28, 6);
        let mut terminal = ratatui::Terminal::new(backend).expect("term");
        terminal
            .draw(|f| modal.draw(f, f.area()))
            .expect("draw tiny avatar modal");
        let text: String = terminal
            .backend()
            .buffer()
            .content()
            .iter()
            .map(ratatui::buffer::Cell::symbol)
            .collect();
        assert!(
            text.contains("Esc"),
            "compact fallback must render Esc hint: {text}"
        );
    }
}
