//! **Character Avatar Customizer Modal & `tacsim.avatar` Sync** (Wave N).
//!
//! Mirrors `crates/tacsim/src/avatar.rs` playable archetypes, per-archetype
//! face/hair/bangs bounds, color palettes, 6 modular gear toggles, and the
//! canonical `v1:...` wire string emitted via `+avatar/set` / `+avatar/reset`.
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
    pub default_hair: u8,
    pub default_gear: u8,
}

pub const PLAYABLE_ARCHETYPES: [ArchetypeDef; 6] = [
    ArchetypeDef {
        wire_id: "trooper_m",
        label: "Stellar Trooper (M)",
        max_face: 5,
        max_hair: 7,
        max_bangs: 0,
        default_hair: 7,
        default_gear: 4,
    },
    ArchetypeDef {
        wire_id: "trooper_f",
        label: "Stellar Trooper (F)",
        max_face: 2,
        max_hair: 2,
        max_bangs: 1,
        default_hair: 0,
        default_gear: 4,
    },
    ArchetypeDef {
        wire_id: "cyber_m",
        label: "Street Fighter (M)",
        max_face: 2,
        max_hair: 2,
        max_bangs: 3,
        default_hair: 0,
        default_gear: 4 | 8 | 16,
    },
    ArchetypeDef {
        wire_id: "cyber_f",
        label: "Street Fighter (F)",
        max_face: 4,
        max_hair: 2,
        max_bangs: 1,
        default_hair: 0,
        default_gear: 4 | 8 | 16,
    },
    ArchetypeDef {
        wire_id: "astra",
        label: "Stellar Girl Astra",
        max_face: 1,
        max_hair: 3,
        max_bangs: 1,
        default_hair: 0,
        default_gear: 16,
    },
    ArchetypeDef {
        wire_id: "celeste",
        label: "Stellar Girl Celeste",
        max_face: 1,
        max_hair: 2,
        max_bangs: 1,
        default_hair: 0,
        default_gear: 8,
    },
];

pub const PRIMARY_COLOR_PRESETS: [(&str, &str); 8] = [
    ("Cobalt", "365a82"),
    ("Signal Orange", "d46a34"),
    ("Emerald", "2e8b57"),
    ("Crimson", "a8323c"),
    ("Slate", "525c6b"),
    ("Ochre", "b88a28"),
    ("Indigo", "4d448f"),
    ("Pearl", "c8d2dc"),
];

pub const ACCENT_COLOR_PRESETS: [(&str, &str); 8] = [
    ("Cyan", "33ddff"),
    ("Amber", "f0b83c"),
    ("Mint", "5ce6a0"),
    ("Coral", "ff6655"),
    ("Violet", "b07aff"),
    ("Silver", "dce6f2"),
    ("Lime", "9ae63e"),
    ("Rose", "ff70b8"),
];

pub const GEAR_BITS: [(u8, &str); 6] = [
    (1, "Helmet / Hood"),
    (2, "Visor / Mask"),
    (4, "Backpack"),
    (8, "Jacket / Overcoat"),
    (16, "Head / Belt Accessories"),
    (32, "Shoulder Rig"),
];

const HAIR_COLOR_LABELS: [&str; 12] = [
    "Raven", "Chestnut", "Auburn", "Copper", "Honey", "Blonde", "Platinum", "Silver", "Cobalt",
    "Crimson", "Emerald", "Violet",
];

const EYE_COLOR_LABELS: [&str; 12] = [
    "Amber", "Ice Blue", "Emerald", "Hazel", "Obsidian", "Silver", "Gold", "Violet", "Ruby",
    "Teal", "Copper", "Cyan",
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
        self.outfit = self.outfit.min(5);
        self.gear &= 63;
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
            self.outfit.min(5),
            self.gear & 63,
            self.primary_hex,
            self.accent_hex,
        )
    }

    /// Parse a canonical `v1:...` wire token string.
    #[must_use]
    pub fn parse(raw: &str) -> Option<Self> {
        let trimmed = raw.trim();
        let body = trimmed.strip_prefix("v1:").unwrap_or(trimmed);
        let mut prof = Self::default();
        let mut arch_set = false;
        let mut hair_set = false;
        let mut gear_set = false;
        for pair in body.split(';') {
            let Some((k, v)) = pair.trim().split_once('=') else {
                continue;
            };
            let key = k.trim().to_ascii_lowercase();
            let val = v.trim();
            match key.as_str() {
                "a" | "archetype" => {
                    if let Some(idx) = PLAYABLE_ARCHETYPES
                        .iter()
                        .position(|a| a.wire_id.eq_ignore_ascii_case(val))
                    {
                        prof.archetype_idx = idx;
                        arch_set = true;
                    }
                }
                "f" | "face" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.face = n;
                    }
                }
                "h" | "hair" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.hair = n;
                        hair_set = true;
                    }
                }
                "b" | "bangs" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.bangs = n;
                    }
                }
                "hc" | "hair_color" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.hair_color = n;
                    }
                }
                "ht" | "hair_tip" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.hair_tip = n;
                    }
                }
                "e" | "eyes" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.eyes = n;
                    }
                }
                "o" | "outfit" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.outfit = n;
                    }
                }
                "g" | "gear" => {
                    if let Ok(n) = val.parse::<u8>() {
                        prof.gear = n;
                        gear_set = true;
                    }
                }
                "p" | "primary" => {
                    let clean = val.trim_start_matches('#');
                    if clean.len() == 6 && clean.bytes().all(|b| b.is_ascii_hexdigit()) {
                        prof.primary_hex = clean.to_ascii_lowercase();
                    }
                }
                "x" | "accent" => {
                    let clean = val.trim_start_matches('#');
                    if clean.len() == 6 && clean.bytes().all(|b| b.is_ascii_hexdigit()) {
                        prof.accent_hex = clean.to_ascii_lowercase();
                    }
                }
                _ => {}
            }
        }
        if arch_set {
            let def = prof.archetype();
            if !hair_set {
                prof.hair = def.default_hair;
            }
            if !gear_set {
                prof.gear = def.default_gear;
            }
        }
        prof.clamp_to_archetype();
        Some(prof)
    }
}

/// Outcome of handling a key inside [`AvatarModalState`].
#[derive(Debug, Default)]
pub struct AvatarKeyOutcome {
    pub consumed: bool,
    pub redraw: bool,
    pub commands: Vec<String>,
    pub close_notice: Option<String>,
}

/// Interactive Character Avatar Customizer modal + live room avatar cache.
#[derive(Clone, Debug, Default)]
pub struct AvatarModalState {
    pub open: bool,
    pub self_id: Option<String>,
    pub saved_self: AvatarProfile,
    pub draft: AvatarProfile,
    pub room_avatars: HashMap<String, AvatarProfile>,
    pub cursor: usize,
    pub rng_step: u64,
    pub status_line: String,
}

const TOTAL_ROWS: usize = 16; // 0..9 appearance + 10..15 gear toggles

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
        self.cursor = 0;
        self.status_line.clear();
    }

    /// Apply a `"tacsim.avatar"` `Keyframe` payload.
    pub fn apply_keyframe(&mut self, data: &Value) {
        let Some(obj) = data.as_object() else {
            return;
        };
        self.self_id = obj.get("self_id").and_then(Value::as_str).map(sanitize);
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

    /// Return `(primary_hex, accent_hex)` for the local player's avatar (if customized or loaded).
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
        Some((src.primary_hex.as_str(), src.accent_hex.as_str()))
    }

    /// Build a `(actor_id -> (primary_hex, accent_hex))` tint map for `PortWalkState`.
    #[must_use]
    pub fn room_tints(&self) -> HashMap<String, (String, String)> {
        self.room_avatars
            .iter()
            .map(|(k, p)| (k.clone(), (p.primary_hex.clone(), p.accent_hex.clone())))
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
                self.cursor = (self.cursor + 1).min(TOTAL_ROWS - 1);
            }
            Key::Left | Key::Char('h') => self.step_field(-1),
            Key::Right | Key::Char('l' | ' ') => self.step_field(1),
            Key::Char('r' | 'R') => {
                self.randomize_draft();
                self.status_line = "Randomized look (press Enter or s to save).".to_string();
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
                self.draft.clamp_to_archetype();
            }
            1 => self.draft.face = wrap(self.draft.face, def.max_face, delta),
            2 => self.draft.hair = wrap(self.draft.hair, def.max_hair, delta),
            3 => self.draft.bangs = wrap(self.draft.bangs, def.max_bangs, delta),
            4 => self.draft.hair_color = wrap(self.draft.hair_color, 11, delta),
            5 => self.draft.hair_tip = wrap(self.draft.hair_tip, 12, delta),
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
            }
            row @ 10..=15 => {
                if let Some(&(bit, _)) = GEAR_BITS.get(row - 10) {
                    self.draft.gear ^= bit;
                }
            }
            _ => {}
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
        let w = area.width.min(72);
        let h = area.height.min(25);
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

        let [body_area, footer_area] =
            Layout::vertical([Constraint::Min(0), Constraint::Length(2)]).areas(inner);

        let def = self.draft.archetype();
        let hair_lbl = HAIR_COLOR_LABELS
            .get(usize::from(self.draft.hair_color))
            .copied()
            .unwrap_or("Custom");
        let tip_lbl = if self.draft.hair_tip == 0 {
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
            (
                "Outfit Variant".into(),
                format!("< {} / 6 >", self.draft.outfit + 1),
            ),
            (
                "Suit Primary".into(),
                format!("< {prim_lbl} (#{}) >", self.draft.primary_hex),
            ),
            (
                "Suit Accent".into(),
                format!("< {acc_lbl} (#{}) >", self.draft.accent_hex),
            ),
        ];

        let mut lines: Vec<Line<'static>> = Vec::with_capacity(TOTAL_ROWS + 1);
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
        for (gi, &(bit, name)) in GEAR_BITS.iter().enumerate() {
            let idx = 10 + gi;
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
                "Up/Down: field  Left/Right/Space: change  r: random  x: reset  Enter/s: save  Esc: close",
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
