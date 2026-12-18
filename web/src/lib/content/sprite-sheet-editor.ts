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
  const x = typeof v[0] === "number" ? Math.floor(v[0]) : fallback[0];
  const y = typeof v[1] === "number" ? Math.floor(v[1]) : fallback[1];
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
  if (isRecord(sp.palette)) {
    for (const [glyph, rawMat] of Object.entries(sp.palette)) {
      if (typeof rawMat === "string" && isSpriteMaterial(rawMat)) {
        palette.push({ glyph, material: rawMat });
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

  return { width, height, anchor, palette, facings, wreck };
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

  const paletteObj: Record<string, JsonValue> = {};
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
  const chars = [...(rows[y] ?? ".".repeat(sheet.width))];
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
  const cx = Math.max(0, Math.min(sheet.width - 1, Math.floor(x)));
  const cy = Math.max(0, Math.min(sheet.height - 1, Math.floor(y)));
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
  const cx = Math.max(0, Math.min(sheet.width - 1, Math.floor(x)));
  const cy = Math.max(0, Math.min(sheet.height - 1, Math.floor(y)));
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
  if (!f || f.moving.length <= MOVING_MIN_FRAMES) return sheet;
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
      muzzles[k] = mirror ? [Math.max(0, sheet.width - 1 - mx), my] : [mx, my];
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

/** Resize every frame in the sprite sheet cleanly within `1..=96`, clamping anchor & muzzles. */
export function resizeSpriteSheet(
  sheet: SpriteSheetModel,
  nextW: number,
  nextH: number,
): SpriteSheetModel {
  const width = Math.max(1, Math.min(SPRITE_MAX, Math.floor(nextW)));
  const height = Math.max(1, Math.min(SPRITE_MAX, Math.floor(nextH)));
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

  let baseRows: string[] | null = null;
  if (mode === "wreck") {
    baseRows =
      resolved.wreck ??
      (sheet.wreck.length > 0 ? sheet.wreck[step % sheet.wreck.length]! : resolved.still);
  } else if (mode === "moving" && resolved.moving.length > 0) {
    baseRows = resolved.moving[step % resolved.moving.length]!;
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

/** Generate a crisp 16x14 starter sprite sheet that immediately passes `Look::parse` & `validateSpriteSheet`. */
export function buildStarterSpriteSheet(
  kind: "vehicle" | "walker" | "drone",
  weaponId = "cannon",
): SpriteSheetModel {
  const palette = DEFAULT_STARTER_PALETTE.map((e) => ({ ...e }));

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
      anchor: [8, 13],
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
      anchor: [8, 12],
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
    ".krk........krk.",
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
    ".kuk........kuk.",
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
