//! **Server-synced 3D character avatar customization** (`+avatar`, `tacsim.avatar`).
//!
//! Stores each player's compact, validated appearance spec on their character
//! object (`tacsim.avatar`) so their chosen archetype, face, hairstyle, hair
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

use std::sync::Arc;

use mush_core::module::{ModError, Registrar, WorldEventKind};
use mush_core::{
    ArgShape, Attr, Audience, CmdError, CommandSpec, Ctx, Flags, HookReadContext, ObjId, ObjKind,
    PanelFeedHandle, Powers, QueryHandler, World, WorldEvent, WorldObserver, perm,
};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde_json::{Map, Value, json};
use smol_str::SmolStr;

/// Character attribute holding the validated canonical `v1:...` avatar spec.
pub const AVATAR_ATTR: &str = "tacsim.avatar";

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
pub const AVATAR_HELP: &str = "+avatar                           -- Show your saved 3D avatar profile.\n\
+avatar/set <spec>                -- Save and broadcast your customized 3D avatar look.\n\
+avatar/reset                     -- Reset your 3D avatar appearance to default.";

const DEFAULT_PRIMARY_HEX: &str = "365a82";
const DEFAULT_ACCENT_HEX: &str = "33ddff";
const MAX_HAIR_COLOR_INDEX: u8 = 11;
const MAX_HAIR_TIP_INDEX: u8 = 12;
const MAX_EYE_INDEX: u8 = 11;
const MAX_OUTFIT_INDEX: u8 = 5;
const MAX_GEAR_MASK: u8 = 63;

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

    /// Default gear bitmask when resetting to this archetype.
    #[must_use]
    pub const fn default_gear(self) -> u8 {
        match self {
            // Backpack on by default; helmet off so customized hair is visible.
            Self::TrooperMale | Self::TrooperFemale => 4,
            // Jacket + backpack + accessories on; mask off.
            Self::CyberMale | Self::CyberFemale => 4 | 8 | 16,
            // Head accessory on; hood/scarf optional.
            Self::Astra => 16,
            // Over-cloth on by default.
            Self::Celeste => 8,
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
            self.gear & MAX_GEAR_MASK,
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
            gear: gear.unwrap_or(base.gear) & MAX_GEAR_MASK,
            primary_hex: primary_hex.unwrap_or(base.primary_hex),
            accent_hex: accent_hex.unwrap_or(base.accent_hex),
        })
    }

    /// Short plain-text summary for terminal feedback.
    #[must_use]
    pub fn summary(&self) -> String {
        format!(
            "{} (Face {}, Hair {}, Outfit {}, Primary #{}, Accent #{})",
            self.archetype.display_name(),
            self.face + 1,
            self.hair + 1,
            self.outfit + 1,
            self.primary_hex,
            self.accent_hex,
        )
    }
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

/// Read and validate `who`'s stored canonical avatar spec, if any.
#[must_use]
pub fn read_avatar_spec(w: &World, who: ObjId) -> Option<String> {
    let raw = w.attr(who, AVATAR_ATTR).and_then(Attr::as_text)?;
    AvatarSpec::parse(raw).ok().map(|s| s.to_wire())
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
        "room_id": room.map(|id| id.to_string()),
        "avatars": avatars,
    })
}

fn broadcast_avatar_delta(
    feed: &PanelFeedHandle,
    ctx: &mut Ctx<'_>,
    subject: ObjId,
    room: ObjId,
    spec: Option<&str>,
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
        match spec {
            Some(s) => Value::String(s.to_owned()),
            None => Value::Null,
        },
    );
    let payload = json!({
        "schema_version": AVATAR_SCHEMA_VERSION,
        "room_id": room.to_string(),
        "updates": updates,
    });

    for observer in recipients {
        feed.delta_to(ctx, Audience::Actor(observer), payload.clone());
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
        let (who, room, include_subject) = match *ev {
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
        let spec = read_avatar_spec(ctx.w, who);
        let include_subject = include_subject && spec.is_some();
        broadcast_avatar_delta(&self.feed, ctx, who, room, spec.as_deref(), include_subject);
    }
}

fn avatar_command(feed: &PanelFeedHandle, ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim();

    if ctx.switches.has("reset") {
        ctx.w
            .remove_attr(ctx.actor, AVATAR_ATTR)
            .map_err(|e| CmdError::msg(format!("Could not reset avatar: {e}")))?;
        ctx.out
            .info(ctx.actor, "Avatar appearance reset to default.");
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
        ctx.out
            .info(ctx.actor, format!("Avatar updated: {}.", parsed.summary()));
        if let Some(room) = ctx.w.get(ctx.actor).and_then(|o| o.location) {
            broadcast_avatar_delta(feed, ctx, ctx.actor, room, Some(&wire), true);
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

    match read_avatar_spec(ctx.w, ctx.actor).and_then(|s| AvatarSpec::parse(&s).ok()) {
        Some(spec) => {
            ctx.out.info(
                ctx.actor,
                format!("Avatar: {} [{}]", spec.summary(), spec.to_wire()),
            );
        }
        None => {
            ctx.out.info(
                ctx.actor,
                "No custom avatar saved yet. Customize in the Character Sheet or use +avatar/set <spec>.",
            );
        }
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

    let observer: Arc<dyn WorldObserver> = Arc::new(AvatarMoveObserver { feed });
    reg.subscribe_moved("tacsim_avatar_sync", 1, Arc::clone(&observer))?;
    reg.subscribe(WorldEventKind::Connected, observer);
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
    }
}
