// Visual Sprite Sheet Pixel Editor & Live Animation Player model for
// `crates/mush-pixel/looks/*.json` (`sprites` object, mirroring
// `crates/mush-pixel/src/look.rs` `parse_sheet` & D-22-7 / D-22-9 invariants).
import type { JsonValue } from "../proto";

export const SPRITE_MAX = 96;
export const MOVING_MIN_FRAMES = 2;
export const MOVING_MAX_FRAMES = 4;

export const SPRITE_MATERIALS = [
  "team-dark",
  "team",
  "team-light",
  "black",
  "steel-dark",
  "steel",
  "steel-light",
  "pale",
  "rubber",
  "rubber-light",
  "lamp",
] as const;

export type SpriteMaterial = (typeof SPRITE_MATERIALS)[number];

export const ALL_FACINGS = [
  "front",
  "front_right",
  "right",
  "rear_right",
  "rear",
  "rear_left",
  "left",
  "front_left",
] as const;

export type SpriteFacing = (typeof ALL_FACINGS)[number];

export const REQUIRED_FACINGS: readonly SpriteFacing[] = ["front", "rear", "right"];
export const DIAGONAL_FACINGS: readonly SpriteFacing[] = [
  "front_right",
  "rear_right",
  "rear_left",
  "front_left",
];

export type TeamSwatchId = "cobalt" | "crimson" | "amber" | "emerald" | "ghost";

export interface TeamSwatchPalette {
  id: TeamSwatchId;
  label: string;
  dark: string;
  mid: string;
  light: string;
}

export const TEAM_SWATCHES: readonly TeamSwatchPalette[] = [
  { id: "cobalt", label: "Cobalt", dark: "#1d4f8a", mid: "#3b82f6", light: "#93c5fd" },
  { id: "crimson", label: "Crimson", dark: "#881b2c", mid: "#e11d48", light: "#fda4af" },
  { id: "amber", label: "Amber", dark: "#92400e", mid: "#f59e0b", light: "#fde68a" },
  { id: "emerald", label: "Emerald", dark: "#065f46", mid: "#10b981", light: "#6ee7b7" },
  { id: "ghost", label: "Ghost", dark: "#475569", mid: "#94a3b8", light: "#e2e8f0" },
];

export interface SpritePaletteEntry {
  glyph: string;
  material: SpriteMaterial;
}

export interface SpriteFacingModel {
  still: string[];
  moving: string[][];
  wreck: string[] | null;
  muzzles: Record<string, [number, number]>;
}

export interface SpriteSheetModel {
  width: number;
  height: number;
  anchor: [number, number];
  palette: SpritePaletteEntry[];
  /** Palette entries whose material the game does not know, as written. Only the author can mend them. */
  unknownPalette?: Record<string, JsonValue>;
  facings: Partial<Record<SpriteFacing, SpriteFacingModel>>;
  wreck: string[][];
}

export type SpriteFrameTarget =
  | { kind: "still"; facing: SpriteFacing }
  | { kind: "moving"; facing: SpriteFacing; index: number }
  | { kind: "facing_wreck"; facing: SpriteFacing }
  | { kind: "sheet_wreck"; index: number };

export interface SpriteValidationIssue {
  severity: "error" | "warning";
  message: string;
}

export interface SpriteMuzzleAuditFinding {
  code: "UNKNOWN_MUZZLE_WEAPON" | "MISSING_PRIMARY_MUZZLE";
  facing: SpriteFacing;
  weaponId: string;
  message: string;
}

export interface SpriteMuzzleAuditReport {
  boundWeaponSlots: string[];
  pinnedWeapons: string[];
  findings: SpriteMuzzleAuditFinding[];
  score: number;
}

const DEFAULT_STARTER_PALETTE: SpritePaletteEntry[] = [
  { glyph: "d", material: "team-dark" },
  { glyph: "t", material: "team" },
  { glyph: "l", material: "team-light" },
  { glyph: "k", material: "black" },
  { glyph: "s", material: "steel-dark" },
  { glyph: "m", material: "steel" },
  { glyph: "h", material: "steel-light" },
  { glyph: "p", material: "pale" },
  { glyph: "r", material: "rubber" },
  { glyph: "u", material: "rubber-light" },
  { glyph: "g", material: "lamp" },
];

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function isSpriteMaterial(s: string): s is SpriteMaterial {
  return (SPRITE_MATERIALS as readonly string[]).includes(s);
}

function isSpriteFacing(s: string): s is SpriteFacing {
  return (ALL_FACINGS as readonly string[]).includes(s);
}

function readPair(v: unknown, fallback: [number, number]): [number, number] {
  if (!Array.isArray(v) || v.length < 2) return fallback;
  const x = typeof v[0] === "number" && Number.isFinite(v[0]) ? Math.floor(v[0]) : fallback[0];
  const y = typeof v[1] === "number" && Number.isFinite(v[1]) ? Math.floor(v[1]) : fallback[1];
  return [x, y];
}

function readRows(v: unknown): string[] {
  if (!Array.isArray(v)) return [];
  return v.filter((r): r is string => typeof r === "string");
}

function mirrorRowsHorizontally(rows: string[]): string[] {
  return rows.map((row) => [...row].reverse().join(""));
}

function padOrCropRows(rows: string[], width: number, height: number): string[] {
  const out: string[] = [];
  for (let y = 0; y < height; y++) {
    const src = rows[y] ?? "";
    const chars = [...src];
    if (chars.length >= width) {
      out.push(chars.slice(0, width).join(""));
    } else {
      out.push(chars.join("") + ".".repeat(width - chars.length));
    }
  }
  return out;
}

/** Resolve one of the 11 closed `mush-pixel` `Material` values to an RGB hex string. */
export function resolveMaterialColor(
  material: SpriteMaterial,
  teamId: TeamSwatchId = "cobalt",
): string {
  const team = TEAM_SWATCHES.find((t) => t.id === teamId) ?? TEAM_SWATCHES[0]!;
  switch (material) {
    case "team-dark":
      return team.dark;
    case "team":
      return team.mid;
    case "team-light":
      return team.light;
    case "black":
      return "#11161f";
    case "steel-dark":
      return "#465160";
    case "steel":
      return "#7d8b9e";
    case "steel-light":
      return "#bcc6d4";
    case "pale":
      return "#eef4fb";
    case "rubber":
      return "#2c313a";
    case "rubber-light":
      return "#49515e";
    case "lamp":
      return "#ffd659";
  }
}

/** Parse the optional `sprites` sheet inside a look JSON document. */
export function parseSpriteSheet(doc: JsonValue | null): SpriteSheetModel | null {
  if (!isRecord(doc) || !isRecord(doc.sprites)) return null;
  const sp = doc.sprites;
  const [width, height] = readPair(sp.size, [16, 14]);
  const anchor = readPair(sp.anchor, [Math.floor(width / 2), Math.max(0, height - 1)]);

  const palette: SpritePaletteEntry[] = [];
  const unknownPalette: Record<string, JsonValue> = {};
  if (isRecord(sp.palette)) {
    for (const [glyph, rawMat] of Object.entries(sp.palette)) {
      if (typeof rawMat === "string" && isSpriteMaterial(rawMat)) {
        palette.push({ glyph, material: rawMat });
      } else {
        unknownPalette[glyph] = rawMat as JsonValue;
      }
    }
  }

  const facings: Partial<Record<SpriteFacing, SpriteFacingModel>> = {};
  if (isRecord(sp.facings)) {
    for (const [fName, rawFacing] of Object.entries(sp.facings)) {
      if (!isSpriteFacing(fName) || !isRecord(rawFacing)) continue;
      const still = readRows(rawFacing.still);
      const moving: string[][] = Array.isArray(rawFacing.moving)
        ? rawFacing.moving.map((f) => readRows(f))
        : [];
      const wreck = Array.isArray(rawFacing.wreck) ? readRows(rawFacing.wreck) : null;
      const muzzles: Record<string, [number, number]> = {};
      if (isRecord(rawFacing.muzzles)) {
        for (const [wKey, coords] of Object.entries(rawFacing.muzzles)) {
          muzzles[wKey] = readPair(coords, [0, 0]);
        }
      }
      facings[fName] = { still, moving, wreck, muzzles };
    }
  }

  const wreck: string[][] = Array.isArray(sp.wreck)
    ? sp.wreck.map((f) => readRows(f))
    : [];

  return {
    width,
    height,
    anchor,
    palette,
    ...(Object.keys(unknownPalette).length > 0 ? { unknownPalette } : {}),
    facings,
    wreck,
  };
}

/** Serialize a `SpriteSheetModel` (or remove `sprites` when `null`) back onto a look JSON doc. */
export function applySpriteSheetToDoc(
  originalDoc: JsonValue | null,
  sheet: SpriteSheetModel | null,
): JsonValue {
  const base: Record<string, JsonValue> = isRecord(originalDoc)
    ? (JSON.parse(JSON.stringify(originalDoc)) as Record<string, JsonValue>)
    : {};
  if (!sheet) {
    delete base.sprites;
    return base;
  }

  const paletteObj: Record<string, JsonValue> = { ...sheet.unknownPalette };
  for (const entry of sheet.palette) {
    if (entry.glyph.length === 1 && entry.glyph !== ".") {
      paletteObj[entry.glyph] = entry.material;
    }
  }

  const facingsObj: Record<string, JsonValue> = {};
  for (const fName of ALL_FACINGS) {
    const facing = sheet.facings[fName];
    if (!facing) continue;
    const fObj: Record<string, JsonValue> = {
      still: [...facing.still],
      moving: facing.moving.map((frame) => [...frame]),
    };
    if (facing.wreck && facing.wreck.length > 0) {
      fObj.wreck = [...facing.wreck];
    }
    const muzzleEntries = Object.entries(facing.muzzles).filter(([k]) => k.trim().length > 0);
    if (muzzleEntries.length > 0) {
      const mObj: Record<string, JsonValue> = {};
      for (const [wKey, [mx, my]] of muzzleEntries) {
        mObj[wKey.trim()] = [Math.max(0, Math.floor(mx)), Math.max(0, Math.floor(my))];
      }
      fObj.muzzles = mObj;
    }
    facingsObj[fName] = fObj;
  }

  const spritesObj: Record<string, JsonValue> = {
    size: [sheet.width, sheet.height],
    anchor: [sheet.anchor[0], sheet.anchor[1]],
    palette: paletteObj,
    facings: facingsObj,
  };
  if (sheet.wreck.length > 0) {
    spritesObj.wreck = sheet.wreck.map((frame) => [...frame]);
  }
  base.sprites = spritesObj;
  return base;
}

/** Retrieve the string rows for a selected frame target (or `null` if absent). */
export function getSpriteFrameRows(
  sheet: SpriteSheetModel,
  target: SpriteFrameTarget,
): string[] | null {
  if (target.kind === "sheet_wreck") {
    return sheet.wreck[target.index] ?? null;
  }
  const f = sheet.facings[target.facing];
  if (!f) return null;
  if (target.kind === "still") return f.still;
  if (target.kind === "moving") return f.moving[target.index] ?? null;
  return f.wreck;
}

/** Paint a single pixel (with optional horizontal mirror) onto the targeted sprite frame. */
export function paintSpritePixel(
  sheet: SpriteSheetModel,
  target: SpriteFrameTarget,
  x: number,
  y: number,
  glyph: string,
  mirrorX = false,
): SpriteSheetModel {
  if (x < 0 || x >= sheet.width || y < 0 || y >= sheet.height) return sheet;
  const srcRows = getSpriteFrameRows(sheet, target);
  if (!srcRows) return sheet;
  const brush = glyph.length === 1 ? glyph : ".";
  const rows = [...srcRows];
  const blankRow = ".".repeat(sheet.width);
  while (rows.length < sheet.height) rows.push(blankRow);
  const chars = [...(rows[y] ?? "")];
  while (chars.length < sheet.width) chars.push(".");
  chars[x] = brush;
  if (mirrorX) {
    const mx = sheet.width - 1 - x;
    if (mx >= 0 && mx < chars.length) {
      chars[mx] = brush;
    }
  }
  rows[y] = chars.join("");

  if (target.kind === "sheet_wreck") {
    const nextWreck = [...sheet.wreck];
    nextWreck[target.index] = rows;
    return { ...sheet, wreck: nextWreck };
  }
  const existing = sheet.facings[target.facing];
  if (!existing) return sheet;
  const nextFacing: SpriteFacingModel = {
    still: target.kind === "still" ? rows : existing.still,
    moving:
      target.kind === "moving"
        ? existing.moving.map((f, idx) => (idx === target.index ? rows : f))
        : existing.moving,
    wreck: target.kind === "facing_wreck" ? rows : existing.wreck,
    muzzles: existing.muzzles,
  };
  return {
    ...sheet,
    facings: { ...sheet.facings, [target.facing]: nextFacing },
  };
}

/** Update the ground anchor pixel clamped inside the sprite frame. */
export function setSpriteAnchor(sheet: SpriteSheetModel, x: number, y: number): SpriteSheetModel {
  const safeX = Number.isFinite(x) ? Math.floor(x) : sheet.anchor[0];
  const safeY = Number.isFinite(y) ? Math.floor(y) : sheet.anchor[1];
  const cx = Math.max(0, Math.min(sheet.width - 1, safeX));
  const cy = Math.max(0, Math.min(sheet.height - 1, safeY));
  return { ...sheet, anchor: [cx, cy] };
}

/** Place or move a weapon muzzle pixel on a specific facing. */
export function setSpriteMuzzle(
  sheet: SpriteSheetModel,
  facing: SpriteFacing,
  weaponId: string,
  x: number,
  y: number,
): SpriteSheetModel {
  const key = weaponId.trim();
  const f = sheet.facings[facing];
  if (!key || !f) return sheet;
  const safeX = Number.isFinite(x) ? Math.floor(x) : 0;
  const safeY = Number.isFinite(y) ? Math.floor(y) : 0;
  const cx = Math.max(0, Math.min(sheet.width - 1, safeX));
  const cy = Math.max(0, Math.min(sheet.height - 1, safeY));
  return {
    ...sheet,
    facings: {
      ...sheet.facings,
      [facing]: {
        ...f,
        muzzles: { ...f.muzzles, [key]: [cx, cy] },
      },
    },
  };
}

/** Remove a weapon muzzle pin from a facing. */
export function removeSpriteMuzzle(
  sheet: SpriteSheetModel,
  facing: SpriteFacing,
  weaponId: string,
): SpriteSheetModel {
  const f = sheet.facings[facing];
  if (!f || !(weaponId in f.muzzles)) return sheet;
  const nextMuzzles = { ...f.muzzles };
  delete nextMuzzles[weaponId];
  return {
    ...sheet,
    facings: { ...sheet.facings, [facing]: { ...f, muzzles: nextMuzzles } },
  };
}

/** Append a duplicate of the last moving frame (capped at `MOVING_MAX_FRAMES = 4`). */
export function addMovingFrame(sheet: SpriteSheetModel, facing: SpriteFacing): SpriteSheetModel {
  const f = sheet.facings[facing];
  if (!f || f.moving.length >= MOVING_MAX_FRAMES) return sheet;
  const seed = f.moving[f.moving.length - 1] ?? f.still;
  return {
    ...sheet,
    facings: {
      ...sheet.facings,
      [facing]: { ...f, moving: [...f.moving, [...seed]] },
    },
  };
}

/** Remove a moving frame while preserving `MOVING_MIN_FRAMES = 2`. */
export function removeMovingFrame(
  sheet: SpriteSheetModel,
  facing: SpriteFacing,
  index: number,
): SpriteSheetModel {
  const f = sheet.facings[facing];
  if (!f || f.moving.length <= MOVING_MIN_FRAMES || index < 0 || index >= f.moving.length) {
    return sheet;
  }
  return {
    ...sheet,
    facings: {
      ...sheet.facings,
      [facing]: { ...f, moving: f.moving.filter((_, idx) => idx !== index) },
    },
  };
}

/** Upgrade a 3- or 4-facing sheet to a complete D-22-9 8-facing sheet by seeding missing faces. */
export function upgradeToEightFacings(sheet: SpriteSheetModel): SpriteSheetModel {
  const nextFacings: Partial<Record<SpriteFacing, SpriteFacingModel>> = { ...sheet.facings };
  const front = nextFacings.front;
  const rear = nextFacings.rear;
  const right = nextFacings.right;
  if (!front || !rear || !right) return sheet;

  const cloneFacing = (src: SpriteFacingModel, mirror: boolean): SpriteFacingModel => {
    const tx = (rows: string[]) => (mirror ? mirrorRowsHorizontally(rows) : [...rows]);
    const muzzles: Record<string, [number, number]> = {};
    for (const [k, [mx, my]] of Object.entries(src.muzzles)) {
      muzzles[k] = mirror
        ? [Math.max(0, Math.min(sheet.width - 1, sheet.width - 1 - mx)), my]
        : [mx, my];
    }
    return {
      still: tx(src.still),
      moving: src.moving.map(tx),
      wreck: src.wreck ? tx(src.wreck) : null,
      muzzles,
    };
  };

  if (!nextFacings.left) nextFacings.left = cloneFacing(right, true);
  if (!nextFacings.front_right) nextFacings.front_right = cloneFacing(right, false);
  if (!nextFacings.rear_right) nextFacings.rear_right = cloneFacing(right, false);
  if (!nextFacings.front_left) nextFacings.front_left = cloneFacing(nextFacings.left, false);
  if (!nextFacings.rear_left) nextFacings.rear_left = cloneFacing(nextFacings.left, false);

  return { ...sheet, facings: nextFacings };
}

/** Return the horizontal mirror counterpart of a directional facing, or null for front/rear. */
export function oppositeHorizontalFacing(facing: SpriteFacing): SpriteFacing | null {
  if (facing === "right") return "left";
  if (facing === "left") return "right";
  if (facing === "front_right") return "front_left";
  if (facing === "front_left") return "front_right";
  if (facing === "rear_right") return "rear_left";
  if (facing === "rear_left") return "rear_right";
  return null;
}

/** Mirror all frames (still, moving[], wreck) and muzzle X coordinates from one facing onto another. */
export function mirrorSpriteFacing(
  sheet: SpriteSheetModel,
  fromFacing: SpriteFacing,
  toFacing: SpriteFacing,
): SpriteSheetModel {
  const src = sheet.facings[fromFacing];
  if (!src || fromFacing === toFacing) return sheet;
  const mirroredMuzzles: Record<string, [number, number]> = {};
  for (const [k, [mx, my]] of Object.entries(src.muzzles)) {
    mirroredMuzzles[k] = [Math.max(0, Math.min(sheet.width - 1, sheet.width - 1 - mx)), my];
  }
  const mirroredFacing: SpriteFacingModel = {
    still: mirrorRowsHorizontally(src.still),
    moving: src.moving.map((frame) => mirrorRowsHorizontally(frame)),
    wreck: src.wreck ? mirrorRowsHorizontally(src.wreck) : null,
    muzzles: mirroredMuzzles,
  };
  return {
    ...sheet,
    facings: {
      ...sheet.facings,
      [toFacing]: mirroredFacing,
    },
  };
}

/** Resize every frame in the sprite sheet cleanly within `1..=96`, clamping anchor & muzzles. */
export function resizeSpriteSheet(
  sheet: SpriteSheetModel,
  nextW: number,
  nextH: number,
): SpriteSheetModel {
  const safeW = Number.isFinite(nextW) ? Math.floor(nextW) : sheet.width;
  const safeH = Number.isFinite(nextH) ? Math.floor(nextH) : sheet.height;
  const width = Math.max(1, Math.min(SPRITE_MAX, safeW));
  const height = Math.max(1, Math.min(SPRITE_MAX, safeH));
  const facings: Partial<Record<SpriteFacing, SpriteFacingModel>> = {};
  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    const muzzles: Record<string, [number, number]> = {};
    for (const [wKey, [mx, my]] of Object.entries(f.muzzles)) {
      muzzles[wKey] = [Math.min(width - 1, Math.max(0, mx)), Math.min(height - 1, Math.max(0, my))];
    }
    facings[fName] = {
      still: padOrCropRows(f.still, width, height),
      moving: f.moving.map((frame) => padOrCropRows(frame, width, height)),
      wreck: f.wreck ? padOrCropRows(f.wreck, width, height) : null,
      muzzles,
    };
  }
  return {
    ...sheet,
    width,
    height,
    anchor: [
      Math.min(width - 1, Math.max(0, sheet.anchor[0])),
      Math.min(height - 1, Math.max(0, sheet.anchor[1])),
    ],
    facings,
    wreck: sheet.wreck.map((frame) => padOrCropRows(frame, width, height)),
  };
}

function cardinalWreckIndex(facing: SpriteFacing): number {
  // Matches `crates/mush-pixel/src/look.rs` `Sheet::wreck_frame` cardinal indexing.
  switch (facing) {
    case "front":
      return 0;
    case "rear":
      return 1;
    case "right":
    case "front_right":
    case "rear_right":
      return 2;
    case "left":
    case "front_left":
    case "rear_left":
      return 3;
  }
}

/** Resolve which pixel rows to display for live playback at a given facing, mode, and step. */
export function resolvePlaybackFrame(
  sheet: SpriteSheetModel,
  facing: SpriteFacing,
  mode: "still" | "moving" | "wreck",
  step: number,
): { rows: string[]; mirrored: boolean } | null {
  let resolved = sheet.facings[facing];
  let mirrored = false;
  if (!resolved && facing === "left" && sheet.facings.right) {
    resolved = sheet.facings.right;
    mirrored = true;
  }
  if (!resolved) {
    resolved = sheet.facings.front ?? Object.values(sheet.facings)[0];
  }
  if (!resolved) return null;

  const normStep = (len: number) => {
    const n = Number.isFinite(step) ? Math.floor(step) : 0;
    return ((n % len) + len) % len;
  };
  let baseRows: string[] | null = null;
  if (mode === "wreck") {
    if (resolved.wreck) {
      baseRows = resolved.wreck;
    } else if (sheet.wreck.length > 0) {
      baseRows = sheet.wreck[cardinalWreckIndex(facing) % sheet.wreck.length]!;
      mirrored = false;
    } else {
      baseRows = resolved.still;
    }
  } else if (mode === "moving" && resolved.moving.length > 0) {
    baseRows = resolved.moving[normStep(resolved.moving.length)]!;
  } else {
    baseRows = resolved.still;
  }

  return {
    rows: mirrored ? mirrorRowsHorizontally(baseRows) : baseRows,
    mirrored,
  };
}

/** Validate a sprite sheet against `crates/mush-pixel/src/look.rs` `parse_sheet` rules. */
export function validateSpriteSheet(sheet: SpriteSheetModel): SpriteValidationIssue[] {
  const issues: SpriteValidationIssue[] = [];
  if (sheet.width < 1 || sheet.width > SPRITE_MAX || sheet.height < 1 || sheet.height > SPRITE_MAX) {
    issues.push({
      severity: "error",
      message: `Frame size ${sheet.width}x${sheet.height} must be within 1..=${SPRITE_MAX}.`,
    });
  }
  if (
    sheet.anchor[0] < 0 ||
    sheet.anchor[0] >= sheet.width ||
    sheet.anchor[1] < 0 ||
    sheet.anchor[1] >= sheet.height
  ) {
    issues.push({
      severity: "error",
      message: `Ground anchor (${sheet.anchor[0]}, ${sheet.anchor[1]}) must lie inside ${sheet.width}x${sheet.height}.`,
    });
  }

  const paletteKeys = new Set<string>();
  for (const entry of sheet.palette) {
    if (entry.glyph.length !== 1 || entry.glyph === ".") {
      issues.push({
        severity: "error",
        message: `Palette key "${entry.glyph}" must be a single non-dot character.`,
      });
    } else if (paletteKeys.has(entry.glyph)) {
      issues.push({
        severity: "error",
        message: `Duplicate palette key "${entry.glyph}".`,
      });
    } else {
      paletteKeys.add(entry.glyph);
    }
  }
  for (const [glyph, material] of Object.entries(sheet.unknownPalette ?? {})) {
    issues.push({
      severity: "error",
      message: `Palette key "${glyph}" has the unknown material ${JSON.stringify(material)}. Give it one of: ${SPRITE_MATERIALS.join(", ")}.`,
    });
    paletteKeys.add(glyph);
  }

  for (const req of REQUIRED_FACINGS) {
    if (!sheet.facings[req]) {
      issues.push({ severity: "error", message: `Required facing "${req}" is missing.` });
    }
  }
  const hasDiagonal = DIAGONAL_FACINGS.some((f) => Boolean(sheet.facings[f]));
  if (hasDiagonal) {
    for (const f of ALL_FACINGS) {
      if (!sheet.facings[f]) {
        issues.push({
          severity: "error",
          message: `Eight-facing sheet is missing "${f}" (required whenever any diagonal facing is defined).`,
        });
      }
    }
  }

  const checkFrame = (rows: string[], label: string) => {
    if (rows.length !== sheet.height) {
      issues.push({
        severity: "error",
        message: `${label} has ${rows.length} rows; expected ${sheet.height}.`,
      });
      return;
    }
    const badChars = new Set<string>();
    for (let y = 0; y < rows.length; y++) {
      const chars = [...rows[y]!];
      if (chars.length !== sheet.width) {
        issues.push({
          severity: "error",
          message: `${label} row ${y} is ${chars.length} wide; expected ${sheet.width}.`,
        });
      }
      for (const ch of chars) {
        if (ch !== "." && !paletteKeys.has(ch)) badChars.add(ch);
      }
    }
    if (badChars.size > 0) {
      issues.push({
        severity: "error",
        message: `${label} uses palette glyph(s) not in palette: ${[...badChars].join(", ")}.`,
      });
    }
  };

  let presentFacings = 0;
  let facingWrecks = 0;
  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    presentFacings++;
    checkFrame(f.still, `${fName} still`);
    if (f.moving.length < MOVING_MIN_FRAMES || f.moving.length > MOVING_MAX_FRAMES) {
      issues.push({
        severity: "error",
        message: `Facing "${fName}" has ${f.moving.length} moving frames (must be ${MOVING_MIN_FRAMES}..=${MOVING_MAX_FRAMES}).`,
      });
    }
    f.moving.forEach((mFrame, idx) => checkFrame(mFrame, `${fName} moving[${idx}]`));
    if (f.wreck) {
      facingWrecks++;
      checkFrame(f.wreck, `${fName} wreck`);
    }
    for (const [wKey, [mx, my]] of Object.entries(f.muzzles)) {
      if (mx < 0 || mx >= sheet.width || my < 0 || my >= sheet.height) {
        issues.push({
          severity: "error",
          message: `Facing "${fName}" muzzle "${wKey}" (${mx}, ${my}) is outside frame bounds.`,
        });
      }
    }
  }

  sheet.wreck.forEach((wFrame, idx) => checkFrame(wFrame, `wreck[${idx}]`));
  const allHaveFacingWreck = presentFacings > 0 && facingWrecks === presentFacings;
  if (!allHaveFacingWreck && sheet.wreck.length === 0) {
    issues.push({
      severity: "error",
      message: "Provide at least one top-level wreck frame or a per-facing wreck on every facing.",
    });
  }

  return issues;
}

export type SpriteStarterKind =
  | "vehicle"
  | "walker"
  | "drone"
  | "corvette"
  | "freighter"
  | "turret";

/** Generate a crisp 16x14 starter sprite sheet that immediately passes `Look::parse` & `validateSpriteSheet`. */
export function buildStarterSpriteSheet(
  kind: SpriteStarterKind,
  weaponId = "cannon",
): SpriteSheetModel {
  const palette = DEFAULT_STARTER_PALETTE.map((e) => ({ ...e }));

  if (kind === "corvette") {
    const frontStill = [
      ".......kk.......",
      "......khhk......",
      ".....kllllk.....",
      ".....ktggtk.....",
      "....kdtlltdk....",
      "...kkttttttkk...",
      "..ksmttttttmsk..",
      ".kssddttttddssk.",
      ".kkddddttttddkk.",
      "..kkddddddddkk..",
      "....kssssssk....",
      "....ksk..ksk....",
      "....kkk..kkk....",
      "................",
    ];
    const frontMoveA = [
      ...frontStill.slice(0, 12),
      "....kgk..kgk....",
      "....kpk..kpk....",
    ];
    const sideStill = [
      "................",
      "................",
      "................",
      ".....kkkkk......",
      "....klllltk.....",
      "...kddttttttkk..",
      "..ksddttttttghhk",
      "..ksddddtttttttk",
      "...kdddddddddkk.",
      "....ksssssskk...",
      ".....kkkkkk.....",
      "................",
      "................",
      "................",
    ];
    const sideMoveA = [
      ...sideStill.slice(0, 6),
      ".gksddttttttghhk",
      ".pksddddtttttttk",
      ...sideStill.slice(8),
    ];
    const wreck = [
      "................",
      "................",
      "................",
      "................",
      "................",
      ".....kk..kk.....",
      "...ksddkkddsk...",
      "..kddsskkssddk..",
      ".kssddksskkddsk.",
      "..kkkkkkkkkkkk..",
      "................",
      "................",
      "................",
      "................",
    ];
    return {
      width: 16,
      height: 14,
      anchor: [8, 12],
      palette,
      facings: {
        front: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: { [weaponId]: [8, 1] } },
        rear: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: {} },
        right: { still: sideStill, moving: [sideMoveA, sideStill], wreck: null, muzzles: { [weaponId]: [14, 6] } },
      },
      wreck: [wreck],
    };
  }

  if (kind === "freighter") {
    const frontStill = [
      "................",
      ".....kkkkkk.....",
      "....kllggllk....",
      "....kttttttk....",
      "..kkkddddddkkk..",
      ".kmmkttttttkmmk.",
      ".kmhkttttttkhmk.",
      ".kmmkddddddkmmk.",
      ".ksskddddddkssk.",
      ".kmmkttttttkmmk.",
      ".kssksssssskssk.",
      "..kkksskksskkk..",
      "....kkk..kkk....",
      "................",
    ];
    const frontMoveA = [
      ...frontStill.slice(0, 12),
      "....kgk..kgk....",
      "....kpk..kpk....",
    ];
    const sideStill = [
      "................",
      "................",
      "................",
      "...kkkkkkkkkk...",
      "..kmmkmmkllllk..",
      ".ksddkmmktttggk.",
      ".ksddkhhktttttk.",
      ".ksddkmmkdddddk.",
      "..kssksskddddk..",
      "...kkkkkkkkkk...",
      "................",
      "................",
      "................",
      "................",
    ];
    const sideMoveA = [
      ...sideStill.slice(0, 5),
      "gksddkmmktttggk.",
      "pksddkhhktttttk.",
      ...sideStill.slice(7),
    ];
    const wreck = [
      "................",
      "................",
      "................",
      "................",
      "................",
      "...kkk....kkk...",
      "..kmmksskkmmk...",
      ".kssddkmmkddssk.",
      ".kmmkssddkssmmk.",
      "..kkkkkkkkkkkk..",
      "................",
      "................",
      "................",
      "................",
    ];
    return {
      width: 16,
      height: 14,
      anchor: [8, 12],
      palette,
      facings: {
        front: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: { [weaponId]: [8, 2] } },
        rear: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: {} },
        right: { still: sideStill, moving: [sideMoveA, sideStill], wreck: null, muzzles: { [weaponId]: [14, 5] } },
      },
      wreck: [wreck],
    };
  }

  if (kind === "turret") {
    const frontStill = [
      "................",
      "......khhk......",
      "......kmmk......",
      ".....kkmmkk.....",
      "....kllllllk....",
      "...kdtlggltdk...",
      "...kdttttttdk...",
      "...kddddddddk...",
      "..kksssssssskk..",
      ".ksmmddddddmmsk.",
      ".kssddddddddssk.",
      ".kssssssssssssk.",
      "..kkkkkkkkkkkk..",
      "................",
    ];
    const frontMoveA = [
      "................",
      "................",
      "......khhk......",
      ".....kkggkk.....",
      ...frontStill.slice(4),
    ];
    const sideStill = [
      "................",
      "................",
      "................",
      "....kkkkkk......",
      "...kllllttk.....",
      "...kdtttttkhhhhk",
      "...kdtttttkkkkk.",
      "...kddddddk.....",
      "..kksssssskk....",
      ".ksmmddddmmsk...",
      ".kssddddddssk...",
      ".kssssssssssk...",
      "..kkkkkkkkkk....",
      "................",
    ];
    const sideMoveA = [
      ...sideStill.slice(0, 5),
      "...kdttttkggk...",
      ...sideStill.slice(6),
    ];
    const wreck = [
      "................",
      "................",
      "................",
      "................",
      "................",
      "................",
      "....kk....kk....",
      "...kssk..kddk...",
      "..kddsskkssddk..",
      ".ksmmddssddmmsk.",
      ".kssssssssssssk.",
      "..kkkkkkkkkkkk..",
      "................",
      "................",
    ];
    return {
      width: 16,
      height: 14,
      anchor: [8, 12],
      palette,
      facings: {
        front: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: { [weaponId]: [8, 1] } },
        rear: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: {} },
        right: { still: sideStill, moving: [sideMoveA, sideStill], wreck: null, muzzles: { [weaponId]: [15, 5] } },
      },
      wreck: [wreck],
    };
  }

  if (kind === "walker") {
    const frontStill = [
      "......kkkk......",
      ".....kllllk.....",
      ".....ktggtk.....",
      "....kkttttkk....",
      "...kdtlttltdk...",
      "...kdmttttmdk...",
      "...kdkddddkdk...",
      ".....kkddkk.....",
      ".....ks..sk.....",
      "....ksm..msk....",
      "....kdk..kdk....",
      "....krk..krk....",
      "...krrk..krrk...",
      "...kkkk..kkkk...",
    ];
    const frontMoveA = [
      "......kkkk......",
      ".....kllllk.....",
      ".....ktggtk.....",
      "....kkttttkk....",
      "...kdtlttltdk...",
      "...kdmttttmdk...",
      "...kdkddddkdk...",
      ".....kkddkk.....",
      "....ks....sk....",
      "....ksm..msk....",
      "...kdk....kdk...",
      "...krk....krk...",
      "..krrk....krrk..",
      "..kkkk....kkkk..",
    ];
    const frontMoveB = [
      "......kkkk......",
      ".....kllllk.....",
      ".....ktggtk.....",
      "....kkttttkk....",
      "...kdtlttltdk...",
      "...kdmttttmdk...",
      "...kdkddddkdk...",
      ".....kkddkk.....",
      "......kssk......",
      ".....ksmmsk.....",
      ".....kdkkdk.....",
      "....krk..krk....",
      "....krrkkrrk....",
      "....kkkkkkkk....",
    ];
    const sideStill = [
      "......kkkk......",
      ".....kllllk.....",
      ".....ktttggk....",
      "....kkttttkk....",
      "....kdttttmhhk..",
      "....kdttttmkk...",
      "....kkddddkk....",
      "......kddk......",
      "......kssk......",
      ".....ksmsk......",
      ".....kdkdk......",
      ".....krkrk......",
      "....krrkrrk.....",
      "....kkkkkkk.....",
    ];
    const sideMoveA = [
      "......kkkk......",
      ".....kllllk.....",
      ".....ktttggk....",
      "....kkttttkk....",
      "....kdttttmhhk..",
      "....kdttttmkk...",
      "....kkddddkk....",
      "......kddk......",
      ".....ks..sk.....",
      "....ksm..msk....",
      "...kdk....kdk...",
      "...krk....krk...",
      "..krrk....krrk..",
      "..kkkk....kkkk..",
    ];
    const wreck = [
      "................",
      "................",
      "................",
      "................",
      "................",
      "................",
      "................",
      "....kk....kk....",
      "...kssk..kdkk...",
      "..kddsskkddsk...",
      ".kkrrddssddrrk..",
      ".krrkddkkddkrrk.",
      ".kkkkkkkkkkkkkk.",
      "................",
    ];
    return {
      width: 16,
      height: 14,
      anchor: [6, 13],
      palette,
      facings: {
        front: { still: frontStill, moving: [frontMoveA, frontMoveB], wreck: null, muzzles: { [weaponId]: [12, 5] } },
        rear: { still: frontStill, moving: [frontMoveB, frontMoveA], wreck: null, muzzles: {} },
        right: { still: sideStill, moving: [sideMoveA, sideStill], wreck: null, muzzles: { [weaponId]: [13, 4] } },
      },
      wreck: [wreck],
    };
  }

  if (kind === "drone") {
    const frontStill = [
      "................",
      "..kkk......kkk..",
      ".kmmmk....kmmmk.",
      "...kskkkkkksk...",
      "....kkllllkk....",
      "...kdtggggtdk...",
      "...kdttttttdk...",
      "....kkddddkk....",
      ".....ksmmsk.....",
      "......kssk......",
      "................",
      "................",
      "................",
      "................",
    ];
    const frontMoveA = [
      "................",
      ".kmmmk....kmmmk.",
      "..kkk......kkk..",
      "...kskkkkkksk...",
      "....kkllllkk....",
      "...kdtggggtdk...",
      "...kdttttttdk...",
      "....kkddddkk....",
      ".....ksmmsk.....",
      "......kggk......",
      "................",
      "................",
      "................",
      "................",
    ];
    const wreck = [
      "................",
      "................",
      "................",
      "................",
      "................",
      "................",
      "................",
      "................",
      "....kkkkkkkk....",
      "...ksddssddsk...",
      "..kksmmkkddskk..",
      "..kkkkkkkkkkkk..",
      "................",
      "................",
    ];
    return {
      width: 16,
      height: 14,
      anchor: [8, 10],
      palette,
      facings: {
        front: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: { [weaponId]: [8, 8] } },
        rear: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: {} },
        right: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: { [weaponId]: [12, 6] } },
      },
      wreck: [wreck],
    };
  }

  // Default: tracked armored vehicle
  const frontStill = [
    "................",
    "......kkkk......",
    ".....kllllk.....",
    ".....ktmmtk.....",
    "....kkttttkk....",
    "..kkddttttddkk..",
    ".krkdtlggltdkrk.",
    ".kukdttttttdkuk.",
    ".krkddddddddkrk.",
    ".kukkkkkkkkkkuk.",
    ".krkksssssskkrk.",
    ".kuk........kuk.",
    ".kkk........kkk.",
    "................",
  ];
  const frontMoveA = [
    "................",
    "......kkkk......",
    ".....kllllk.....",
    ".....ktmmtk.....",
    "....kkttttkk....",
    "..kkddttttddkk..",
    ".kukdtlggltdkuk.",
    ".krkdttttttdkrk.",
    ".kukddddddddkuk.",
    ".krkkkkkkkkkkrk.",
    ".kukksssssskkuk.",
    ".krk........krk.",
    ".kkk........kkk.",
    "................",
  ];
  const sideStill = [
    "................",
    "................",
    ".....kkkkk......",
    "....klllltkhhhhk",
    "....ktttttkkkkk.",
    "..kkdttttttdkk..",
    ".kddttttttttggk.",
    ".kddddddddddddk.",
    ".kkkkkkkkkkkkkk.",
    ".krurururururuk.",
    ".krurururururuk.",
    "..kkkkkkkkkkkk..",
    "................",
    "................",
  ];
  const sideMoveA = [
    "................",
    "................",
    ".....kkkkk......",
    "....klllltkhhhhk",
    "....ktttttkkkkk.",
    "..kkdttttttdkk..",
    ".kddttttttttggk.",
    ".kddddddddddddk.",
    ".kkkkkkkkkkkkkk.",
    ".kururururururk.",
    ".kururururururk.",
    "..kkkkkkkkkkkk..",
    "................",
    "................",
  ];
  const wreck = [
    "................",
    "................",
    "................",
    "................",
    "................",
    "....kk....kk....",
    "...kssk..kdkk...",
    "..kddsskkddssk..",
    ".kddssddddssddk.",
    ".krrkksssskkrrk.",
    ".krrururururrrk.",
    "..kkkkkkkkkkkk..",
    "................",
    "................",
  ];
  return {
    width: 16,
    height: 14,
    anchor: [8, 11],
    palette,
    facings: {
      front: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: { [weaponId]: [8, 3] } },
      rear: { still: frontStill, moving: [frontMoveA, frontStill], wreck: null, muzzles: {} },
      right: { still: sideStill, moving: [sideMoveA, sideStill], wreck: null, muzzles: { [weaponId]: [15, 3] } },
    },
    wreck: [wreck],
  };
}

function replaceSpriteFrameRows(
  sheet: SpriteSheetModel,
  target: SpriteFrameTarget,
  rows: string[],
): SpriteSheetModel {
  if (target.kind === "sheet_wreck") {
    const nextWreck = [...sheet.wreck];
    nextWreck[target.index] = rows;
    return { ...sheet, wreck: nextWreck };
  }
  const existing = sheet.facings[target.facing];
  if (!existing) return sheet;
  const nextFacing: SpriteFacingModel = {
    still: target.kind === "still" ? rows : existing.still,
    moving:
      target.kind === "moving"
        ? existing.moving.map((f, idx) => (idx === target.index ? rows : f))
        : existing.moving,
    wreck: target.kind === "facing_wreck" ? rows : existing.wreck,
    muzzles: existing.muzzles,
  };
  return {
    ...sheet,
    facings: { ...sheet.facings, [target.facing]: nextFacing },
  };
}

/** 4-connected contiguous flood fill (paint bucket) on a sprite frame, with optional X-mirror seed. */
export function floodFillSpriteFrame(
  sheet: SpriteSheetModel,
  target: SpriteFrameTarget,
  x: number,
  y: number,
  glyph: string,
  mirrorX = false,
): SpriteSheetModel {
  if (x < 0 || x >= sheet.width || y < 0 || y >= sheet.height) return sheet;
  const srcRows = getSpriteFrameRows(sheet, target);
  if (!srcRows) return sheet;
  const brush = glyph.length === 1 ? glyph : ".";
  const grid = padOrCropRows(srcRows, sheet.width, sheet.height).map((r) => [...r]);
  const targetGlyph = grid[y]?.[x];
  if (targetGlyph === undefined || targetGlyph === brush) return sheet;

  const fillFrom = (sx: number, sy: number) => {
    if (sx < 0 || sx >= sheet.width || sy < 0 || sy >= sheet.height) return;
    if (grid[sy]![sx] !== targetGlyph) return;
    const queue: Array<[number, number]> = [[sx, sy]];
    grid[sy]![sx] = brush;
    let head = 0;
    while (head < queue.length) {
      const [cx, cy] = queue[head++]!;
      const neighbors: Array<[number, number]> = [
        [cx - 1, cy],
        [cx + 1, cy],
        [cx, cy - 1],
        [cx, cy + 1],
      ];
      for (const [nx, ny] of neighbors) {
        if (nx >= 0 && nx < sheet.width && ny >= 0 && ny < sheet.height && grid[ny]![nx] === targetGlyph) {
          grid[ny]![nx] = brush;
          queue.push([nx, ny]);
        }
      }
    }
  };

  fillFrom(x, y);
  if (mirrorX) {
    fillFrom(sheet.width - 1 - x, y);
  }
  return replaceSpriteFrameRows(
    sheet,
    target,
    grid.map((row) => row.join("")),
  );
}

/** Shift all pixels in a targeted sprite frame by `(dx, dy)` (filling vacated edges with `.`). */
export function shiftSpriteFrame(
  sheet: SpriteSheetModel,
  target: SpriteFrameTarget,
  dx: number,
  dy: number,
): SpriteSheetModel {
  if (dx === 0 && dy === 0) return sheet;
  const srcRows = getSpriteFrameRows(sheet, target);
  if (!srcRows) return sheet;
  const norm = padOrCropRows(srcRows, sheet.width, sheet.height).map((r) => [...r]);
  const out: string[] = [];
  for (let y = 0; y < sheet.height; y++) {
    const sy = y - dy;
    const rowChars: string[] = [];
    for (let x = 0; x < sheet.width; x++) {
      const sx = x - dx;
      if (sy >= 0 && sy < sheet.height && sx >= 0 && sx < sheet.width) {
        rowChars.push(norm[sy]![sx]!);
      } else {
        rowChars.push(".");
      }
    }
    out.push(rowChars.join(""));
  }
  return replaceSpriteFrameRows(sheet, target, out);
}

/** Horizontally flip the targeted sprite frame. */
export function flipSpriteFrameHorizontal(
  sheet: SpriteSheetModel,
  target: SpriteFrameTarget,
): SpriteSheetModel {
  const srcRows = getSpriteFrameRows(sheet, target);
  if (!srcRows) return sheet;
  const norm = padOrCropRows(srcRows, sheet.width, sheet.height);
  return replaceSpriteFrameRows(sheet, target, mirrorRowsHorizontally(norm));
}

/** Copy the facing's `still` frame into `moving[index]` as a clean animation base. */
export function copyStillToMovingFrame(
  sheet: SpriteSheetModel,
  facing: SpriteFacing,
  index: number,
): SpriteSheetModel {
  const f = sheet.facings[facing];
  if (!f || index < 0 || index >= f.moving.length) return sheet;
  return replaceSpriteFrameRows(sheet, { kind: "moving", facing, index }, [...f.still]);
}

/**
 * One-click auto-repair for malformed sprite sheets (`mush-pixel` D-22-7 / D-22-9):
 * clamps dimensions & anchor, deduplicates/sanitizes palette, normalizes all frame rows &
 * unknown glyphs, completes missing required or partial-diagonal facings, enforces 2..=4
 * moving frames, clamps muzzles, and guarantees a wreck frame.
 */
export function repairSpriteSheet(sheet: SpriteSheetModel): {
  sheet: SpriteSheetModel;
  fixedCount: number;
} {
  let fixedCount = 0;
  const rawW = Number.isFinite(sheet.width) && sheet.width > 0 ? Math.floor(sheet.width) : 16;
  const rawH = Number.isFinite(sheet.height) && sheet.height > 0 ? Math.floor(sheet.height) : 14;
  const width = Math.max(1, Math.min(SPRITE_MAX, rawW));
  const height = Math.max(1, Math.min(SPRITE_MAX, rawH));
  if (width !== sheet.width || height !== sheet.height) fixedCount++;

  const rawAnchorX = Number.isFinite(sheet.anchor[0]) ? Math.floor(sheet.anchor[0]) : Math.floor(width / 2);
  const rawAnchorY = Number.isFinite(sheet.anchor[1]) ? Math.floor(sheet.anchor[1]) : Math.max(0, height - 1);
  const anchorX = Math.max(0, Math.min(width - 1, rawAnchorX));
  const anchorY = Math.max(0, Math.min(height - 1, rawAnchorY));
  if (anchorX !== sheet.anchor[0] || anchorY !== sheet.anchor[1]) fixedCount++;

  // The pixels of a glyph with an unknown material stay: the material may be a slip of the pen.
  const unknownGlyphs = Object.keys(sheet.unknownPalette ?? {});
  const seenPalette = new Set<string>(unknownGlyphs);
  const palette: SpritePaletteEntry[] = [];
  for (const entry of sheet.palette) {
    if (
      entry.glyph.length === 1 &&
      entry.glyph !== "." &&
      isSpriteMaterial(entry.material) &&
      !seenPalette.has(entry.glyph)
    ) {
      seenPalette.add(entry.glyph);
      palette.push({ ...entry });
    } else {
      fixedCount++;
    }
  }
  if (palette.length === 0 && unknownGlyphs.length === 0) {
    for (const def of DEFAULT_STARTER_PALETTE) {
      palette.push({ ...def });
      seenPalette.add(def.glyph);
    }
    fixedCount++;
  }

  const sanitizeFrame = (rows: string[]): string[] => {
    const sized = padOrCropRows(rows, width, height);
    const out: string[] = [];
    for (let y = 0; y < sized.length; y++) {
      const origRow = rows[y];
      const chars = [...sized[y]!];
      let rowDirty = origRow === undefined || [...origRow].length !== width;
      for (let x = 0; x < chars.length; x++) {
        const ch = chars[x]!;
        if (ch !== "." && !seenPalette.has(ch)) {
          chars[x] = ".";
          rowDirty = true;
        }
      }
      if (rowDirty) fixedCount++;
      out.push(chars.join(""));
    }
    if (rows.length !== height) fixedCount++;
    return out;
  };

  const blankFrame = () => Array.from({ length: height }, () => ".".repeat(width));
  const facings: Partial<Record<SpriteFacing, SpriteFacingModel>> = {};
  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    const still = sanitizeFrame(f.still);
    let moving = f.moving.map((m) => sanitizeFrame(m));
    while (moving.length < MOVING_MIN_FRAMES) {
      moving.push([...still]);
      fixedCount++;
    }
    if (moving.length > MOVING_MAX_FRAMES) {
      moving = moving.slice(0, MOVING_MAX_FRAMES);
      fixedCount++;
    }
    const wreck = f.wreck ? sanitizeFrame(f.wreck) : null;
    const muzzles: Record<string, [number, number]> = {};
    for (const [wKey, [mx, my]] of Object.entries(f.muzzles)) {
      const cleanKey = wKey.trim();
      if (!cleanKey) {
        fixedCount++;
        continue;
      }
      const rawMx = Number.isFinite(mx) ? Math.floor(mx) : 0;
      const rawMy = Number.isFinite(my) ? Math.floor(my) : 0;
      const cx = Math.max(0, Math.min(width - 1, rawMx));
      const cy = Math.max(0, Math.min(height - 1, rawMy));
      if (cleanKey !== wKey || cx !== mx || cy !== my) fixedCount++;
      muzzles[cleanKey] = [cx, cy];
    }
    facings[fName] = { still, moving, wreck, muzzles };
  }

  // Ensure required facings (`front`, `rear`, `right`) exist
  const fallbackStill =
    facings.front?.still ?? facings.right?.still ?? facings.rear?.still ?? blankFrame();
  for (const req of REQUIRED_FACINGS) {
    if (!facings[req]) {
      facings[req] = {
        still: [...fallbackStill],
        moving: [[...fallbackStill], [...fallbackStill]],
        wreck: null,
        muzzles: {},
      };
      fixedCount++;
    }
  }

  let repaired: SpriteSheetModel = {
    width,
    height,
    anchor: [anchorX, anchorY],
    palette,
    ...(sheet.unknownPalette ? { unknownPalette: sheet.unknownPalette } : {}),
    facings,
    wreck: sheet.wreck.map((w) => sanitizeFrame(w)),
  };

  // Complete partial diagonal sheets to full 8-way D-22-9 facings
  const hasDiagonal = DIAGONAL_FACINGS.some((f) => Boolean(repaired.facings[f]));
  const presentCount = ALL_FACINGS.filter((f) => Boolean(repaired.facings[f])).length;
  if (hasDiagonal && presentCount < ALL_FACINGS.length) {
    repaired = upgradeToEightFacings(repaired);
    fixedCount += ALL_FACINGS.length - presentCount;
  }

  // Guarantee wreck coverage
  const finalFacings = ALL_FACINGS.filter((f) => Boolean(repaired.facings[f]));
  const allHaveFacingWreck =
    finalFacings.length > 0 && finalFacings.every((f) => Boolean(repaired.facings[f]?.wreck));
  if (!allHaveFacingWreck && repaired.wreck.length === 0) {
    repaired = { ...repaired, wreck: [[...repaired.facings.front!.still]] };
    fixedCount++;
  }

  return { sheet: fixedCount > 0 ? repaired : sheet, fixedCount };
}

/**
 * Cross-check sprite facing muzzle weapon IDs against bound catalog units' `weapon_slots`.
 */
export function auditSpriteMuzzlesAgainstUnits(
  sheet: SpriteSheetModel,
  boundWeaponSlots: readonly string[],
): SpriteMuzzleAuditReport {
  const uniqueSlots = Array.from(new Set(boundWeaponSlots.map((s) => s.trim()).filter(Boolean)));
  const slotSet = new Set(uniqueSlots);
  const pinnedSet = new Set<string>();
  const findings: SpriteMuzzleAuditFinding[] = [];

  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    for (const wKey of Object.keys(f.muzzles)) {
      pinnedSet.add(wKey);
      if (slotSet.size > 0 && !slotSet.has(wKey)) {
        findings.push({
          code: "UNKNOWN_MUZZLE_WEAPON",
          facing: fName,
          weaponId: wKey,
          message: `Facing '${fName}' pins muzzle '${wKey}' which is not a weapon slot on bound unit(s) (${uniqueSlots.join(", ")}).`,
        });
      }
    }
  }

  const primaryFacings: SpriteFacing[] = ["front", "right"];
  for (const slot of uniqueSlots) {
    for (const fName of primaryFacings) {
      const f = sheet.facings[fName];
      if (!f) continue;
      if (!(slot in f.muzzles)) {
        findings.push({
          code: "MISSING_PRIMARY_MUZZLE",
          facing: fName,
          weaponId: slot,
          message: `Bound unit weapon slot '${slot}' has no muzzle pin on facing '${fName}'.`,
        });
      }
    }
  }

  const score = Math.max(0, 100 - findings.length * 15);
  return {
    boundWeaponSlots: uniqueSlots,
    pinnedWeapons: Array.from(pinnedSet),
    findings,
    score,
  };
}

/**
 * Sync sprite facing muzzles to bound unit weapon slots: remaps mismatched keys to missing
 * slots (preserving authored pixel coords) and seeds defaults for remaining slots on front/right.
 */
export function syncSpriteMuzzlesToUnits(
  sheet: SpriteSheetModel,
  boundWeaponSlots: readonly string[],
): { sheet: SpriteSheetModel; fixedCount: number } {
  const uniqueSlots = Array.from(new Set(boundWeaponSlots.map((s) => s.trim()).filter(Boolean)));
  if (uniqueSlots.length === 0) return { sheet, fixedCount: 0 };
  const slotSet = new Set(uniqueSlots);
  let fixedCount = 0;

  const nextFacings: Partial<Record<SpriteFacing, SpriteFacingModel>> = {};
  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    const nextMuzzles: Record<string, [number, number]> = {};
    const unknownCoords: Array<[number, number]> = [];
    for (const [k, coords] of Object.entries(f.muzzles)) {
      if (slotSet.has(k)) {
        nextMuzzles[k] = coords;
      } else {
        unknownCoords.push(coords);
        fixedCount++;
      }
    }

    const isPrimary = fName === "front" || fName === "right";
    let reusedIdx = 0;
    for (const slot of uniqueSlots) {
      if (slot in nextMuzzles) continue;
      if (reusedIdx < unknownCoords.length) {
        nextMuzzles[slot] = unknownCoords[reusedIdx++]!;
      } else if (isPrimary) {
        const defaultPos: [number, number] =
          fName === "right"
            ? [Math.max(0, sheet.width - 2), Math.max(0, Math.floor(sheet.height * 0.3))]
            : [Math.max(0, Math.floor(sheet.width / 2)), Math.max(0, Math.floor(sheet.height * 0.25))];
        nextMuzzles[slot] = defaultPos;
        fixedCount++;
      }
    }

    nextFacings[fName] = { ...f, muzzles: nextMuzzles };
  }

  return { sheet: fixedCount > 0 ? { ...sheet, facings: nextFacings } : sheet, fixedCount };
}

const MATERIAL_LUMA: Record<SpriteMaterial, number> = {
  black: 22,
  rubber: 49,
  "team-dark": 71,
  "steel-dark": 79,
  "rubber-light": 80,
  team: 122,
  steel: 137,
  "team-light": 188,
  "steel-light": 197,
  lamp: 212,
  pale: 243,
};

function isTeamMaterial(mat: SpriteMaterial): boolean {
  return mat === "team-dark" || mat === "team" || mat === "team-light";
}

export interface SpriteContrastReport {
  filledPixels: number;
  minLuma: number;
  maxLuma: number;
  luminanceSpan: number;
  hasDarkOutline: boolean;
  hasHighlight: boolean;
  teamPixelPct: number;
  contrastScore: number;
  warnings: string[];
}

/** Audit perceptual luminance span, outline readability, highlight presence, and team color coverage on `front.still`. */
export function analyzeSpriteContrast(sheet: SpriteSheetModel): SpriteContrastReport {
  const front = sheet.facings.front ?? Object.values(sheet.facings)[0];
  if (!front || front.still.length === 0) {
    return {
      filledPixels: 0,
      minLuma: 0,
      maxLuma: 0,
      luminanceSpan: 0,
      hasDarkOutline: false,
      hasHighlight: false,
      teamPixelPct: 0,
      contrastScore: 0,
      warnings: ["No front still frame authored."],
    };
  }
  const matByGlyph = new Map<string, SpriteMaterial>();
  for (const p of sheet.palette) matByGlyph.set(p.glyph, p.material);

  let filledPixels = 0;
  let teamPixels = 0;
  let minLuma = 255;
  let maxLuma = 0;
  let hasDarkOutline = false;
  let hasHighlight = false;

  for (const row of front.still) {
    for (const ch of row) {
      if (ch === ".") continue;
      const mat = matByGlyph.get(ch);
      if (!mat) continue;
      filledPixels++;
      const lum = MATERIAL_LUMA[mat];
      if (lum < minLuma) minLuma = lum;
      if (lum > maxLuma) maxLuma = lum;
      if (lum <= 75) hasDarkOutline = true;
      if (lum >= 185) hasHighlight = true;
      if (isTeamMaterial(mat)) teamPixels++;
    }
  }

  if (filledPixels === 0) {
    return {
      filledPixels: 0,
      minLuma: 0,
      maxLuma: 0,
      luminanceSpan: 0,
      hasDarkOutline: false,
      hasHighlight: false,
      teamPixelPct: 0,
      contrastScore: 0,
      warnings: ["Front still frame has zero painted pixels."],
    };
  }

  const luminanceSpan = Math.max(0, maxLuma - minLuma);
  const teamPixelPct = Math.round((teamPixels / filledPixels) * 100);
  const warnings: string[] = [];
  let score = 100;
  if (!hasDarkOutline) {
    score -= 30;
    warnings.push("Missing dark outline material (black/rubber/team-dark) for silhouette contrast.");
  }
  if (!hasHighlight) {
    score -= 25;
    warnings.push("Missing highlight material (team-light/steel-light/lamp/pale).");
  }
  if (teamPixelPct < 10) {
    score -= 20;
    warnings.push(`Low faction color coverage (${teamPixelPct}% team pixels; recommend >= 10%).`);
  }
  if (luminanceSpan < 100) {
    score -= 25;
    warnings.push(`Narrow luminance span (${luminanceSpan}; recommend >= 140).`);
  } else if (luminanceSpan < 140) {
    score -= 10;
    warnings.push(`Moderate luminance span (${luminanceSpan}; recommend >= 140).`);
  }

  return {
    filledPixels,
    minLuma,
    maxLuma,
    luminanceSpan,
    hasDarkOutline,
    hasHighlight,
    teamPixelPct,
    contrastScore: Math.max(0, score),
    warnings,
  };
}

/**
 * One-click sprite palette contrast booster: guarantees dark outline, top-edge highlight,
 * and team-colored interior pixels across every facing's still & moving frames.
 */
export function enhanceSpriteContrast(sheet: SpriteSheetModel): {
  sheet: SpriteSheetModel;
  modifiedPixels: number;
} {
  const palette = sheet.palette.map((e) => ({ ...e }));
  const usedGlyphs = new Set([...palette.map((e) => e.glyph), ...Object.keys(sheet.unknownPalette ?? {})]);

  const ensureMaterial = (
    matches: (m: SpriteMaterial) => boolean,
    preferredGlyph: string,
    fallbackMaterial: SpriteMaterial,
  ): string => {
    const existing = palette.find((e) => matches(e.material));
    if (existing) return existing.glyph;
    let glyph = preferredGlyph;
    if (usedGlyphs.has(glyph)) {
      const candidates = "kltdhsmrupgabcxyz";
      for (const c of candidates) {
        if (!usedGlyphs.has(c)) {
          glyph = c;
          break;
        }
      }
    }
    usedGlyphs.add(glyph);
    palette.push({ glyph, material: fallbackMaterial });
    return glyph;
  };

  const darkGlyph = ensureMaterial((m) => MATERIAL_LUMA[m] <= 75, "k", "black");
  const lightGlyph = ensureMaterial((m) => MATERIAL_LUMA[m] >= 185, "l", "team-light");
  const teamGlyph = ensureMaterial((m) => isTeamMaterial(m), "t", "team");

  const matByGlyph = new Map<string, SpriteMaterial>();
  for (const p of palette) matByGlyph.set(p.glyph, p.material);

  let modifiedPixels = 0;

  const enhanceFrame = (srcRows: string[]): string[] => {
    const grid = padOrCropRows(srcRows, sheet.width, sheet.height).map((r) => [...r]);
    const filled: Array<[number, number]> = [];
    let hasDark = false;
    let hasLight = false;
    let teamCount = 0;

    for (let y = 0; y < sheet.height; y++) {
      for (let x = 0; x < sheet.width; x++) {
        const ch = grid[y]![x]!;
        if (ch === ".") continue;
        const mat = matByGlyph.get(ch);
        if (!mat) continue;
        filled.push([x, y]);
        const lum = MATERIAL_LUMA[mat];
        if (lum <= 75) hasDark = true;
        if (lum >= 185) hasLight = true;
        if (isTeamMaterial(mat)) teamCount++;
      }
    }
    if (filled.length === 0) return srcRows;

    const border: Array<[number, number]> = [];
    const interior: Array<[number, number]> = [];
    for (const [x, y] of filled) {
      const isEdge =
        x === 0 ||
        x === sheet.width - 1 ||
        y === 0 ||
        y === sheet.height - 1 ||
        grid[y - 1]![x] === "." ||
        grid[y + 1]![x] === "." ||
        grid[y]![x - 1] === "." ||
        grid[y]![x + 1] === ".";
      if (isEdge) border.push([x, y]);
      else interior.push([x, y]);
    }

    if (!hasDark) {
      if (interior.length > 0) {
        for (const [x, y] of border) {
          if (grid[y]![x] !== darkGlyph) {
            grid[y]![x] = darkGlyph;
            modifiedPixels++;
          }
        }
      } else {
        const maxY = filled[filled.length - 1]![1];
        for (const [x, y] of filled) {
          if (y === maxY && grid[y]![x] !== darkGlyph) {
            grid[y]![x] = darkGlyph;
            modifiedPixels++;
          }
        }
      }
    }

    if (!hasLight) {
      const candidates = interior.length > 0 ? interior : filled.filter(([x, y]) => grid[y]![x] !== darkGlyph);
      const picks = (candidates.length > 0 ? candidates : filled).slice(0, 2);
      for (const [x, y] of picks) {
        if (grid[y]![x] !== lightGlyph) {
          grid[y]![x] = lightGlyph;
          modifiedPixels++;
        }
      }
    }

    const needTeam = Math.round((teamCount / filled.length) * 100) < 10;
    if (needTeam) {
      let paintedTeam = 0;
      for (const [x, y] of interior) {
        const cur = grid[y]![x]!;
        if (cur !== darkGlyph && cur !== lightGlyph && cur !== teamGlyph) {
          grid[y]![x] = teamGlyph;
          modifiedPixels++;
          paintedTeam++;
        }
      }
      if (paintedTeam === 0) {
        for (const [x, y] of filled) {
          const cur = grid[y]![x]!;
          if (cur !== darkGlyph && cur !== lightGlyph && cur !== teamGlyph) {
            grid[y]![x] = teamGlyph;
            modifiedPixels++;
            break;
          }
        }
      }
    }

    return grid.map((r) => r.join(""));
  };

  const nextFacings: Partial<Record<SpriteFacing, SpriteFacingModel>> = {};
  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    nextFacings[fName] = {
      still: enhanceFrame(f.still),
      moving: f.moving.map((m) => enhanceFrame(m)),
      wreck: f.wreck,
      muzzles: f.muzzles,
    };
  }

  return {
    sheet: modifiedPixels > 0 ? { ...sheet, palette, facings: nextFacings } : sheet,
    modifiedPixels,
  };
}

export type SpriteLiverySchemeId =
  | "standard_hull"
  | "faction_parade"
  | "gunmetal_stealth"
  | "high_vis_industrial";

export interface SpriteLiveryScheme {
  id: SpriteLiverySchemeId;
  shortLabel: string;
  summary: string;
}

export const SPRITE_LIVERY_SCHEMES: readonly SpriteLiveryScheme[] = [
  {
    id: "standard_hull",
    shortLabel: "Standard Hull",
    summary: "Balanced team armor + steel plates, black outline, and lamp visors.",
  },
  {
    id: "faction_parade",
    shortLabel: "Faction Parade",
    summary: "Promotes steel hull plates to full team colors for maximum faction readability.",
  },
  {
    id: "gunmetal_stealth",
    shortLabel: "Gunmetal Stealth",
    summary: "Low-visibility dark steel finish with subtle team-dark insignia and crisp black edges.",
  },
  {
    id: "high_vis_industrial",
    shortLabel: "Industrial Hi-Vis",
    summary: "High-visibility Ceres/mining hull finish with bright light-steel and pale trim.",
  },
];

/** What each livery paints a material of the stock sheet with. A material that it leaves alone is not listed. */
const LIVERY_PAINT: Record<SpriteLiverySchemeId, Partial<Record<SpriteMaterial, SpriteMaterial>>> = {
  standard_hull: {},
  faction_parade: {
    "steel-dark": "team-dark",
    steel: "team",
    "steel-light": "team-light",
    "rubber-light": "pale",
  },
  gunmetal_stealth: {
    "team-light": "steel",
    team: "steel-dark",
    "steel-light": "steel",
    pale: "steel",
    "rubber-light": "rubber",
  },
  high_vis_industrial: {
    "team-dark": "team",
    team: "team-light",
    "steel-dark": "steel",
    steel: "steel-light",
    "steel-light": "pale",
    rubber: "rubber-light",
  },
};

/**
 * Remap a sprite sheet's semantic material palette into a canonical faction livery scheme. An entry of
 * the stock sheet, in whatever livery it wears, is painted from its stock material. An entry of the
 * author's own is painted from what it is now, once: a second press changes nothing.
 */
export function applySpriteMaterialLivery(
  sheet: SpriteSheetModel,
  schemeId: SpriteLiverySchemeId | string,
): { sheet: SpriteSheetModel; changedEntries: number } {
  const paint = LIVERY_PAINT[schemeId as SpriteLiverySchemeId];
  if (!paint) return { sheet, changedEntries: 0 };
  const painted = new Set(Object.values(paint));
  const remapMaterial = (glyph: string, mat: SpriteMaterial): SpriteMaterial => {
    const stock = DEFAULT_STARTER_PALETTE.find((e) => e.glyph === glyph)?.material;
    if (stock && Object.values(LIVERY_PAINT).some((p) => (p[stock] ?? stock) === mat)) return paint[stock] ?? stock;
    return painted.has(mat) ? mat : (paint[mat] ?? mat);
  };

  let changedEntries = 0;
  const nextPalette = sheet.palette.map((entry) => {
    // Painting an entry of the author's own can make it look like a stock one, so it is painted again.
    const nextMat = remapMaterial(entry.glyph, remapMaterial(entry.glyph, entry.material));
    if (nextMat !== entry.material) changedEntries++;
    return { glyph: entry.glyph, material: nextMat };
  });
  return {
    sheet: changedEntries > 0 ? { ...sheet, palette: nextPalette } : sheet,
    changedEntries,
  };
}

export interface SpriteFacingConsistencyRow {
  facing: SpriteFacing;
  filledPixels: number;
  movingFrameCount: number;
  animatedPixelDelta: number;
  muzzleCount: number;
}

export type SpriteConsistencyFindingCode =
  | "INCOMPLETE_8_FACINGS"
  | "MISSING_WRECK_FRAME"
  | "STATIC_MOVING_ANIMATION"
  | "SILHOUETTE_SCALE_DRIFT"
  | "MISSING_MUZZLE_ANCHORS";

export interface SpriteConsistencyFinding {
  code: SpriteConsistencyFindingCode;
  facing: SpriteFacing | null;
  message: string;
}

export interface SpriteFacingConsistencyReport {
  authoredFacingCount: number;
  hasAllEightFacings: boolean;
  hasWreckFrames: boolean;
  frontFilledPixels: number;
  minFacingPixels: number;
  maxFacingPixels: number;
  scaleDriftPct: number;
  totalMuzzleCount: number;
  staticAnimationFacings: SpriteFacing[];
  consistencyScore: number;
  facings: SpriteFacingConsistencyRow[];
  findings: SpriteConsistencyFinding[];
}

function countNonEmptyPixels(rows: string[]): number {
  let n = 0;
  for (const row of rows) {
    for (const ch of row) {
      if (ch !== ".") n++;
    }
  }
  return n;
}

function diffFramePixels(a: string[], b: string[], width: number, height: number): number {
  let diff = 0;
  for (let y = 0; y < height; y++) {
    const ra = a[y] ?? "";
    const rb = b[y] ?? "";
    for (let x = 0; x < width; x++) {
      if ((ra[x] ?? ".") !== (rb[x] ?? ".")) diff++;
    }
  }
  return diff;
}

function roundAwayFromZeroSprite(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/** Audit 8-facing directional coverage, moving-frame animation delta, scale drift, wreck coverage, and muzzle anchors. */
export function auditSpriteFacingConsistency(
  sheet: SpriteSheetModel,
): SpriteFacingConsistencyReport {
  const rows: SpriteFacingConsistencyRow[] = [];
  const staticAnimationFacings: SpriteFacing[] = [];
  let hasFacingWreck = false;
  let totalMuzzleCount = 0;
  let minPixels = Number.POSITIVE_INFINITY;
  let maxPixels = 0;
  let frontFilledPixels = 0;

  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    const filled = countNonEmptyPixels(f.still);
    if (fName === "front" || frontFilledPixels === 0) {
      if (fName === "front" || !sheet.facings.front) frontFilledPixels = filled;
    }
    if (filled < minPixels) minPixels = filled;
    if (filled > maxPixels) maxPixels = filled;
    if (f.wreck && f.wreck.length > 0) hasFacingWreck = true;

    let maxDelta = 0;
    for (const mf of f.moving) {
      const d = diffFramePixels(f.still, mf, sheet.width, sheet.height);
      if (d > maxDelta) maxDelta = d;
    }
    if (f.moving.length > 0 && maxDelta === 0) {
      staticAnimationFacings.push(fName);
    }
    const muzzleCount = Object.keys(f.muzzles).length;
    totalMuzzleCount += muzzleCount;
    rows.push({
      facing: fName,
      filledPixels: filled,
      movingFrameCount: f.moving.length,
      animatedPixelDelta: maxDelta,
      muzzleCount,
    });
  }

  const authoredFacingCount = rows.length;
  const hasAllEightFacings = authoredFacingCount === ALL_FACINGS.length;
  const hasWreckFrames = sheet.wreck.length > 0 || hasFacingWreck;
  const safeMin = authoredFacingCount > 0 ? minPixels : 0;
  const scaleDriftPct =
    frontFilledPixels > 0
      ? roundAwayFromZeroSprite(((maxPixels - safeMin) / frontFilledPixels) * 100)
      : 0;

  const findings: SpriteConsistencyFinding[] = [];
  let score = 100;
  if (!hasAllEightFacings) {
    score -= 15;
    findings.push({
      code: "INCOMPLETE_8_FACINGS",
      facing: null,
      message: `Only ${authoredFacingCount}/8 directional facings authored; upgrade to 8-way facings for smooth rotation.`,
    });
  }
  if (!hasWreckFrames) {
    score -= 15;
    findings.push({
      code: "MISSING_WRECK_FRAME",
      facing: null,
      message: "No wreck sprite frame authored for destroyed-hull rendering.",
    });
  }
  let staticPenalty = 0;
  for (const sf of staticAnimationFacings) {
    staticPenalty = Math.min(30, staticPenalty + 10);
    findings.push({
      code: "STATIC_MOVING_ANIMATION",
      facing: sf,
      message: `Facing '${sf}' moving frames are identical to still (0 animated pixels).`,
    });
  }
  score -= staticPenalty;
  if (scaleDriftPct > 60) {
    score -= 15;
    findings.push({
      code: "SILHOUETTE_SCALE_DRIFT",
      facing: null,
      message: `Facing silhouette area varies by ${scaleDriftPct}% (${safeMin}..${maxPixels} px vs ${frontFilledPixels} px front).`,
    });
  }
  if (totalMuzzleCount === 0) {
    score -= 10;
    findings.push({
      code: "MISSING_MUZZLE_ANCHORS",
      facing: null,
      message: "No weapon muzzle anchors pinned on any facing.",
    });
  }

  return {
    authoredFacingCount,
    hasAllEightFacings,
    hasWreckFrames,
    frontFilledPixels,
    minFacingPixels: safeMin,
    maxFacingPixels: maxPixels,
    scaleDriftPct,
    totalMuzzleCount,
    staticAnimationFacings,
    consistencyScore: Math.max(0, score),
    facings: rows,
    findings,
  };
}

/**
 * 1-click deterministic animator for static `moving` frames: alternates tread/rubber
 * and lamp/pale pixels on `moving[0]` (or shifts the lowest painted row by 1 pixel).
 */
export function autoAnimateStaticFacings(sheet: SpriteSheetModel): {
  sheet: SpriteSheetModel;
  animatedFacingsCount: number;
  modifiedPixels: number;
} {
  const rubberGlyph = sheet.palette.find((e) => e.material === "rubber")?.glyph ?? null;
  const rubberLightGlyph = sheet.palette.find((e) => e.material === "rubber-light")?.glyph ?? null;
  const lampGlyph = sheet.palette.find((e) => e.material === "lamp")?.glyph ?? null;
  const paleGlyph = sheet.palette.find((e) => e.material === "pale")?.glyph ?? null;

  let animatedFacingsCount = 0;
  let modifiedPixels = 0;
  const nextFacings: Partial<Record<SpriteFacing, SpriteFacingModel>> = {};

  for (const fName of ALL_FACINGS) {
    const f = sheet.facings[fName];
    if (!f) continue;
    let maxDelta = 0;
    for (const mf of f.moving) {
      const d = diffFramePixels(f.still, mf, sheet.width, sheet.height);
      if (d > maxDelta) maxDelta = d;
    }
    if (f.moving.length === 0 || maxDelta > 0) {
      nextFacings[fName] = f;
      continue;
    }

    const baseRows = padOrCropRows(f.still, sheet.width, sheet.height);
    const grid = baseRows.map((r) => [...r]);
    let changed = 0;
    for (let y = 0; y < sheet.height; y++) {
      for (let x = 0; x < sheet.width; x++) {
        const ch = grid[y]![x]!;
        if (rubberGlyph && rubberLightGlyph && ch === rubberGlyph) {
          grid[y]![x] = rubberLightGlyph;
          changed++;
        } else if (rubberGlyph && rubberLightGlyph && ch === rubberLightGlyph) {
          grid[y]![x] = rubberGlyph;
          changed++;
        } else if (lampGlyph && paleGlyph && ch === lampGlyph) {
          grid[y]![x] = paleGlyph;
          changed++;
        } else if (lampGlyph && paleGlyph && ch === paleGlyph) {
          grid[y]![x] = lampGlyph;
          changed++;
        }
      }
    }

    if (changed === 0 && sheet.width > 1) {
      // Fallback: rotate the lowest painted row right by 1 cell
      for (let y = sheet.height - 1; y >= 0; y--) {
        const row = grid[y]!;
        if (row.some((c) => c !== ".")) {
          const last = row[sheet.width - 1]!;
          for (let x = sheet.width - 1; x > 0; x--) {
            row[x] = row[x - 1]!;
          }
          row[0] = last;
          changed = diffFramePixels(baseRows, grid.map((r) => r.join("")), sheet.width, sheet.height);
          break;
        }
      }
    }

    if (changed > 0) {
      animatedFacingsCount++;
      modifiedPixels += changed;
      const nextMoving = f.moving.map((m, idx) => (idx === 0 ? grid.map((r) => r.join("")) : m));
      nextFacings[fName] = { ...f, moving: nextMoving };
    } else {
      nextFacings[fName] = f;
    }
  }

  return {
    sheet: animatedFacingsCount > 0 ? { ...sheet, facings: nextFacings } : sheet,
    animatedFacingsCount,
    modifiedPixels,
  };
}
