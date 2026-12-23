export type AvatarArchetype =
  | "trooper_m"
  | "trooper_f"
  | "cyber_m"
  | "cyber_f"
  | "astra"
  | "celeste";

export const AVATAR_FEED = "tacsim.avatar";
export const AVATAR_STORAGE_KEY = "tacsim.lastAvatarSpec";

export const AVATAR_GEAR = {
  Headgear: 1 << 0,
  Visor: 1 << 1,
  Backpack: 1 << 2,
  OuterLayer: 1 << 3,
  Accessories: 1 << 4,
  Weathered: 1 << 5,
} as const;

export type AvatarGearBit = (typeof AVATAR_GEAR)[keyof typeof AVATAR_GEAR];

export interface AvatarColorSwatch {
  name: string;
  hex: string;
}

export interface AvatarProfile {
  archetype: AvatarArchetype;
  face: number;
  hair: number;
  bangs: number;
  hairColor: number;
  hairTip: number; // 0 = match root, 1..12 = HAIR_SWATCHES[hairTip - 1]
  eyes: number;
  outfit: number;
  gear: number;
  primaryHex: string;
  accentHex: string;
}

export const AVATAR_ARCHETYPES: ReadonlyArray<{ id: AvatarArchetype; label: string; isFemale: boolean }> = [
  { id: "trooper_m", label: "Trooper (M)", isFemale: false },
  { id: "trooper_f", label: "Trooper (F)", isFemale: true },
  { id: "cyber_m", label: "Street Fighter (M)", isFemale: false },
  { id: "cyber_f", label: "Street Fighter (F)", isFemale: true },
  { id: "astra", label: "Astra", isFemale: true },
  { id: "celeste", label: "Celeste", isFemale: true },
];

export const HAIR_SWATCHES: ReadonlyArray<AvatarColorSwatch> = [
  { name: "Obsidian", hex: "17171c" },
  { name: "Espresso", hex: "38261e" },
  { name: "Chestnut", hex: "69422b" },
  { name: "Auburn", hex: "8d2d22" },
  { name: "Copper", hex: "c8622a" },
  { name: "Blonde", hex: "d9b772" },
  { name: "Silver", hex: "aeb6c4" },
  { name: "Frost", hex: "e8eef6" },
  { name: "Cyan", hex: "2ad2e8" },
  { name: "Cobalt", hex: "2b5be0" },
  { name: "Violet", hex: "9b48e8" },
  { name: "Crimson", hex: "d92b5a" },
];

export const EYE_NAMES: ReadonlyArray<string> = [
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

export const EYE_HEX_PALETTE: ReadonlyArray<string> = [
  "6b4423",
  "3b82f6",
  "22c55e",
  "94a3b8",
  "f59e0b",
  "a855f7",
  "ef4444",
  "38bdf8",
  "818cf8",
  "ec4899",
  "14b8a6",
  "22d3ee",
];

// No swatch and no outfit is named for a fleet, a side or a rank: a look tells none of them (Q-53-18).
export const OUTFIT_NAMES: ReadonlyArray<string> = [
  "Standard",
  "Stealth Dark",
  "Deep Blue",
  "Crimson",
  "Emerald",
  "Custom Trim",
];

/** The suit color of every outfit but the last, which takes the player's own. */
export const OUTFIT_BASE_HEX: ReadonlyArray<string> = ["365a82", "242a34", "264c8f", "8f2a36", "2d6448"];

export const PRIMARY_SWATCHES: ReadonlyArray<AvatarColorSwatch> = [
  { name: "Slate Blue", hex: "365a82" },
  { name: "Carbon Black", hex: "222832" },
  { name: "Orbital White", hex: "cfd8e3" },
  { name: "Deep Crimson", hex: "9c2b34" },
  { name: "Moss Green", hex: "3e5e46" },
  { name: "Cobalt Core", hex: "26498c" },
  { name: "Amethyst", hex: "5d3880" },
  { name: "Rust Amber", hex: "9b5b2a" },
];

export const ACCENT_SWATCHES: ReadonlyArray<AvatarColorSwatch> = [
  { name: "Ice Cyan", hex: "33ddff" },
  { name: "Mint Signal", hex: "38f09c" },
  { name: "Solar Gold", hex: "ffbb38" },
  { name: "Plasma Red", hex: "ff4655" },
  { name: "Neon Violet", hex: "be64ff" },
  { name: "Azure Pulse", hex: "4d8cff" },
  { name: "Laser Lime", hex: "a4f038" },
  { name: "Arctic White", hex: "e8f5ff" },
];

export function maxFaceForArchetype(arch: AvatarArchetype): number {
  switch (arch) {
    case "trooper_m":
      return 5;
    case "cyber_f":
      return 4;
    case "trooper_f":
    case "cyber_m":
      return 2;
    case "astra":
    case "celeste":
      return 1;
  }
}

export function maxHairForArchetype(arch: AvatarArchetype): number {
  switch (arch) {
    case "trooper_m":
      return 7;
    case "astra":
      return 3;
    default:
      return 2;
  }
}

export function maxBangsForArchetype(arch: AvatarArchetype): number {
  switch (arch) {
    case "trooper_m":
      return 0;
    case "cyber_m":
      return 3;
    default:
      return 1;
  }
}

/** Whether the tips of the hair can have a color of their own. Two of the bodies have hair of one color. */
export function avatarHasTips(arch: AvatarArchetype): boolean {
  return arch !== "astra" && arch !== "celeste";
}

export function defaultGearForArchetype(arch: AvatarArchetype): number {
  switch (arch) {
    case "trooper_m":
    case "trooper_f":
      return AVATAR_GEAR.Backpack;
    case "cyber_m":
    case "cyber_f":
      return AVATAR_GEAR.Backpack | AVATAR_GEAR.OuterLayer | AVATAR_GEAR.Accessories;
    case "astra":
      return AVATAR_GEAR.Accessories;
    case "celeste":
      return AVATAR_GEAR.OuterLayer;
  }
}

export function faceLabel(arch: AvatarArchetype, face: number): string {
  if (arch === "trooper_m") {
    const labels = [
      "Jose - Fair",
      "Jose - Warm",
      "Jose - Deep",
      "Minho - Fair",
      "Minho - Warm",
      "Minho - Deep",
    ];
    return labels[Math.max(0, Math.min(labels.length - 1, face))] ?? "Jose - Fair";
  }
  if (arch === "trooper_f") {
    return ["Fair Skin", "Warm Skin", "Deep Skin"][Math.max(0, Math.min(2, face))] ?? "Fair Skin";
  }
  if (arch === "cyber_m") {
    return ["Classic", "Rugged", "Chiseled"][Math.max(0, Math.min(2, face))] ?? "Classic";
  }
  if (arch === "cyber_f") {
    return `Look 0${Math.max(0, Math.min(4, face)) + 1}`;
  }
  if (arch === "astra") {
    return face === 1 ? "Circuit Glow" : "Standard";
  }
  return face === 1 ? "Warm Complexion" : "Standard";
}

export function hairLabel(arch: AvatarArchetype, hair: number): string {
  if (arch === "trooper_m") {
    const labels = [
      "Buzzcut",
      "Short Crop",
      "Tactical Fade",
      "Wavy Sweep",
      "Dreadlocks",
      "Spiked",
      "Slick Back",
      "Medium Tousled",
    ];
    return labels[Math.max(0, Math.min(labels.length - 1, hair))] ?? "Buzzcut";
  }
  if (arch === "astra") {
    const labels = ["Short Cut", "Shoulder Mid", "Long Flow", "High Ponytail"];
    return labels[Math.max(0, Math.min(labels.length - 1, hair))] ?? "Short Cut";
  }
  return `Style ${Math.max(0, Math.min(2, hair)) + 1}`;
}

export function bangsLabel(arch: AvatarArchetype, bangs: number): string {
  const max = maxBangsForArchetype(arch);
  if (max === 0) return "None";
  if (bangs <= 0) return "Off";
  return max > 1 ? `Fringe ${bangs}` : "On";
}

export function gearToggleLabel(arch: AvatarArchetype, bit: AvatarGearBit): string | null {
  switch (bit) {
    case AVATAR_GEAR.Headgear:
      if (arch === "trooper_m" || arch === "trooper_f") return "Helmet";
      if (arch === "cyber_m" || arch === "cyber_f") return "Cyber Mask";
      if (arch === "astra") return "Hood";
      return null;
    case AVATAR_GEAR.Visor:
      if (arch === "trooper_m" || arch === "trooper_f") return "Visor Glass";
      if (arch === "cyber_m" || arch === "cyber_f") return "Mask Glass";
      if (arch === "astra") return "Alt Ornament";
      return null;
    case AVATAR_GEAR.Backpack:
      return arch === "astra" || arch === "celeste" ? null : "Backpack";
    case AVATAR_GEAR.OuterLayer:
      if (arch === "cyber_m" || arch === "cyber_f") return "Jacket";
      if (arch === "astra") return "Scarf";
      if (arch === "celeste") return "Over-Cloak";
      return null;
    case AVATAR_GEAR.Accessories:
      if (arch === "trooper_f") return "Earrings";
      if (arch === "cyber_m") return "Belts & Bracers";
      if (arch === "cyber_f") return "Belts & Earrings";
      if (arch === "astra") return "Head Ornament";
      return null;
    case AVATAR_GEAR.Weathered:
      return arch === "astra" || arch === "celeste" ? null : "Field Wear";
    default:
      return null;
  }
}

/** The gear that this body can wear. The server saves no other bit. */
function gearMask(arch: AvatarArchetype): number {
  return Object.values(AVATAR_GEAR).reduce((mask, bit) => (gearToggleLabel(arch, bit) ? mask | bit : mask), 0);
}

/** What covers the head: a helmet hides all of it, a mask the face, and a hood the hair. */
export function avatarHeadCover(p: AvatarProfile): "none" | "helmet" | "mask" | "hood" {
  if ((p.gear & AVATAR_GEAR.Headgear) === 0) return "none";
  if (p.archetype === "astra") return "hood";
  return p.archetype === "cyber_m" || p.archetype === "cyber_f" ? "mask" : "helmet";
}

/** The small pieces that show, by the names that the game's line has for them. A helmet and a hood cover those of the head. */
export function avatarAccessories(p: AvatarProfile): ReadonlyArray<"belts" | "bracers" | "earrings" | "head ornament"> {
  if ((p.gear & AVATAR_GEAR.Accessories) === 0) return [];
  if (p.archetype === "cyber_m") return ["belts", "bracers"];
  if (p.archetype === "cyber_f") return ["belts", "earrings"];
  if (avatarHeadCover(p) !== "none") return [];
  if (p.archetype === "astra") return ["head ornament"];
  return p.archetype === "trooper_f" ? ["earrings"] : [];
}

/** What hangs behind the head. */
export function avatarHairShape(p: AvatarProfile): "short" | "back" | "long" | "ponytail" {
  if (p.archetype === "trooper_m") return p.hair === 4 || p.hair === 7 ? "back" : "short";
  if (p.archetype === "astra") return (["short", "back", "long", "ponytail"] as const)[p.hair] ?? "short";
  return p.hair > 0 ? "back" : "short";
}

/** Two of the packs have bangs for their third hairstyle alone. */
export function avatarBangsShow(p: AvatarProfile): boolean {
  return p.bangs > 0 && (p.hair === 2 || !["trooper_f", "cyber_f"].includes(p.archetype));
}

export function createDefaultAvatar(archetype: AvatarArchetype = "trooper_f"): AvatarProfile {
  return {
    archetype,
    face: 0,
    hair: archetype === "trooper_m" ? 7 : 0,
    bangs: 0,
    hairColor: 1,
    hairTip: 0,
    eyes: 1,
    outfit: 0,
    gear: defaultGearForArchetype(archetype),
    primaryHex: "365a82",
    accentHex: "33ddff",
  };
}

export function sanitizeHex6(raw: string | null | undefined, fallback: string): string {
  if (!raw) return fallback;
  const clean = raw.trim().replace(/^#/, "").toLowerCase();
  return /^[0-9a-f]{6}$/.test(clean) ? clean : fallback;
}

export function clampAvatarProfile(p: AvatarProfile): AvatarProfile {
  const arch = p.archetype;
  return {
    archetype: arch,
    face: Math.max(0, Math.min(maxFaceForArchetype(arch), Math.trunc(p.face))),
    hair: Math.max(0, Math.min(maxHairForArchetype(arch), Math.trunc(p.hair))),
    bangs: Math.max(0, Math.min(maxBangsForArchetype(arch), Math.trunc(p.bangs))),
    hairColor: Math.max(0, Math.min(11, Math.trunc(p.hairColor))),
    hairTip: Math.max(0, Math.min(12, Math.trunc(p.hairTip))),
    eyes: Math.max(0, Math.min(11, Math.trunc(p.eyes))),
    outfit: Math.max(0, Math.min(5, Math.trunc(p.outfit))),
    gear: Math.trunc(p.gear) & gearMask(arch),
    primaryHex: sanitizeHex6(p.primaryHex, "365a82"),
    accentHex: sanitizeHex6(p.accentHex, "33ddff"),
  };
}

export function switchAvatarArchetype(cur: AvatarProfile, next: AvatarArchetype): AvatarProfile {
  if (cur.archetype === next) return cur;
  return clampAvatarProfile({
    ...cur,
    archetype: next,
    hair: next === "trooper_m" && cur.hair === 0 ? 7 : cur.hair,
    gear: defaultGearForArchetype(next),
  });
}

export function parseArchetype(raw: string): AvatarArchetype | null {
  switch (raw.trim().toLowerCase()) {
    case "trooper_m":
    case "stellar_trooper_m":
    case "0":
      return "trooper_m";
    case "trooper_f":
    case "stellar_trooper_f":
    case "1":
      return "trooper_f";
    case "cyber_m":
    case "street_fighter_m":
    case "2":
      return "cyber_m";
    case "cyber_f":
    case "street_fighter_f":
    case "3":
      return "cyber_f";
    case "astra":
    case "stellar_girl_astra":
    case "4":
      return "astra";
    case "celeste":
    case "stellar_girl_celeste":
    case "5":
      return "celeste";
    default:
      return null;
  }
}

export function encodeAvatarSpec(profile: AvatarProfile): string {
  const p = clampAvatarProfile(profile);
  return `v1:a=${p.archetype};f=${p.face};h=${p.hair};b=${p.bangs};hc=${p.hairColor};ht=${p.hairTip};e=${p.eyes};o=${p.outfit};g=${p.gear};p=${p.primaryHex};x=${p.accentHex}`;
}

/** Reads a look by the server's own rules: what it refuses is null here. */
export function parseAvatarSpec(raw: string | null | undefined): AvatarProfile | null {
  if (!raw || typeof raw !== "string") return null;
  const trimmed = raw.trim();
  if (!trimmed || trimmed.length > 160) return null;

  let body = trimmed;
  if (body.startsWith("v1:")) {
    body = body.slice(3);
  } else if (body.includes(":")) {
    return null;
  }

  let arch: AvatarArchetype | null = null;
  let face: number | null = null;
  let hair: number | null = null;
  let bangs: number | null = null;
  let hairColor: number | null = null;
  let hairTip: number | null = null;
  let eyes: number | null = null;
  let outfit: number | null = null;
  let gear: number | null = null;
  let primaryHex: string | null = null;
  let accentHex: string | null = null;

  for (const seg of body.split(";")) {
    const part = seg.trim();
    if (!part) continue;
    const eq = part.indexOf("=");
    if (eq <= 0 || eq >= part.length - 1) return null;
    const key = part.slice(0, eq).trim().toLowerCase();
    const val = part.slice(eq + 1).trim();
    const num = /^\d+$/.test(val) ? Number.parseInt(val, 10) : Number.NaN;
    switch (key) {
      case "a":
      case "archetype": {
        const parsed = parseArchetype(val);
        if (!parsed) return null;
        arch = parsed;
        break;
      }
      case "f":
      case "face":
        if (!Number.isInteger(num) || num > 5) return null;
        face = num;
        break;
      case "h":
      case "hair":
        if (!Number.isInteger(num) || num > 7) return null;
        hair = num;
        break;
      case "b":
      case "bangs":
        if (!Number.isInteger(num) || num > 3) return null;
        bangs = num;
        break;
      case "hc":
      case "hair_color":
        if (!Number.isInteger(num) || num > 11) return null;
        hairColor = num;
        break;
      case "ht":
      case "hair_tip":
        if (!Number.isInteger(num) || num > 12) return null;
        hairTip = num;
        break;
      case "e":
      case "eyes":
        if (!Number.isInteger(num) || num > 11) return null;
        eyes = num;
        break;
      case "o":
      case "outfit":
        if (!Number.isInteger(num) || num > 5) return null;
        outfit = num;
        break;
      case "g":
      case "gear":
        if (!Number.isInteger(num) || num > 63) return null;
        gear = num;
        break;
      case "p":
      case "primary": {
        const hex = sanitizeHex6(val, "");
        if (!hex) return null;
        primaryHex = hex;
        break;
      }
      case "x":
      case "accent": {
        const hex = sanitizeHex6(val, "");
        if (!hex) return null;
        accentHex = hex;
        break;
      }
      default:
        return null;
    }
  }

  const base = createDefaultAvatar(arch ?? "trooper_f");
  if ((face ?? 0) > maxFaceForArchetype(base.archetype)) return null;
  if ((hair ?? 0) > maxHairForArchetype(base.archetype)) return null;
  if ((bangs ?? 0) > maxBangsForArchetype(base.archetype)) return null;
  return clampAvatarProfile({
    archetype: base.archetype,
    face: face ?? base.face,
    hair: hair ?? base.hair,
    bangs: bangs ?? base.bangs,
    hairColor: hairColor ?? base.hairColor,
    hairTip: hairTip ?? base.hairTip,
    eyes: eyes ?? base.eyes,
    outfit: outfit ?? base.outfit,
    gear: gear ?? base.gear,
    primaryHex: primaryHex ?? base.primaryHex,
    accentHex: accentHex ?? base.accentHex,
  });
}

export function resolveAvatarSuitHex(profile: AvatarProfile): number {
  const hex = OUTFIT_BASE_HEX[profile.outfit] ?? sanitizeHex6(profile.primaryHex, "365a82");
  return Number.parseInt(hex, 16);
}

/** The plates of the suit: pale steel, or the player's own second color with the last outfit. */
export function resolveAvatarTrimHex(profile: AvatarProfile): number {
  return OUTFIT_BASE_HEX[profile.outfit] ? 0xb6cadc : resolveAvatarAccentHex(profile);
}

export function resolveAvatarAccentHex(profile: AvatarProfile): number {
  return Number.parseInt(sanitizeHex6(profile.accentHex, "33ddff"), 16);
}

export function resolveAvatarHairHex(profile: AvatarProfile): number {
  const sw = HAIR_SWATCHES[Math.max(0, Math.min(HAIR_SWATCHES.length - 1, profile.hairColor))];
  return Number.parseInt(sw?.hex ?? "38261e", 16);
}

export function resolveAvatarHairTipHex(profile: AvatarProfile): number {
  if (profile.hairTip <= 0 || !avatarHasTips(profile.archetype)) return resolveAvatarHairHex(profile);
  const sw = HAIR_SWATCHES[Math.max(0, Math.min(HAIR_SWATCHES.length - 1, profile.hairTip - 1))];
  return Number.parseInt(sw?.hex ?? "38261e", 16);
}

export function resolveAvatarSkinHex(profile: AvatarProfile): number {
  const tones = [0xe2baa0, 0xc99676, 0x8d5b3e];
  // Astra's second face has circuits on it, and not another tone.
  const idx = profile.archetype === "astra" ? 0 : profile.face % tones.length;
  return tones[idx] ?? 0xe2baa0;
}

export function resolveAvatarEyeHex(profile: AvatarProfile): number {
  const hex = EYE_HEX_PALETTE[Math.max(0, Math.min(EYE_HEX_PALETTE.length - 1, profile.eyes))] ?? "3b82f6";
  return Number.parseInt(hex, 16);
}

export function randomizeAvatarProfile(current: AvatarProfile, rand = Math.random): AvatarProfile {
  const arch = current.archetype;
  const pickInt = (maxInclusive: number) => Math.floor(rand() * (maxInclusive + 1));
  let gear = defaultGearForArchetype(arch);
  if (gearToggleLabel(arch, AVATAR_GEAR.Headgear) && rand() < 0.35) {
    gear |= AVATAR_GEAR.Headgear;
  }
  if (gearToggleLabel(arch, AVATAR_GEAR.Visor) && (gear & AVATAR_GEAR.Headgear) !== 0 && rand() < 0.5) {
    gear |= AVATAR_GEAR.Visor;
  }
  if (gearToggleLabel(arch, AVATAR_GEAR.OuterLayer)) {
    gear = rand() < 0.65 ? gear | AVATAR_GEAR.OuterLayer : gear & ~AVATAR_GEAR.OuterLayer;
  }
  if (gearToggleLabel(arch, AVATAR_GEAR.Accessories)) {
    gear = rand() < 0.55 ? gear | AVATAR_GEAR.Accessories : gear & ~AVATAR_GEAR.Accessories;
  }
  return clampAvatarProfile({
    archetype: arch,
    face: pickInt(maxFaceForArchetype(arch)),
    hair: pickInt(maxHairForArchetype(arch)),
    bangs: pickInt(maxBangsForArchetype(arch)),
    hairColor: pickInt(11),
    hairTip: rand() < 0.25 ? 1 + pickInt(11) : 0,
    eyes: pickInt(11),
    outfit: pickInt(5),
    gear,
    primaryHex: PRIMARY_SWATCHES[pickInt(PRIMARY_SWATCHES.length - 1)]?.hex ?? "365a82",
    accentHex: ACCENT_SWATCHES[pickInt(ACCENT_SWATCHES.length - 1)]?.hex ?? "33ddff",
  });
}

export function avatarStorageKeyForCharacter(characterId?: string | null): string {
  const clean = (characterId ?? "").trim();
  return clean.length > 0 ? `${AVATAR_STORAGE_KEY}:${clean}` : AVATAR_STORAGE_KEY;
}

export function loadLocalAvatar(characterId?: string | null): AvatarProfile {
  try {
    if (typeof localStorage !== "undefined") {
      // Review B-38: Key avatar persistence by character id so switching characters never
      // leaks the prior character's look onto the next character.
      const key = avatarStorageKeyForCharacter(characterId);
      const raw = localStorage.getItem(key);
      const parsed = parseAvatarSpec(raw);
      if (parsed) return parsed;
    }
  } catch {
    // Ignore storage quota or SSR errors.
  }
  return createDefaultAvatar("trooper_f");
}

export function saveLocalAvatar(profile: AvatarProfile, characterId?: string | null): void {
  try {
    if (typeof localStorage !== "undefined") {
      localStorage.setItem(avatarStorageKeyForCharacter(characterId), encodeAvatarSpec(profile));
    }
  } catch {
    // Ignore storage errors.
  }
}

export function clearLocalAvatar(characterId?: string | null): void {
  try {
    if (typeof localStorage !== "undefined") {
      localStorage.removeItem(avatarStorageKeyForCharacter(characterId));
    }
  } catch {
    // Ignore storage errors.
  }
}
