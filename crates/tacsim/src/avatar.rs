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

use mush_core::module::{ModError, Registrar};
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
                if let Some(hc) = context
                    && !hc.can_perceive(looker, c)
                {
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
        let WorldEvent::Moved { who, to, .. } = *ev else {
            return;
        };
        let is_player = ctx.w.get(who).is_some_and(|o| o.kind == ObjKind::Player);
        if !is_player {
            return;
        }
        let Some(spec) = read_avatar_spec(ctx.w, who) else {
            return;
        };
        broadcast_avatar_delta(&self.feed, ctx, who, to, Some(&spec), false);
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
            let keyframe = build_avatar_keyframe(None, ctx.w, ctx.actor);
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
            let keyframe = build_avatar_keyframe(None, ctx.w, ctx.actor);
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
    let keyframe = build_avatar_keyframe(None, ctx.w, ctx.actor);
    feed.keyframe(ctx, keyframe);
    Ok(())
}

/// Register the `+avatar` command, `"tacsim.avatar"` panel feed/query, and
/// live room-entry avatar sync observer.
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

    reg.subscribe_moved(
        "tacsim_avatar_sync",
        1,
        Arc::new(AvatarMoveObserver { feed }),
    )?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::action_state::{DetachedTypedState, TypedStateLens};
    use mush_core::module::GameModule;
    use mush_core::{Engine, GOD, LIMBO, Outbox, dispatch};

    const DETACHED: TypedStateLens<'static> = TypedStateLens::Detached(DetachedTypedState::Repl);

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

    fn boot_avatar_world() -> (World, mush_core::ModuleComposition) {
        let (w, reg) = mush_testkit::boot_world();
        let comp = Engine::compose_modules(reg, vec![Box::new(AvatarTestModule)])
            .expect("compose avatar module");
        (w, comp)
    }

    fn spawn_connected_player(w: &mut World, name: &str, room: ObjId) -> ObjId {
        let id = w
            .create(ObjKind::Player, name, GOD, Some(room))
            .expect("create player");
        w.set_connected(id, true);
        id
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
        let (mut w, comp) = boot_avatar_world();
        let reg = comp.registry();
        let other_room = w
            .create(ObjKind::Room, "Other Bay", GOD, None)
            .expect("other room");
        let alice = spawn_connected_player(&mut w, "Alice", LIMBO);
        let bob = spawn_connected_player(&mut w, "Bob", LIMBO);
        let carol = spawn_connected_player(&mut w, "Carol", other_room);

        let mut out = Outbox::new();
        dispatch(
            &reg,
            &mut w,
            alice,
            "+avatar/set v1:a=astra;f=1;h=3;b=1;hc=8;ht=10;e=8;o=2;g=25;p=2244aa;x=55eeff",
            &mut out,
            DETACHED,
        );

        let saved = read_avatar_spec(&w, alice).expect("alice avatar persisted");
        assert!(
            saved.starts_with("v1:a=astra;f=1;h=3;b=1;hc=8;ht=10;e=8;o=2;g=25;p=2244aa;x=55eeff")
        );

        // Alice and Bob (same room) receive live delta; Carol (other room) does not.
        let mut saw_alice = false;
        let mut saw_bob = false;
        let mut saw_carol = false;
        for (aud, ev) in out.events() {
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
        let ev = q.query(&w, bob, &json!({})).expect("avatar query succeeds");
        let OutputEvent::Panel { data, .. } = ev else {
            panic!("expected panel keyframe");
        };
        assert_eq!(
            data["avatars"][alice.to_string()].as_str(),
            Some(saved.as_str())
        );

        // Reset clears attribute and notifies Bob with null update.
        let mut reset_out = Outbox::new();
        dispatch(
            &reg,
            &mut w,
            alice,
            "+avatar/reset",
            &mut reset_out,
            DETACHED,
        );
        assert!(read_avatar_spec(&w, alice).is_none());
        let bob_saw_reset = reset_out.events().iter().any(|(aud, ev)| {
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

    #[test]
    fn avatar_query_respects_dark_and_offline_players() {
        let (mut w, _reg) = boot_avatar_world();
        let alice = spawn_connected_player(&mut w, "Alice", LIMBO);
        let dark_bob = spawn_connected_player(&mut w, "DarkBob", LIMBO);
        let offline = w
            .create(ObjKind::Player, "Offline", GOD, Some(LIMBO))
            .expect("offline");

        w.set_flag(dark_bob, Flags::DARK, true).expect("set dark");
        let spec = AvatarSpec::default_for(AvatarArchetype::Celeste).to_wire();
        w.set_attr(dark_bob, AVATAR_ATTR, Attr::text(spec.as_str(), dark_bob))
            .expect("attr");
        w.set_attr(offline, AVATAR_ATTR, Attr::text(spec.as_str(), offline))
            .expect("attr");

        let ev = AvatarQuery
            .query(&w, alice, &json!({}))
            .expect("query succeeds");
        let OutputEvent::Panel { data, .. } = ev else {
            panic!("expected panel");
        };
        assert!(data["avatars"].get(dark_bob.to_string()).is_none());
        assert!(data["avatars"].get(offline.to_string()).is_none());
    }
}
