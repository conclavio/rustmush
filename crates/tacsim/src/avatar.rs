//! **Server-synced 3D character avatar customization** (`+avatar`, `tacsim.avatar`).
//!
//! Stores each player's compact, validated appearance spec on their character
//! object (`tacsim:avatar`) so their chosen archetype, face, hairstyle, hair
//! color, eyes, outfit palette, gear toggles, and suit trim colors persist
//! across sessions and are visible to other players in both Unity and Web 3D
//! clients.
//!
//! Supported playable archetypes (6 PC rigs; Techwear Girl stays NPC-only):
//! - `trooper_m` (Stellar Trooper Male)
//! - `trooper_f` (Stellar Trooper Female)
//! - `cyber_m` (Street Fighter Male)
//! - `cyber_f` (Street Fighter Female)
//! - `astra` (Stellar Girl Astra)
//! - `celeste` (Stellar Girl Celeste)
//!
//! Synchronization uses the dedicated `"tacsim.avatar"` panel feed (pulled on
//! room entry via `PanelSubscribe`, and pushed live as `Delta` frames when an
//! occupant updates their avatar or enters a room) so `RoomView.ambient` stays
//! well inside its 8-key / 2,048-byte budget regardless of room crowd size.
//!
//! **What a look means in the fiction** (doc 53, Q-53-18): it is what the
//! character looks like, and no more. [`AvatarSpec::line`] says it in words, and
//! `look` shows that line above the description the player wrote. No uniform,
//! rank or faction color is offered, and no NPC and no rule reads a look. The
//! player's own keyframe carries both parts, as `self_line` and
//! `self_description`; nobody else's does.
//!
//! `web/src/lib/fixtures/looks.json` is the one sample of looks. The tests here
//! and those of the web, Unity and terminal clients all read it, so what one
//! draws is what the others draw and what the line says.

use std::sync::Arc;

use mush_core::module::{EventHook, HookPoint, ModError, Registrar, WorldEventKind};
use mush_core::{
    ArgShape, Attr, Audience, CmdError, CommandSpec, Ctx, Flags, HookReadContext, ObjId, ObjKind,
    PanelFeedHandle, Powers, QueryHandler, World, WorldEvent, WorldObserver, perm,
};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde_json::{Map, Value, json};
use smol_str::SmolStr;

/// Character attribute holding the validated canonical `v1:...` avatar spec. It
/// is in the game's own namespace, so that no lock can take a look as evidence,
/// and no script either, but for an owner who may examine the player. The name is
/// private, with everything here that reads it.
const AVATAR_ATTR: &str = "tacsim:avatar";

/// Panel feed carrying room occupant avatar profiles (keyframe on subscribe,
/// delta on `+avatar/set`, `+avatar/reset`, and player room entry).
pub const AVATAR_FEED: &str = "tacsim.avatar";

/// Player verb for inspecting, updating, or resetting a 3D avatar profile.
pub const AVATAR_VERB: &str = "+avatar";

/// Schema version stamped on `tacsim.avatar` panel frames.
pub const AVATAR_SCHEMA_VERSION: u32 = 1;

/// Hard byte cap on a single serialized avatar spec string.
pub const MAX_AVATAR_SPEC_BYTES: usize = 160;

/// Maximum occupant entries emitted in one `tacsim.avatar` keyframe.
pub const MAX_ROOM_AVATARS: usize = 48;

/// Help text for `+avatar`.
pub const AVATAR_HELP: &str = "+avatar                           -- What people see when they look at you: the game's line about your saved look, and your own description.\n\
+avatar/set <spec>                -- Save a look and show it to the room. The avatar window of your client writes the spec.\n\
+avatar/reset                     -- Forget your saved look, and the game's line about it.\n\
@desc me=<text>                   -- Write your own description, which people read below the line.\n\
See \"help appearance\".";

const DEFAULT_PRIMARY_HEX: &str = "365a82";
const DEFAULT_ACCENT_HEX: &str = "33ddff";
const MAX_HAIR_COLOR_INDEX: u8 = 11;
const MAX_HAIR_TIP_INDEX: u8 = 12;
const MAX_EYE_INDEX: u8 = 11;
const MAX_OUTFIT_INDEX: u8 = 5;
const MAX_GEAR_MASK: u8 = 63;

const HEADGEAR: u8 = 1;
const VISOR: u8 = 1 << 1;
const BACKPACK: u8 = 1 << 2;
const OUTER_LAYER: u8 = 1 << 3;
const ACCESSORIES: u8 = 1 << 4;
const WEATHERED: u8 = 1 << 5;

/// The outfit that takes the player's own two colors.
const CUSTOM_OUTFIT: u8 = MAX_OUTFIT_INDEX;
/// The suit color of every other outfit.
const OUTFIT_HEX: [&str; CUSTOM_OUTFIT as usize] =
    ["365a82", "242a34", "264c8f", "8f2a36", "2d6448"];

/// The colors of hair, and of its tips, in the line's words.
const HAIR_WORDS: [&str; MAX_HAIR_COLOR_INDEX as usize + 1] = [
    "black",
    "dark brown",
    "chestnut",
    "auburn",
    "copper",
    "blonde",
    "silver",
    "white",
    "cyan",
    "blue",
    "violet",
    "crimson",
];

/// The colors of eyes. The last five are patterns that the clients draw in colors
/// of their own, so the words for them name none.
const EYE_WORDS: [&str; MAX_EYE_INDEX as usize + 1] = [
    "brown",
    "blue",
    "green",
    "gray",
    "amber",
    "violet",
    "crimson",
    "glowing",
    "starlit",
    "starlit",
    "starlit",
    "artificial",
];

/// Plain color names. A color a player mixed is called by the nearest.
const COLOR_WORDS: [(&str, u32); 26] = [
    ("black", 0x1a_1c_20),
    ("dark gray", 0x40_46_50),
    ("gray", 0x80_86_8e),
    ("light gray", 0xb4_ba_c4),
    ("white", 0xf0_f4_f8),
    ("dark red", 0x8c_28_34),
    ("red", 0xe8_38_40),
    ("pink", 0xff_80_b8),
    ("orange", 0xe8_78_30),
    ("brown", 0x7a_4a_28),
    ("tan", 0xc8_a8_78),
    ("gold", 0xf4_b8_38),
    ("yellow", 0xf0_e8_40),
    ("olive", 0x70_74_30),
    ("lime green", 0xa4_f0_38),
    ("green", 0x30_a8_50),
    ("dark green", 0x30_60_48),
    ("mint green", 0x50_ec_a0),
    ("teal", 0x18_90_90),
    ("cyan", 0x33_dd_ff),
    ("light blue", 0x90_c0_f8),
    ("blue", 0x3c_78_f0),
    ("steel blue", 0x36_5a_82),
    ("dark blue", 0x22_44_8c),
    ("purple", 0x60_38_88),
    ("violet", 0xb4_60_f8),
];

/// Playable PC 3D character archetype.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum AvatarArchetype {
    TrooperMale,
    TrooperFemale,
    CyberMale,
    CyberFemale,
    Astra,
    Celeste,
}

impl AvatarArchetype {
    /// Wire identifier for this archetype.
    #[must_use]
    pub const fn wire_id(self) -> &'static str {
        match self {
            Self::TrooperMale => "trooper_m",
            Self::TrooperFemale => "trooper_f",
            Self::CyberMale => "cyber_m",
            Self::CyberFemale => "cyber_f",
            Self::Astra => "astra",
            Self::Celeste => "celeste",
        }
    }

    /// Human-readable label shown in `+avatar` confirmation lines.
    #[must_use]
    pub const fn display_name(self) -> &'static str {
        match self {
            Self::TrooperMale => "Stellar Trooper (M)",
            Self::TrooperFemale => "Stellar Trooper (F)",
            Self::CyberMale => "Street Fighter (M)",
            Self::CyberFemale => "Street Fighter (F)",
            Self::Astra => "Stellar Girl Astra",
            Self::Celeste => "Stellar Girl Celeste",
        }
    }

    /// Parse a wire archetype identifier.
    #[must_use]
    pub fn parse(raw: &str) -> Option<Self> {
        match raw.trim().to_ascii_lowercase().as_str() {
            "trooper_m" | "stellar_trooper_m" | "0" => Some(Self::TrooperMale),
            "trooper_f" | "stellar_trooper_f" | "1" => Some(Self::TrooperFemale),
            "cyber_m" | "street_fighter_m" | "2" => Some(Self::CyberMale),
            "cyber_f" | "street_fighter_f" | "3" => Some(Self::CyberFemale),
            "astra" | "stellar_girl_astra" | "4" => Some(Self::Astra),
            "celeste" | "stellar_girl_celeste" | "5" => Some(Self::Celeste),
            _ => None,
        }
    }

    /// Inclusive maximum face/skin index supported by this archetype.
    #[must_use]
    pub const fn max_face(self) -> u8 {
        match self {
            Self::TrooperMale => 5,
            Self::TrooperFemale | Self::CyberMale => 2,
            Self::CyberFemale => 4,
            Self::Astra | Self::Celeste => 1,
        }
    }

    /// Inclusive maximum hairstyle index supported by this archetype.
    #[must_use]
    pub const fn max_hair(self) -> u8 {
        match self {
            Self::TrooperMale => 7,
            Self::Astra => 3,
            Self::TrooperFemale | Self::CyberMale | Self::CyberFemale | Self::Celeste => 2,
        }
    }

    /// Inclusive maximum bangs index supported by this archetype.
    #[must_use]
    pub const fn max_bangs(self) -> u8 {
        match self {
            Self::TrooperMale => 0,
            Self::CyberMale => 3,
            Self::TrooperFemale | Self::CyberFemale | Self::Astra | Self::Celeste => 1,
        }
    }

    /// Whether the tips of the hair can have a color of their own. The hair of
    /// the two flight suits has one color in Unity, so no client shows tips there.
    #[must_use]
    pub const fn has_tips(self) -> bool {
        !matches!(self, Self::Astra | Self::Celeste)
    }

    /// The gear this archetype can wear. A bit outside it means nothing here,
    /// and is not saved.
    #[must_use]
    pub const fn gear_mask(self) -> u8 {
        match self {
            Self::TrooperMale => HEADGEAR | VISOR | BACKPACK | WEATHERED,
            Self::TrooperFemale => HEADGEAR | VISOR | BACKPACK | ACCESSORIES | WEATHERED,
            Self::CyberMale | Self::CyberFemale => MAX_GEAR_MASK,
            Self::Astra => HEADGEAR | VISOR | OUTER_LAYER | ACCESSORIES,
            Self::Celeste => OUTER_LAYER,
        }
    }

    /// Default gear bitmask when resetting to this archetype.
    #[must_use]
    pub const fn default_gear(self) -> u8 {
        match self {
            // Backpack on by default; helmet off so customized hair is visible.
            Self::TrooperMale | Self::TrooperFemale => BACKPACK,
            // Jacket + backpack + accessories on; mask off.
            Self::CyberMale | Self::CyberFemale => BACKPACK | OUTER_LAYER | ACCESSORIES,
            // Head accessory on; hood/scarf optional.
            Self::Astra => ACCESSORIES,
            // Over-cloth on by default.
            Self::Celeste => OUTER_LAYER,
        }
    }
}

/// Validated, canonical 3D character avatar customization profile.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct AvatarSpec {
    pub archetype: AvatarArchetype,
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

impl Default for AvatarSpec {
    fn default() -> Self {
        Self::default_for(AvatarArchetype::TrooperFemale)
    }
}

impl AvatarSpec {
    /// Build a clean default profile for `archetype`.
    #[must_use]
    pub fn default_for(archetype: AvatarArchetype) -> Self {
        Self {
            archetype,
            face: 0,
            hair: if archetype == AvatarArchetype::TrooperMale {
                7
            } else {
                0
            },
            bangs: 0,
            hair_color: 1,
            hair_tip: 0,
            eyes: 1,
            outfit: 0,
            gear: archetype.default_gear(),
            primary_hex: DEFAULT_PRIMARY_HEX.to_owned(),
            accent_hex: DEFAULT_ACCENT_HEX.to_owned(),
        }
    }

    /// Encode this spec into its compact canonical wire token string.
    #[must_use]
    pub fn to_wire(&self) -> String {
        format!(
            "v1:a={};f={};h={};b={};hc={};ht={};e={};o={};g={};p={};x={}",
            self.archetype.wire_id(),
            self.face.min(self.archetype.max_face()),
            self.hair.min(self.archetype.max_hair()),
            self.bangs.min(self.archetype.max_bangs()),
            self.hair_color.min(MAX_HAIR_COLOR_INDEX),
            self.hair_tip.min(MAX_HAIR_TIP_INDEX),
            self.eyes.min(MAX_EYE_INDEX),
            self.outfit.min(MAX_OUTFIT_INDEX),
            self.gear & self.archetype.gear_mask(),
            self.primary_hex,
            self.accent_hex,
        )
    }

    /// Parse and strictly validate a `v1:...` avatar spec string.
    ///
    /// # Errors
    ///
    /// Returns a concise user-facing validation message if the spec is empty,
    /// oversized, contains unknown keys, or carries out-of-range values.
    pub fn parse(raw: &str) -> Result<Self, String> {
        let trimmed = raw.trim();
        if trimmed.is_empty() {
            return Err("Provide an avatar spec (for example: v1:a=astra;h=2;hc=5).".to_owned());
        }
        if trimmed.len() > MAX_AVATAR_SPEC_BYTES {
            return Err(format!(
                "Avatar spec is too long (at most {MAX_AVATAR_SPEC_BYTES} bytes)."
            ));
        }

        let body = if let Some(rest) = trimmed.strip_prefix("v1:") {
            rest
        } else if trimmed.contains(':') {
            return Err("Unsupported avatar spec version; expected v1:.".to_owned());
        } else {
            trimmed
        };

        let mut archetype: Option<AvatarArchetype> = None;
        let mut face: Option<u8> = None;
        let mut hair: Option<u8> = None;
        let mut bangs: Option<u8> = None;
        let mut hair_color: Option<u8> = None;
        let mut hair_tip: Option<u8> = None;
        let mut eyes: Option<u8> = None;
        let mut outfit: Option<u8> = None;
        let mut gear: Option<u8> = None;
        let mut primary_hex: Option<String> = None;
        let mut accent_hex: Option<String> = None;

        for pair in body.split(';') {
            let pair = pair.trim();
            if pair.is_empty() {
                continue;
            }
            let Some((k, v)) = pair.split_once('=') else {
                return Err(format!("Malformed avatar token `{pair}`."));
            };
            let key = k.trim().to_ascii_lowercase();
            let val = v.trim();
            match key.as_str() {
                "a" | "archetype" => {
                    let parsed = AvatarArchetype::parse(val).ok_or_else(|| {
                        "Unknown avatar archetype. Choose trooper_m, trooper_f, cyber_m, cyber_f, astra, or celeste.".to_owned()
                    })?;
                    archetype = Some(parsed);
                }
                "f" | "face" => face = Some(parse_u8_field("face", val, 5)?),
                "h" | "hair" => hair = Some(parse_u8_field("hair", val, 7)?),
                "b" | "bangs" => bangs = Some(parse_u8_field("bangs", val, 3)?),
                "hc" | "hair_color" => {
                    hair_color = Some(parse_u8_field("hair_color", val, MAX_HAIR_COLOR_INDEX)?);
                }
                "ht" | "hair_tip" => {
                    hair_tip = Some(parse_u8_field("hair_tip", val, MAX_HAIR_TIP_INDEX)?);
                }
                "e" | "eyes" => eyes = Some(parse_u8_field("eyes", val, MAX_EYE_INDEX)?),
                "o" | "outfit" => outfit = Some(parse_u8_field("outfit", val, MAX_OUTFIT_INDEX)?),
                "g" | "gear" => gear = Some(parse_u8_field("gear", val, MAX_GEAR_MASK)?),
                "p" | "primary" => primary_hex = Some(parse_hex6("primary", val)?),
                "x" | "accent" => accent_hex = Some(parse_hex6("accent", val)?),
                _ => return Err(format!("Unknown avatar field `{key}`.")),
            }
        }

        let arch = archetype.unwrap_or(AvatarArchetype::TrooperFemale);
        let base = Self::default_for(arch);
        let f = face.unwrap_or(base.face);
        let h = hair.unwrap_or(base.hair);
        let b = bangs.unwrap_or(base.bangs);
        if f > arch.max_face() {
            return Err(format!(
                "Face index {f} is out of range for {} (0..={}).",
                arch.display_name(),
                arch.max_face()
            ));
        }
        if h > arch.max_hair() {
            return Err(format!(
                "Hair index {h} is out of range for {} (0..={}).",
                arch.display_name(),
                arch.max_hair()
            ));
        }
        if b > arch.max_bangs() {
            return Err(format!(
                "Bangs index {b} is out of range for {} (0..={}).",
                arch.display_name(),
                arch.max_bangs()
            ));
        }

        Ok(Self {
            archetype: arch,
            face: f,
            hair: h,
            bangs: b,
            hair_color: hair_color.unwrap_or(base.hair_color),
            hair_tip: hair_tip.unwrap_or(base.hair_tip),
            eyes: eyes.unwrap_or(base.eyes),
            outfit: outfit.unwrap_or(base.outfit),
            gear: gear.unwrap_or(base.gear) & arch.gear_mask(),
            primary_hex: primary_hex.unwrap_or(base.primary_hex),
            accent_hex: accent_hex.unwrap_or(base.accent_hex),
        })
    }

    /// This look in plain words, as `look` prints it. It says what every client
    /// draws and leaves out what they do not all draw, or do not all name: the
    /// features of a face, and a hairstyle that has only a number.
    #[must_use]
    pub fn line(&self) -> String {
        use AvatarArchetype as A;
        let wears = |bit: u8| self.gear & self.archetype.gear_mask() & bit != 0;
        // A helmet hides the head, a mask the face, and a hood the hair.
        let (hair_shows, face_shows, headgear) = match (wears(HEADGEAR), self.archetype) {
            (false, _) => (true, true, None),
            (true, A::TrooperMale | A::TrooperFemale) if wears(VISOR) => {
                (false, false, Some("a helmet with the visor down"))
            }
            (true, A::TrooperMale | A::TrooperFemale) => (false, false, Some("a helmet")),
            (true, A::CyberMale | A::CyberFemale) => (true, false, Some("a mask")),
            (true, A::Astra | A::Celeste) => (false, true, Some("a raised hood")),
        };

        let mut head = Vec::new();
        if face_shows {
            let eyes = EYE_WORDS.get(usize::from(self.eyes)).unwrap_or(&"dark");
            head.push(format!("{eyes} eyes"));
            let skin = match (self.archetype, self.face) {
                (A::TrooperMale | A::TrooperFemale, face) => match face % 3 {
                    0 => "fair skin",
                    1 => "tan skin",
                    _ => "brown skin",
                },
                (A::Astra, 1) => "skin traced with glowing circuits",
                (A::Celeste, 1) => "tan skin",
                _ => "",
            };
            if !skin.is_empty() {
                head.push(skin.to_owned());
            }
        }
        if hair_shows {
            head.push(self.hair_words());
        }

        let suit = match self.archetype {
            A::TrooperMale | A::TrooperFemale => "pressure suit",
            A::CyberMale | A::CyberFemale => "street clothes",
            A::Astra | A::Celeste => "flight suit",
        };
        let worn = if wears(WEATHERED) { "well-worn " } else { "" };
        let mut dress = format!("{worn}{} {suit}", color_words(self.suit_hex()));
        if self.outfit == CUSTOM_OUTFIT {
            dress = format!("{dress} with {} trim", color_words(&self.accent_hex));
        }
        // "Street clothes" takes no article.
        if !matches!(self.archetype, A::CyberMale | A::CyberFemale) {
            let vowel = dress.starts_with(['a', 'e', 'i', 'o', 'u']);
            dress = format!("{} {dress}", if vowel { "an" } else { "a" });
        }
        let outer: &[&str] = match self.archetype {
            A::Astra => &["a scarf"],
            A::Celeste => &["a cloak"],
            _ => &["a jacket"],
        };
        // Earrings and a head ornament show only on a bare head.
        let accessories: &[&str] = match self.archetype {
            A::CyberMale => &["belts", "bracers"],
            A::CyberFemale => &["belts", "earrings"],
            _ if headgear.is_some() => &[],
            A::Astra => &["a head ornament"],
            _ => &["earrings"],
        };
        let mut worn = vec![dress];
        worn.extend(headgear.map(str::to_owned));
        for (bit, what) in [
            (OUTER_LAYER, outer),
            (BACKPACK, &["a backpack"]),
            (ACCESSORIES, accessories),
        ] {
            if wears(bit) {
                worn.extend(what.iter().map(|one| (*one).to_owned()));
            }
        }

        let head = listed(&head);
        let mut rest = head.chars();
        let head = rest.next().map_or_else(String::new, |first| {
            format!("{}{}. ", first.to_ascii_uppercase(), rest.as_str())
        });
        format!("{head}Wears {}.", listed(&worn))
    }

    fn hair_words(&self) -> String {
        use AvatarArchetype as A;
        let color = |index: u8| *HAIR_WORDS.get(usize::from(index)).unwrap_or(&"dark");
        // The packs name the styles of these two only.
        let styles: &[&str] = match self.archetype {
            A::TrooperMale => &[
                " in a buzz cut",
                " cropped short",
                " in a short fade",
                " swept back in waves",
                " in dreadlocks",
                " in spikes",
                " slicked back",
                " left tousled",
            ],
            A::Astra => &[
                " cut short",
                " to the shoulders",
                " worn long",
                " in a high ponytail",
            ],
            _ => &[],
        };
        let style = styles.get(usize::from(self.hair)).unwrap_or(&"");
        let mut with = Vec::new();
        let tips = self.archetype.has_tips() && self.hair_tip > 0;
        if tips && self.hair_tip - 1 != self.hair_color {
            with.push(format!("{} tips", color(self.hair_tip - 1)));
        }
        if self.bangs_show() {
            with.push("bangs".to_owned());
        }
        let with = if with.is_empty() {
            String::new()
        } else {
            format!(" with {}", listed(&with))
        };
        format!("{} hair{style}{with}", color(self.hair_color))
    }

    /// Two of the packs have bangs for their third hairstyle alone.
    fn bangs_show(&self) -> bool {
        use AvatarArchetype as A;
        self.bangs > 0
            && (self.hair == 2 || !matches!(self.archetype, A::TrooperFemale | A::CyberFemale))
    }

    /// The color of the suit: the outfit's, or the player's own in the custom one.
    fn suit_hex(&self) -> &str {
        OUTFIT_HEX
            .get(usize::from(self.outfit))
            .copied()
            .unwrap_or(&self.primary_hex)
    }
}

/// `a, b and c`.
fn listed(items: &[String]) -> String {
    match items {
        [] => String::new(),
        [one] => one.clone(),
        [most @ .., last] => format!("{} and {last}", most.join(", ")),
    }
}

/// The plain name nearest to a 6-digit hex color.
fn color_words(hex: &str) -> &'static str {
    let channels = |rgb: u32| [16, 8, 0].map(|shift| i64::from((rgb >> shift) & 0xff));
    let of = channels(u32::from_str_radix(hex, 16).unwrap_or_default());
    let apart = |rgb: u32| -> i64 {
        let named = channels(rgb).into_iter();
        of.iter().zip(named).map(|(a, b)| (a - b).pow(2)).sum()
    };
    COLOR_WORDS
        .iter()
        .min_by_key(|(_, rgb)| apart(*rgb))
        .map_or("dark", |(name, _)| name)
}

fn parse_u8_field(name: &str, raw: &str, max: u8) -> Result<u8, String> {
    let val = raw
        .parse::<u8>()
        .map_err(|_| format!("Invalid `{name}` value `{raw}`."))?;
    if val > max {
        return Err(format!("`{name}` must be between 0 and {max}."));
    }
    Ok(val)
}

fn parse_hex6(name: &str, raw: &str) -> Result<String, String> {
    let clean = raw.trim().strip_prefix('#').unwrap_or(raw.trim());
    if clean.len() != 6 || !clean.bytes().all(|b| b.is_ascii_hexdigit()) {
        return Err(format!(
            "`{name}` must be a 6-digit hex color (for example: 365a82)."
        ));
    }
    Ok(clean.to_ascii_lowercase())
}

/// `who`'s saved look. `None` with none saved, and for one that does not read:
/// then no client is sent a look, and `look` has no line about one.
fn read_look(w: &World, who: ObjId) -> Option<AvatarSpec> {
    let raw = w.attr(who, AVATAR_ATTR).and_then(Attr::as_text)?;
    AvatarSpec::parse(raw).ok()
}

/// [`read_look`] in the form the feed sends.
pub(crate) fn read_avatar_spec(w: &World, who: ObjId) -> Option<String> {
    read_look(w, who).map(|look| look.to_wire())
}

/// The description a player wrote, as `look` shows it.
fn own_description(w: &World, who: ObjId) -> Option<&str> {
    w.attr(who, "desc").and_then(Attr::as_text)
}

/// Gives `look` its line about a player's saved look.
struct LookLine;

impl EventHook for LookLine {
    fn appearance(&self, ctx: &HookReadContext<'_>, subject: ObjId) -> Option<String> {
        read_look(ctx.world(), subject).map(|look| look.line())
    }
}

fn build_avatar_keyframe(context: Option<&HookReadContext<'_>>, w: &World, looker: ObjId) -> Value {
    build_avatar_keyframe_with(
        |obs, subj| context.is_none_or(|hc| hc.can_perceive(obs, subj)),
        w,
        looker,
    )
}

fn build_avatar_keyframe_with<F>(can_perceive: F, w: &World, looker: ObjId) -> Value
where
    F: Fn(ObjId, ObjId) -> bool,
{
    let self_avatar = read_avatar_spec(w, looker);
    let room = w.get(looker).and_then(|o| o.location);
    let mut avatars = Map::new();

    if let Some(ref own) = self_avatar {
        avatars.insert(looker.to_string(), Value::String(own.clone()));
    }

    if let Some(room_id) = room
        && let Some(r) = w.get(room_id)
    {
        let see_hidden = perm::has_power(w, looker, Powers::SEE_HIDDEN);
        let room_privileged = see_hidden || perm::controls(w, looker, room_id);
        let hide_contents = !room_privileged && r.flags.contains(Flags::DARK);
        if !hide_contents {
            for &c in &r.contents {
                if avatars.len() >= MAX_ROOM_AVATARS {
                    break;
                }
                if c == looker {
                    continue;
                }
                let Some(o) = w.get(c) else {
                    continue;
                };
                if o.kind != ObjKind::Player || !w.is_connected(c) || o.flags.contains(Flags::GOING)
                {
                    continue;
                }
                if o.flags.contains(Flags::DARK) && !see_hidden && !perm::controls(w, looker, c) {
                    continue;
                }
                if !can_perceive(looker, c) {
                    continue;
                }
                if let Some(spec) = read_avatar_spec(w, c) {
                    avatars.insert(c.to_string(), Value::String(spec));
                }
            }
        }
    }

    json!({
        "schema_version": AVATAR_SCHEMA_VERSION,
        "self_id": looker.to_string(),
        "self_avatar": self_avatar,
        "self_line": read_look(w, looker).map(|look| look.line()),
        "self_description": own_description(w, looker),
        "room_id": room.map(|id| id.to_string()),
        "avatars": avatars,
    })
}

fn broadcast_avatar_delta(
    feed: &PanelFeedHandle,
    ctx: &mut Ctx<'_>,
    subject: ObjId,
    room: ObjId,
    look: Option<&AvatarSpec>,
    include_subject: bool,
) {
    let Some(r) = ctx.w.get(room) else {
        return;
    };
    let subject_dark = ctx
        .w
        .get(subject)
        .is_some_and(|o| o.flags.contains(Flags::DARK));
    let room_dark = r.flags.contains(Flags::DARK);

    let mut recipients = Vec::new();
    for &c in &r.contents {
        if c == subject && !include_subject {
            continue;
        }
        let Some(o) = ctx.w.get(c) else {
            continue;
        };
        if o.kind != ObjKind::Player || !ctx.w.is_connected(c) || o.flags.contains(Flags::GOING) {
            continue;
        }
        if c != subject {
            let see_hidden = perm::has_power(ctx.w, c, Powers::SEE_HIDDEN);
            if room_dark && !see_hidden && !perm::controls(ctx.w, c, room) {
                continue;
            }
            if subject_dark && !see_hidden && !perm::controls(ctx.w, c, subject) {
                continue;
            }
            if !ctx.can_perceive(c, subject) {
                continue;
            }
        }
        recipients.push(c);
    }

    if include_subject && !recipients.contains(&subject) {
        recipients.push(subject);
    }

    let mut updates = Map::new();
    updates.insert(
        subject.to_string(),
        look.map_or(Value::Null, |look| Value::String(look.to_wire())),
    );
    let payload = json!({
        "schema_version": AVATAR_SCHEMA_VERSION,
        "room_id": room.to_string(),
        "updates": updates,
    });

    for observer in recipients {
        let mut payload = payload.clone();
        if observer == subject {
            payload["self_line"] = json!(look.map(AvatarSpec::line));
        }
        feed.delta_to(ctx, Audience::Actor(observer), payload);
    }
}

struct AvatarQuery;

impl QueryHandler for AvatarQuery {
    fn query(&self, w: &World, actor: ObjId, _params: &Value) -> Result<OutputEvent, RichText> {
        let data = build_avatar_keyframe(None, w, actor);
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(AVATAR_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        _params: &Value,
    ) -> Result<OutputEvent, RichText> {
        let data = build_avatar_keyframe(Some(context), context.world(), actor);
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(AVATAR_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}

struct AvatarMoveObserver {
    feed: PanelFeedHandle,
}

impl WorldObserver for AvatarMoveObserver {
    fn on_event(&self, ctx: &mut Ctx<'_>, ev: &WorldEvent) {
        // A new description reaches the writer's own windows, however it was written.
        if let WorldEvent::AttrSet { obj, name, .. } = ev {
            if name.eq_ignore_ascii_case("desc") && ctx.w.is_connected(*obj) {
                let payload = json!({
                    "schema_version": AVATAR_SCHEMA_VERSION,
                    "self_description": own_description(ctx.w, *obj),
                });
                self.feed.delta_to(ctx, Audience::Actor(*obj), payload);
            }
            return;
        }
        let (who, room, include_subject) = match *ev {
            // Somebody who is off is in no full frame either. Their look goes out when they come on.
            WorldEvent::Moved { who, .. } if !ctx.w.is_connected(who) => return,
            WorldEvent::Moved { who, to, .. } => (who, to, false),
            // Review B-37: broadcast saved custom avatar when a player connects in place so
            // existing room occupants see it without waiting for a room re-entry.
            WorldEvent::Connected { who } => {
                let Some(loc) = ctx.w.get(who).and_then(|o| o.location) else {
                    return;
                };
                (who, loc, true)
            }
            _ => return,
        };
        let is_player = ctx.w.get(who).is_some_and(|o| o.kind == ObjKind::Player);
        if !is_player {
            return;
        }
        // No saved look goes out as null: whoever stays here may hold the one from before a reset
        // (B-425). The player is not told of it, as a login is no reset.
        let look = read_look(ctx.w, who);
        let include_subject = include_subject && look.is_some();
        broadcast_avatar_delta(&self.feed, ctx, who, room, look.as_ref(), include_subject);
    }
}

fn avatar_command(feed: &PanelFeedHandle, ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim();

    if ctx.switches.has("reset") {
        ctx.w
            .remove_attr(ctx.actor, AVATAR_ATTR)
            .map_err(|e| CmdError::msg(format!("Could not reset avatar: {e}")))?;
        ctx.out.info(
            ctx.actor,
            "Your saved look is gone. People read only your own description now.",
        );
        if let Some(room) = ctx.w.get(ctx.actor).and_then(|o| o.location) {
            broadcast_avatar_delta(feed, ctx, ctx.actor, room, None, true);
        } else {
            let keyframe = build_avatar_keyframe_with(
                |obs, subj| ctx.can_perceive(obs, subj),
                ctx.w,
                ctx.actor,
            );
            feed.keyframe(ctx, keyframe);
        }
        return Ok(());
    }

    if ctx.switches.has("set") || !raw.is_empty() {
        let parsed = AvatarSpec::parse(raw).map_err(CmdError::msg)?;
        let wire = parsed.to_wire();
        ctx.w
            .set_attr(ctx.actor, AVATAR_ATTR, Attr::text(wire.as_str(), ctx.actor))
            .map_err(|e| CmdError::msg(format!("Could not save avatar: {e}")))?;
        ctx.out.info(
            ctx.actor,
            format!("Look saved. People now read first: {}", parsed.line()),
        );
        if let Some(room) = ctx.w.get(ctx.actor).and_then(|o| o.location) {
            broadcast_avatar_delta(feed, ctx, ctx.actor, room, Some(&parsed), true);
        } else {
            let keyframe = build_avatar_keyframe_with(
                |obs, subj| ctx.can_perceive(obs, subj),
                ctx.w,
                ctx.actor,
            );
            feed.keyframe(ctx, keyframe);
        }
        return Ok(());
    }

    let look = read_look(ctx.w, ctx.actor);
    match &look {
        Some(look) => {
            let line = look.line();
            let line = format!("People read this first, from your saved look: {line}");
            ctx.out.info(ctx.actor, line);
        }
        None => {
            ctx.out.info(
                ctx.actor,
                "You have no saved look, so people read only your own description. Pick a look in your client's avatar window.",
            );
        }
    }
    match own_description(ctx.w, ctx.actor) {
        Some(own) => {
            let author = Some(mush_core::obj_ref(ctx.w, ctx.actor));
            ctx.out.player_text_to_actor(
                ctx.actor,
                "system",
                "Your own description: ",
                own,
                "",
                author,
            );
        }
        None => {
            ctx.out.info(
                ctx.actor,
                "You have no description of your own. Write one with @desc me=<text>.",
            );
        }
    }
    if let Some(look) = &look {
        ctx.out
            .info(ctx.actor, format!("The look as saved: {}", look.to_wire()));
    }
    // Review B-50: apply the exact same perception filter as `AvatarQuery::query_with_context`.
    let keyframe =
        build_avatar_keyframe_with(|obs, subj| ctx.can_perceive(obs, subj), ctx.w, ctx.actor);
    feed.keyframe(ctx, keyframe);
    Ok(())
}

/// Register the `+avatar` command, `"tacsim.avatar"` panel feed/query, and
/// live room-entry + connect-in-place avatar sync observers.
///
/// # Errors
///
/// Returns [`ModError`] if the command, feed, query, or observer name collides.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let feed = reg.panel_feed(AVATAR_FEED)?;
    reg.query_handler(AVATAR_FEED, Arc::new(AvatarQuery))?;

    let cmd_feed = feed.clone();
    reg.command(
        CommandSpec {
            name: AVATAR_VERB.into(),
            shape: ArgShape::Raw,
            switches: ["set", "reset"].iter().copied().map(SmolStr::new).collect(),
            help: AVATAR_HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(move |ctx: &mut Ctx<'_>| avatar_command(&cmd_feed, ctx)),
    )?;

    reg.hook(HookPoint::Appearance, Arc::new(LookLine));

    let observer: Arc<dyn WorldObserver> = Arc::new(AvatarMoveObserver { feed });
    reg.subscribe_moved("tacsim_avatar_sync", 1, Arc::clone(&observer))?;
    reg.subscribe(WorldEventKind::Connected, Arc::clone(&observer));
    reg.subscribe(WorldEventKind::AttrSet, observer);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::module::GameModule;
    use mush_core::{GOD, LIMBO};
    use mush_testkit::TestWorld;

    struct AvatarTestModule;

    impl GameModule for AvatarTestModule {
        fn name(&self) -> &'static str {
            "tacsim"
        }

        fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
            reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
            register(reg)
        }
    }

    fn boot_avatar_world() -> TestWorld {
        TestWorld::with_modules(vec![Box::new(AvatarTestModule)])
    }

    #[test]
    fn avatar_spec_parses_and_canonicalizes_all_six_pc_archetypes() {
        for (arch, wire, max_h) in [
            (AvatarArchetype::TrooperMale, "trooper_m", 7),
            (AvatarArchetype::TrooperFemale, "trooper_f", 2),
            (AvatarArchetype::CyberMale, "cyber_m", 2),
            (AvatarArchetype::CyberFemale, "cyber_f", 2),
            (AvatarArchetype::Astra, "astra", 3),
            (AvatarArchetype::Celeste, "celeste", 2),
        ] {
            let input =
                format!("v1:a={wire};f=1;h={max_h};hc=9;ht=4;e=7;o=5;g=21;p=11AAFF;x=ff22aa");
            let parsed = AvatarSpec::parse(&input).expect("valid spec");
            assert_eq!(parsed.archetype, arch);
            assert_eq!(parsed.hair, max_h);
            assert_eq!(parsed.primary_hex, "11aaff");
            assert_eq!(parsed.accent_hex, "ff22aa");
            let roundtrip = AvatarSpec::parse(&parsed.to_wire()).expect("roundtrip");
            assert_eq!(parsed, roundtrip);
        }
    }

    #[test]
    fn avatar_spec_rejects_npc_only_twg_and_invalid_inputs() {
        assert!(AvatarSpec::parse("v1:a=twg").is_err());
        assert!(AvatarSpec::parse("v1:a=techwear").is_err());
        assert!(AvatarSpec::parse("v1:a=astra;h=9").is_err());
        assert!(AvatarSpec::parse("v1:a=trooper_m;b=1").is_err());
        assert!(AvatarSpec::parse("v1:a=celeste;p=zzzzzz").is_err());
        assert!(AvatarSpec::parse("v2:a=astra").is_err());
        assert!(AvatarSpec::parse(&"x".repeat(MAX_AVATAR_SPEC_BYTES + 1)).is_err());
    }

    /// The one sample of looks (CL.14a). The web, Unity and terminal clients hold their pickers and
    /// their pictures to the same file, so what is changed here is changed in all of them.
    const LOOKS: &str = include_str!("../../../web/src/lib/fixtures/looks.json");

    fn sample() -> Value {
        serde_json::from_str(LOOKS).expect("the sample of looks is JSON")
    }

    fn rows<'a>(sample: &'a Value, list: &str) -> &'a [Value] {
        sample[list].as_array().expect("a list of the sample")
    }

    #[test]
    fn the_sample_of_looks_is_what_the_server_reads_saves_and_says() {
        let sample = sample();
        for look in rows(&sample, "looks") {
            let typed = look["typed"].as_str().expect("typed");
            let parsed = AvatarSpec::parse(typed).unwrap_or_else(|e| panic!("{typed}: {e}"));
            assert_eq!(look["saved"], parsed.to_wire(), "{typed}");
            assert_eq!(look["line"], parsed.line(), "{typed}");
            assert_eq!(look["picture"]["suit"], parsed.suit_hex(), "{typed}");
            assert_eq!(look["picture"]["bangs"], parsed.bangs_show(), "{typed}");
            // The words tell of tips where the picture has them.
            let tips = look["picture"]["tips"] != look["picture"]["hair"];
            let said = parsed.hair_words().contains(" tips");
            assert_eq!(said, tips, "{typed}");
            let again = AvatarSpec::parse(&parsed.to_wire());
            assert_eq!(again, Ok(parsed), "what is saved reads back");
        }
        for refused in rows(&sample, "refused") {
            let typed = refused.as_str().expect("typed");
            assert!(AvatarSpec::parse(typed).is_err(), "{typed}");
        }
        // Each body's limits, what it wears at first, and the gear that means something on it.
        for body in rows(&sample, "bodies") {
            let id = body["id"].as_str().expect("id");
            let arch = AvatarArchetype::parse(id).expect("a body");
            let first = AvatarSpec::default_for(arch);
            let gear = body["gear"].as_object().expect("gear");
            let bit = |bit: &String| bit.parse::<u8>().expect("a bit");
            assert_eq!(body["max_face"], arch.max_face(), "{id}");
            assert_eq!(body["max_hair"], arch.max_hair(), "{id}");
            assert_eq!(body["max_bangs"], arch.max_bangs(), "{id}");
            assert_eq!(body["tips"], arch.has_tips(), "{id}");
            assert_eq!(body["first_hair"], first.hair, "{id}");
            assert_eq!(body["first_gear"], first.gear, "{id}");
            assert_eq!(gear.keys().map(bit).sum::<u8>(), arch.gear_mask(), "{id}");
        }
        // The words for each color that a client offers.
        let words = |list: &str| -> Vec<Value> {
            let of = rows(&sample, list).iter();
            of.map(|row| row["words"].clone()).collect()
        };
        assert_eq!(words("hair"), HAIR_WORDS);
        assert_eq!(words("eyes"), EYE_WORDS);
        assert_eq!(rows(&sample, "outfits").len(), OUTFIT_HEX.len() + 1);
        for (outfit, hex) in rows(&sample, "outfits").iter().zip(OUTFIT_HEX) {
            assert_eq!(outfit["hex"], hex);
        }
        for list in ["outfits", "suit_colors", "trim_colors"] {
            for row in rows(&sample, list) {
                let Some(hex) = row["hex"].as_str() else {
                    continue;
                };
                assert_eq!(row["words"], color_words(hex), "{}", row["name"]);
            }
        }
    }

    /// Every look there is makes one short plain line: no digit, no symbol, nothing left out.
    #[test]
    fn every_look_makes_one_plain_line() {
        let mut longest = 0;
        for body in rows(&sample(), "bodies") {
            let arch = AvatarArchetype::parse(body["id"].as_str().expect("id")).expect("a body");
            for face in 0..=arch.max_face() {
                for hair in 0..=arch.max_hair() {
                    for gear in 0..=MAX_GEAR_MASK {
                        let look = AvatarSpec {
                            face,
                            hair,
                            bangs: arch.max_bangs(),
                            hair_color: hair,
                            hair_tip: 12 - face,
                            eyes: face + hair,
                            outfit: gear % 6,
                            gear,
                            ..AvatarSpec::default_for(arch)
                        };
                        let line = look.line();
                        let plain = |c: char| c.is_ascii_alphabetic() || " ,.-".contains(c);
                        assert!(line.chars().all(plain), "{line}");
                        assert!(line.starts_with(|c: char| c.is_ascii_uppercase()), "{line}");
                        assert!(!line.contains("  ") && !line.contains(" ,"), "{line}");
                        assert!(
                            line.ends_with('.') && line.matches('.').count() <= 2,
                            "{line}"
                        );
                        longest = longest.max(line.len());
                    }
                }
            }
        }
        assert!(longest <= 240, "{longest}");
    }

    #[test]
    fn look_shows_the_saved_look_in_words_and_nothing_when_there_is_none() {
        let mut tw = boot_avatar_world();
        let [alice, bob] = ["Alice", "Bob"].map(|name| tw.spawn_player(name));
        let texts = |events: &[(Audience, OutputEvent)], who: ObjId| -> Vec<String> {
            let sys = |event: &OutputEvent| match event {
                OutputEvent::Sys(text) => Some(text.to_plain_text()),
                _ => None,
            };
            let mine = events.iter().filter(|(to, _)| *to == Audience::Actor(who));
            mine.filter_map(|(_, event)| sys(event)).collect()
        };
        let seen = |tw: &mut TestWorld| texts(&tw.run(bob, "look Alice"), bob);
        // No look, no line: the description stands alone, and without one the stock words do.
        assert_eq!(seen(&mut tw), ["Alice -- You see nothing special."]);
        tw.run(alice, "@desc me=A scar on one cheek.");
        assert_eq!(seen(&mut tw), ["Alice -- A scar on one cheek."]);

        let sample = sample();
        for look in rows(&sample, "looks") {
            let typed = look["typed"].as_str().expect("typed");
            let line = look["line"].as_str().expect("line");
            let told = tw.run(alice, &format!("+avatar/set {typed}"));
            let told = texts(&told, alice);
            assert_eq!(told, [format!("Look saved. People now read first: {line}")]);
            assert_eq!(
                seen(&mut tw),
                [
                    format!("Alice -- {line}").as_str(),
                    "In their own words: A scar on one cheek."
                ]
            );
        }

        // One that does not read is no look to anybody: the feed leaves it out, and so does `look`.
        for broken in ["v1:a=nobody", "v9:a=astra", "v1:a=astra;h=99", "captain"] {
            tw.world_mut()
                .set_attr(alice, AVATAR_ATTR, Attr::text(broken, alice))
                .expect("attr");
            assert_eq!(seen(&mut tw), ["Alice -- A scar on one cheek."]);
            assert!(read_avatar_spec(tw.world(), alice).is_none());
        }
    }

    /// No rule takes a look as evidence (Q-53-18): a lock that names it opens for nobody, and does
    /// not tell whether there is one.
    #[test]
    fn no_lock_reads_a_look() {
        use mush_core::lock::{MAX_LOCK_DEPTH, eval_lock, parse_lock};
        let mut tw = boot_avatar_world();
        let [alice, bob] = ["Alice", "Bob"].map(|name| tw.spawn_player(name));
        tw.run(alice, "+avatar/set v1:a=astra");
        assert!(read_look(tw.world(), alice).is_some());
        for key in ["*a=astra*", "*"].map(|glob| format!("{AVATAR_ATTR}:{glob}")) {
            for key in [format!("!{key}"), key] {
                let lock = parse_lock(&key, |_| None).expect("a key");
                for who in [alice, bob] {
                    let opens = eval_lock(tw.world(), &lock, who, MAX_LOCK_DEPTH);
                    assert!(!opens, "{key} for {who}");
                }
            }
        }
    }

    /// `+avatar` and the wearer's own frames carry both parts, each under its own name, and nobody
    /// else is sent either.
    #[test]
    fn the_wearer_is_told_both_parts_and_nobody_else_is() {
        let mut tw = boot_avatar_world();
        let [alice, bob] = ["Alice", "Bob"].map(|name| tw.spawn_player(name));
        // The avatar frames of these events: to whom, and what.
        let frames = |events: &[(Audience, OutputEvent)]| -> Vec<(Audience, Value)> {
            let data = |event: &OutputEvent| match event {
                OutputEvent::Panel { feed, data, .. } if feed == AVATAR_FEED => Some(data.clone()),
                _ => None,
            };
            let all = events.iter();
            all.filter_map(|(to, event)| Some((to.clone(), data(event)?)))
                .collect()
        };
        let look = &sample()["looks"][0];
        let set = tw.run(
            alice,
            &format!("+avatar/set {}", look["typed"].as_str().expect("it")),
        );
        for (to, data) in frames(&set) {
            let line = data.get("self_line");
            assert_eq!(
                line,
                (to == Audience::Actor(alice)).then_some(&look["line"])
            );
        }
        // A description reaches the writer's windows from whichever command wrote it.
        for (command, now) in [
            ("@desc me=A scar.", json!("A scar.")),
            ("@set me/DESC=Two scars.", json!("Two scars.")),
            ("@desc me=", Value::Null),
        ] {
            let told = frames(&tw.run(alice, command));
            assert_eq!(told.len(), 1, "{command}");
            assert_eq!(told[0].0, Audience::Actor(alice));
            assert_eq!(told[0].1["self_description"], now);
        }
        tw.run(alice, "@desc me=A scar.");
        let both = |who: ObjId, tw: &TestWorld| {
            let data = build_avatar_keyframe(None, tw.world(), who);
            (data["self_line"].clone(), data["self_description"].clone())
        };
        assert_eq!(both(alice, &tw), (look["line"].clone(), json!("A scar.")));
        assert_eq!(both(bob, &tw), (Value::Null, Value::Null));

        // The command says which part is whose, and marks the player's own.
        let told = tw.run(alice, "+avatar");
        assert_eq!(mush_testkit::player_text(&told), ["A scar."]);
        let texts: Vec<String> = told
            .iter()
            .filter_map(|(_, event)| match event {
                OutputEvent::Sys(text) => Some(text.to_plain_text()),
                _ => None,
            })
            .collect();
        let line = look["line"].as_str().expect("line");
        let wire = look["saved"].as_str().expect("saved");
        assert_eq!(
            texts,
            [
                format!("People read this first, from your saved look: {line}"),
                "Your own description: A scar.".to_owned(),
                format!("The look as saved: {wire}"),
            ]
        );
        let reset = frames(&tw.run(alice, "+avatar/reset"));
        let own = reset.iter().find(|(to, _)| *to == Audience::Actor(alice));
        assert_eq!(own.expect("a frame").1["self_line"], Value::Null);
    }

    #[test]
    fn avatar_set_and_reset_persist_and_broadcast_to_room_observers() {
        let mut tw = boot_avatar_world();
        let other_room = tw
            .world_mut()
            .create(ObjKind::Room, "Other Bay", GOD, None)
            .expect("other room");
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let carol = tw.spawn_player("Carol");
        tw.world_mut()
            .move_to(carol, other_room)
            .expect("move carol to other room");

        let events = tw.run(
            alice,
            "+avatar/set v1:a=astra;f=1;h=3;b=1;hc=8;ht=10;e=8;o=2;g=25;p=2244aa;x=55eeff",
        );

        let saved = read_avatar_spec(tw.world(), alice).expect("alice avatar persisted");
        assert!(
            saved.starts_with("v1:a=astra;f=1;h=3;b=1;hc=8;ht=10;e=8;o=2;g=25;p=2244aa;x=55eeff")
        );

        // Alice and Bob (same room) receive live delta; Carol (other room) does not.
        let mut saw_alice = false;
        let mut saw_bob = false;
        let mut saw_carol = false;
        for (aud, ev) in &events {
            if let OutputEvent::Panel {
                feed,
                kind: PanelFrameKind::Delta,
                data,
            } = ev
                && feed.as_str() == AVATAR_FEED
                && data["updates"][alice.to_string()].as_str() == Some(saved.as_str())
            {
                if *aud == Audience::Actor(alice) {
                    saw_alice = true;
                } else if *aud == Audience::Actor(bob) {
                    saw_bob = true;
                } else if *aud == Audience::Actor(carol) {
                    saw_carol = true;
                }
            }
        }
        assert!(saw_alice, "actor should receive own avatar delta");
        assert!(saw_bob, "same-room observer should receive avatar delta");
        assert!(!saw_carol, "different-room player must not receive delta");

        // Query from Bob returns Alice's saved avatar.
        let q = AvatarQuery;
        let ev = q
            .query(tw.world(), bob, &json!({}))
            .expect("avatar query succeeds");
        let OutputEvent::Panel { data, .. } = ev else {
            panic!("expected panel keyframe");
        };
        assert_eq!(
            data["avatars"][alice.to_string()].as_str(),
            Some(saved.as_str())
        );

        // Reset clears attribute and notifies Bob with null update.
        let reset_events = tw.run(alice, "+avatar/reset");
        assert!(read_avatar_spec(tw.world(), alice).is_none());
        let bob_saw_reset = reset_events.iter().any(|(aud, ev)| {
            *aud == Audience::Actor(bob)
                && matches!(
                    ev,
                    OutputEvent::Panel {
                        feed,
                        kind: PanelFrameKind::Delta,
                        data,
                    } if feed.as_str() == AVATAR_FEED && data["updates"][alice.to_string()].is_null()
                )
        });
        assert!(bob_saw_reset, "room observer should receive reset delta");
    }

    /// **B-425**: a player who resets their look in another room and comes back is drawn without it
    /// by whoever stayed. A login without a look says the same to the room, and nothing to the
    /// player, whose client would take it for a reset.
    #[test]
    fn a_look_reset_elsewhere_is_cleared_on_the_way_back() {
        let mut tw = boot_avatar_world();
        let [bay, far] = ["Bay", "Far Bay"].map(|name| {
            tw.world_mut()
                .create(ObjKind::Room, name, GOD, None)
                .expect("a bay")
        });
        for (name, from, to) in [("out", bay, far), ("back", far, bay)] {
            let exit = tw
                .world_mut()
                .create(ObjKind::Exit, name, GOD, Some(from))
                .expect("an exit");
            tw.world_mut().get_mut(exit).expect("it").destination = Some(to);
        }
        let [alice, bob] = ["Alice", "Bob"].map(|name| tw.spawn_player(name));
        for who in [alice, bob] {
            tw.world_mut().move_to(who, bay).expect("into the bay");
        }
        // Who is told of `subject`, and what.
        let told = |events: &[(Audience, OutputEvent)], subject: ObjId| -> Vec<(Audience, Value)> {
            let look = |event: &OutputEvent| match event {
                OutputEvent::Panel { feed, data, .. } if feed == AVATAR_FEED => {
                    data["updates"].get(subject.to_string()).cloned()
                }
                _ => None,
            };
            events
                .iter()
                .filter_map(|(to, event)| Some((to.clone(), look(event)?)))
                .collect()
        };
        tw.run(bob, "+avatar/set v1:a=astra");
        tw.run(bob, "out");
        tw.run(bob, "+avatar/reset");
        let back = tw.run(bob, "back");
        assert_eq!(told(&back, bob), [(Audience::Actor(alice), Value::Null)]);

        let carol = tw
            .world_mut()
            .create(ObjKind::Player, "Carol", GOD, Some(bay))
            .expect("carol");
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut().step(
            mush_core::Inbound::ConnUp {
                conn: 99,
                actor: carol,
                caps_structured: true,
                from_linkdead: false,
            },
            &mut out,
            &mut fx,
        );
        assert_eq!(
            told(out.events(), carol),
            [alice, bob].map(|who| (Audience::Actor(who), Value::Null))
        );
    }

    #[test]
    fn avatar_query_respects_dark_and_offline_players() {
        let mut tw = boot_avatar_world();
        let alice = tw.spawn_player("Alice");
        let dark_bob = tw.spawn_player("DarkBob");
        let offline = tw
            .world_mut()
            .create(ObjKind::Player, "Offline", GOD, Some(LIMBO))
            .expect("offline");

        tw.world_mut()
            .set_flag(dark_bob, Flags::DARK, true)
            .expect("set dark");
        let spec = AvatarSpec::default_for(AvatarArchetype::Celeste).to_wire();
        tw.world_mut()
            .set_attr(dark_bob, AVATAR_ATTR, Attr::text(spec.as_str(), dark_bob))
            .expect("attr");
        tw.world_mut()
            .set_attr(offline, AVATAR_ATTR, Attr::text(spec.as_str(), offline))
            .expect("attr");

        let ev = AvatarQuery
            .query(tw.world(), alice, &json!({}))
            .expect("query succeeds");
        let OutputEvent::Panel { data, .. } = ev else {
            panic!("expected panel");
        };
        assert!(data["avatars"].get(dark_bob.to_string()).is_none());
        assert!(data["avatars"].get(offline.to_string()).is_none());
    }

    /// The full frame leaves out whoever is off, so a move of theirs sends no look either.
    #[test]
    fn a_player_who_is_moved_while_off_sends_no_look() {
        let mut tw = boot_avatar_world();
        let alice = tw.spawn_player("Alice");
        let spec = AvatarSpec::default_for(AvatarArchetype::Celeste).to_wire();
        let w = tw.world_mut();
        let bay = w.create(ObjKind::Room, "Bay", GOD, None).expect("bay");
        let bob = w.create(ObjKind::Player, "Bob", GOD, Some(bay));
        let bob = bob.expect("bob");
        w.set_attr(bob, AVATAR_ATTR, Attr::text(spec.as_str(), bob))
            .expect("attr");
        let hall = tw.world().get(alice).and_then(|o| o.location);
        let hall = hall.expect("a room");
        let looks = |events: &[(Audience, OutputEvent)]| {
            events.iter().any(|(audience, event)| {
                *audience == Audience::Actor(alice)
                    && matches!(event, OutputEvent::Panel { feed, data, .. }
                        if feed == AVATAR_FEED && !data["updates"][bob.to_string()].is_null())
            })
        };
        let there = format!("@teleport {bob}={hall}");
        assert!(!looks(&tw.run(GOD, &there)));
        assert_eq!(tw.world().get(bob).and_then(|o| o.location), Some(hall));
        let _ = tw.run(GOD, &format!("@teleport {bob}={bay}"));
        tw.world_mut().set_connected(bob, true);
        assert!(looks(&tw.run(GOD, &there)));
    }

    #[test]
    fn review_t6_avatar_observer_broadcasts_on_move_and_connect_and_enforces_dark_perceive_and_cap()
    {
        use mush_core::module::{EventHook, HookPoint, Perceive};

        struct ConcealOne(ObjId);
        impl EventHook for ConcealOne {
            fn perceives(
                &self,
                _ctx: &HookReadContext<'_>,
                observer: ObjId,
                subject: ObjId,
            ) -> Perceive {
                if subject == self.0 && observer != subject {
                    Perceive::Conceal
                } else {
                    Perceive::Abstain
                }
            }
        }

        struct CloakModule(ObjId);
        impl GameModule for CloakModule {
            fn name(&self) -> &'static str {
                "avatar_test_cloak"
            }

            fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
                reg.hook(HookPoint::Perceive, Arc::new(ConcealOne(self.0)));
                Ok(())
            }
        }

        // 1. Connect-in-place observer broadcast (B-37 & T-6)
        let mut tw = boot_avatar_world();
        let bay_b = tw
            .world_mut()
            .create(ObjKind::Room, "Bay B", GOD, None)
            .expect("bay b");
        let bob = tw.spawn_player("Bob");
        tw.world_mut().move_to(bob, bay_b).expect("move bob");

        let spec = AvatarSpec::default_for(AvatarArchetype::Astra).to_wire();
        // Create an offline player already sitting in Bay B with a saved avatar spec, then connect in place.
        let alice = tw
            .world_mut()
            .create(ObjKind::Player, "Alice", GOD, Some(bay_b))
            .expect("alice");
        tw.world_mut()
            .set_attr(alice, AVATAR_ATTR, Attr::text(spec.as_str(), alice))
            .expect("set alice spec");

        let connect_events = {
            let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
            tw.engine_mut().step(
                mush_core::Inbound::ConnUp {
                    conn: 99,
                    actor: alice,
                    caps_structured: true,
                    from_linkdead: false,
                },
                &mut out,
                &mut fx,
            );
            out.events().to_vec()
        };
        let bob_saw_connect = connect_events.iter().any(|(aud, ev)| {
            *aud == Audience::Actor(bob)
                && matches!(
                    ev,
                    OutputEvent::Panel {
                        feed,
                        kind: PanelFrameKind::Delta,
                        data,
                    } if feed.as_str() == AVATAR_FEED
                        && data["updates"][alice.to_string()].as_str() == Some(spec.as_str())
                )
        });
        assert!(
            bob_saw_connect,
            "B-37: connecting in place broadcasts Alice's custom avatar to same-room Bob"
        );

        // Moving Alice into a new room with Carol broadcasts delta via WorldEvent::Moved (T-6)
        let bay_c = tw
            .world_mut()
            .create(ObjKind::Room, "Bay C", GOD, None)
            .expect("bay c");
        let carol = tw.spawn_player("Carol");
        tw.world_mut().move_to(carol, bay_c).expect("move carol");
        let exit_bc = tw
            .world_mut()
            .create(ObjKind::Exit, "east", GOD, Some(bay_b))
            .expect("exit");
        tw.world_mut()
            .get_mut(exit_bc)
            .expect("exit mut")
            .destination = Some(bay_c);
        let move_events = tw.run(alice, "east");
        let carol_saw_move = move_events.iter().any(|(aud, ev)| {
            *aud == Audience::Actor(carol)
                && matches!(
                    ev,
                    OutputEvent::Panel {
                        feed,
                        kind: PanelFrameKind::Delta,
                        data,
                    } if feed.as_str() == AVATAR_FEED
                        && data["updates"][alice.to_string()].as_str() == Some(spec.as_str())
                )
        });
        assert!(
            carol_saw_move,
            "T-6: moving into Bay C broadcasts Alice's custom avatar to Carol via WorldEvent::Moved"
        );

        // Dark room hides roommates from non-privileged looker in keyframe (T-6)
        let dark_room = tw
            .world_mut()
            .create(ObjKind::Room, "Dark Room", GOD, None)
            .expect("dark room");
        tw.world_mut()
            .set_flag(dark_room, Flags::DARK, true)
            .expect("set dark room");
        tw.world_mut()
            .move_to(alice, dark_room)
            .expect("alice dark");
        tw.world_mut().move_to(bob, dark_room).expect("bob dark");
        let dark_ev = AvatarQuery
            .query(tw.world(), bob, &json!({}))
            .expect("dark query");
        let OutputEvent::Panel {
            data: dark_data, ..
        } = dark_ev
        else {
            panic!("expected panel");
        };
        assert!(
            dark_data["avatars"].get(alice.to_string()).is_none(),
            "T-6: dark room hides Alice from non-privileged Bob"
        );

        // 2. Room cap enforces MAX_ROOM_AVATARS (T-6)
        let crowd_room = tw
            .world_mut()
            .create(ObjKind::Room, "Crowd Room", GOD, None)
            .expect("crowd room");
        let looker = tw.spawn_player("Looker");
        tw.world_mut()
            .move_to(looker, crowd_room)
            .expect("move looker");
        for i in 0..(MAX_ROOM_AVATARS + 5) {
            let p = tw.spawn_player(&format!("Guest{i}"));
            tw.world_mut().move_to(p, crowd_room).expect("move guest");
            tw.world_mut()
                .set_attr(p, AVATAR_ATTR, Attr::text(spec.as_str(), p))
                .expect("set spec");
        }
        let crowd_ev = AvatarQuery
            .query(tw.world(), looker, &json!({}))
            .expect("crowd query");
        let OutputEvent::Panel {
            data: crowd_data, ..
        } = crowd_ev
        else {
            panic!("expected panel");
        };
        assert_eq!(
            crowd_data["avatars"].as_object().map(Map::len),
            Some(MAX_ROOM_AVATARS),
            "T-6: keyframe caps occupant entries at MAX_ROOM_AVATARS"
        );

        // 3. Bare `+avatar` applies HookPoint::Perceive concealment (B-50 & T-6)
        let mut tw_p = TestWorld::with_modules(vec![Box::new(AvatarTestModule)]);
        let viewer = tw_p.spawn_player("Viewer");
        let hidden = tw_p.spawn_player("Hidden");
        let mut tw_cloaked = TestWorld::with_modules(vec![
            Box::new(AvatarTestModule),
            Box::new(CloakModule(hidden)),
        ]);
        let v2 = tw_cloaked.spawn_player("Viewer2");
        let h2 = tw_cloaked.spawn_player("Hidden2");
        assert_eq!(h2, hidden);
        assert_eq!(v2, viewer);
        tw_cloaked
            .world_mut()
            .set_attr(h2, AVATAR_ATTR, Attr::text(spec.as_str(), h2))
            .expect("set h2 spec");

        let bare_events = tw_cloaked.run(v2, "+avatar");
        let keyframe_data = bare_events
            .iter()
            .find_map(|(_, ev)| match ev {
                OutputEvent::Panel {
                    feed,
                    kind: PanelFrameKind::Keyframe,
                    data,
                } if feed.as_str() == AVATAR_FEED => Some(data.clone()),
                _ => None,
            })
            .expect("bare +avatar emits keyframe");
        assert!(
            keyframe_data["avatars"].get(h2.to_string()).is_none(),
            "B-50: bare +avatar must conceal players hidden by HookPoint::Perceive"
        );

        // CL.14a: `look` answers for a player who is hidden from the looker, or DARK, as it does for
        // nobody at all. The line about the look is asked for only after that.
        tw_cloaked
            .world_mut()
            .set_attr(v2, AVATAR_ATTR, Attr::text(spec.as_str(), v2))
            .expect("set v2 spec");
        let sys = |events: Vec<(Audience, OutputEvent)>| -> Vec<OutputEvent> {
            let all = events.into_iter().map(|(_, event)| event);
            all.filter(|event| matches!(event, OutputEvent::Sys(_)))
                .collect()
        };
        let nobody = sys(tw_cloaked.run(v2, "look Nobody"));
        assert_eq!(nobody.len(), 1);
        assert_eq!(sys(tw_cloaked.run(v2, "look Hidden2")), nobody);
        assert_eq!(sys(tw_cloaked.run(h2, "look Viewer2")).len(), 1);
        tw_cloaked
            .world_mut()
            .set_flag(v2, Flags::DARK, true)
            .expect("set dark");
        assert_eq!(sys(tw_cloaked.run(h2, "look Viewer2")), nobody);
    }
}
