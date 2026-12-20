// Pure DOM-free Unit Look Paper-Doll & Sprite Sheet Silhouette, Palette Contrast,
// Team-Livery Readability, and Frame Auto-Center Auditor (Content Studio PR 49).
import type { JsonValue } from "../proto";
import type { ModelCatalogEntry } from "./store";
import {
  ALL_FACINGS,
  parseSpriteSheet,
  REQUIRED_FACINGS,
  resolveMaterialColor,
  SPRITE_MATERIALS,
  type SpriteFacing,
  type SpriteMaterial,
} from "./sprite-sheet-editor";
import { parseUnitLook } from "./look-editor";

export type LookSilhouetteFindingCode =
  | "OFF_CENTER_DOLL"
  | "LOW_DOLL_SYMMETRY"
  | "EMPTY_SPRITE_FRAME"
  | "OFF_CENTER_SPRITE"
  | "UNKNOWN_PALETTE_GLYPH"
  | "LOW_PALETTE_CONTRAST"
  | "LOW_TEAM_LIVERY_SHARE"
  | "FACING_SILHOUETTE_DRIFT"
  | "UNKNOWN_BAKED_MODEL"
  | "MODEL_SIZE_MISMATCH";

export interface LookSilhouetteFinding {
  code: LookSilhouetteFindingCode;
  severity: "error" | "warn";
  message: string;
}

export interface FacingSilhouetteMetrics {
  facing: SpriteFacing;
  fillPct: number;
  teamColorPct: number;
  bboxWidth: number;
  bboxHeight: number;
  offsetX: number;
  offsetY: number;
  isEmpty: boolean;
}

export interface LookSilhouetteAuditReport {
  hasDoll: boolean;
  dollFillPct: number;
  dollSymmetryPct: number;
  dollOffsetX: number;
  dollOffsetY: number;
  hasSprites: boolean;
  definedFacingCount: number;
  facingMetrics: FacingSilhouetteMetrics[];
  luminanceSpan: number;
  teamPixelSharePct: number;
  fillConsistencySpreadPct: number;
  readabilityScore: number;
  findings: LookSilhouetteFinding[];
  errorCount: number;
  warnCount: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function isOpaque(ch: string): boolean {
  return ch !== "." && ch !== " " && ch !== "";
}

function relativeLuminance(hex: string): number {
  const clean = hex.replace(/^#/, "");
  if (clean.length !== 6) return 0.5;
  const r = parseInt(clean.slice(0, 2), 16) / 255;
  const g = parseInt(clean.slice(2, 4), 16) / 255;
  const b = parseInt(clean.slice(4, 6), 16) / 255;
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

interface GridGeometry {
  opaqueCount: number;
  totalCells: number;
  minX: number;
  maxX: number;
  minY: number;
  maxY: number;
  offsetX: number;
  offsetY: number;
  symmetryPct: number;
}

function analyzeGrid(rows: readonly string[], width: number, height: number): GridGeometry {
  let opaqueCount = 0;
  let minX = width;
  let maxX = -1;
  let minY = height;
  let maxY = -1;
  let symAgree = 0;
  let symPairs = 0;

  for (let y = 0; y < height; y++) {
    const row = rows[y] ?? "";
    for (let x = 0; x < width; x++) {
      const ch = row[x] ?? ".";
      const op = isOpaque(ch);
      if (op) {
        opaqueCount++;
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
      }
      const mx = width - 1 - x;
      if (x <= mx) {
        const mch = row[mx] ?? ".";
        symPairs++;
        if (op === isOpaque(mch)) symAgree++;
      }
    }
  }

  const totalCells = Math.max(1, width * height);
  if (opaqueCount === 0) {
    return {
      opaqueCount: 0,
      totalCells,
      minX: 0,
      maxX: -1,
      minY: 0,
      maxY: -1,
      offsetX: 0,
      offsetY: 0,
      symmetryPct: 100,
    };
  }

  const bboxCenterX = (minX + maxX) / 2;
  const bboxCenterY = (minY + maxY) / 2;
  const gridCenterX = (width - 1) / 2;
  const gridCenterY = (height - 1) / 2;

  return {
    opaqueCount,
    totalCells,
    minX,
    maxX,
    minY,
    maxY,
    offsetX: Math.round(bboxCenterX - gridCenterX),
    offsetY: Math.round(bboxCenterY - gridCenterY),
    symmetryPct: Math.round((symAgree / Math.max(1, symPairs)) * 100),
  };
}

function shiftGridRows(
  rows: readonly string[],
  width: number,
  height: number,
  dx: number,
  dy: number,
): { rows: string[]; shifted: boolean } {
  const geom = analyzeGrid(rows, width, height);
  if (geom.opaqueCount === 0 || (dx === 0 && dy === 0)) {
    return { rows: [...rows], shifted: false };
  }
  if (
    geom.minX + dx < 0 ||
    geom.maxX + dx >= width ||
    geom.minY + dy < 0 ||
    geom.maxY + dy >= height
  ) {
    return { rows: [...rows], shifted: false };
  }
  const grid: string[][] = Array.from({ length: height }, () =>
    Array.from({ length: width }, () => "."),
  );
  for (let y = 0; y < height; y++) {
    const row = rows[y] ?? "";
    for (let x = 0; x < width; x++) {
      const ch = row[x] ?? ".";
      if (!isOpaque(ch)) continue;
      const ny = y + dy;
      const nx = x + dx;
      const targetRow = grid[ny];
      if (targetRow && nx >= 0 && nx < width) {
        targetRow[nx] = ch;
      }
    }
  }
  return { rows: grid.map((r) => r.join("")), shifted: true };
}

function centerGridRows(
  rows: readonly string[],
  width: number,
  height: number,
  centerY = true,
): {
  rows: string[];
  shifted: boolean;
  dx: number;
  dy: number;
} {
  const geom = analyzeGrid(rows, width, height);
  if (geom.opaqueCount === 0) {
    return { rows: [...rows], shifted: false, dx: 0, dy: 0 };
  }
  const dx = -geom.offsetX;
  const dy = centerY ? -geom.offsetY : 0;
  const res = shiftGridRows(rows, width, height, dx, dy);
  return { rows: res.rows, shifted: res.shifted, dx: res.shifted ? dx : 0, dy: res.shifted ? dy : 0 };
}

/**
 * Audit a unit look document for paper-doll symmetry/centering, sprite sheet
 * silhouette consistency, palette luminance contrast, team-livery pixel share,
 * and baked model dimension parity.
 */
export function auditLookSilhouette(
  doc: JsonValue | null,
  modelsCatalog: readonly ModelCatalogEntry[] = [],
): LookSilhouetteAuditReport {
  const look = parseUnitLook(doc);
  const sheet = parseSpriteSheet(doc);
  const findings: LookSilhouetteFinding[] = [];

  let hasDoll = false;
  let dollFillPct = 0;
  let dollSymmetryPct = 100;
  let dollOffsetX = 0;
  let dollOffsetY = 0;

  if (look?.doll && look.doll.width > 0 && look.doll.height > 0) {
    hasDoll = true;
    const g = analyzeGrid(look.doll.rows, look.doll.width, look.doll.height);
    dollFillPct = Math.round((g.opaqueCount / g.totalCells) * 100);
    dollSymmetryPct = g.symmetryPct;
    dollOffsetX = g.offsetX;
    dollOffsetY = g.offsetY;

    if (Math.abs(dollOffsetX) >= 2 || Math.abs(dollOffsetY) >= 2) {
      findings.push({
        code: "OFF_CENTER_DOLL",
        severity: "warn",
        message: `Paper-doll silhouette is off-center by (${dollOffsetX}, ${dollOffsetY}) px.`,
      });
    }
    if (g.opaqueCount > 0 && dollSymmetryPct < 75) {
      findings.push({
        code: "LOW_DOLL_SYMMETRY",
        severity: "warn",
        message: `Paper-doll horizontal silhouette symmetry is ${dollSymmetryPct}% (below 75%).`,
      });
    }
  }

  // Model binding & canonical Rust check_look size parity (height within 2%, width within 0.5x..2.0x)
  const modelId = look?.model.trim() ?? "";
  if (modelId && modelsCatalog.length > 0) {
    const matched = modelsCatalog.find((m) => m.id === modelId);
    if (!matched) {
      findings.push({
        code: "UNKNOWN_BAKED_MODEL",
        severity: "error",
        message: `Assigned baked model "${modelId}" is not in the compiled model catalog.`,
      });
    } else if (matched.size_cm[0] > 0 && matched.size_cm[1] > 0 && look && look.sizeWidthCm > 0 && look.sizeHeightCm > 0) {
      const lw = look.sizeWidthCm;
      const lh = look.sizeHeightCm;
      const mw = matched.size_cm[0];
      const mh = matched.size_cm[1];
      const heightRefused = Math.abs(mh - lh) * 50 > lh;
      const widthRefused = mw * 2 < lw || mw > lw * 2;
      if (heightRefused || widthRefused) {
        findings.push({
          code: "MODEL_SIZE_MISMATCH",
          severity: "error",
          message: `Look dimensions (${lw}×${lh} cm) violate canonical model bounds for "${modelId}" (${mw}×${mh} cm; height must stay within 2%, width within 0.5x–2x).`,
        });
      }
    }
  }

  // Sprite sheet analysis
  const facingMetrics: FacingSilhouetteMetrics[] = [];
  let luminanceSpan = 0;
  let teamPixelSharePct = 0;
  let fillConsistencySpreadPct = 0;

  if (sheet && sheet.width > 0 && sheet.height > 0) {
    const matByGlyph = new Map<string, SpriteMaterial>();
    for (const p of sheet.palette) {
      matByGlyph.set(p.glyph, p.material);
    }

    const usedMaterials = new Set<SpriteMaterial>();
    let totalOpaque = 0;
    let totalTeam = 0;
    let minFill = 100;
    let maxFill = 0;

    for (const facing of ALL_FACINGS) {
      const model = sheet.facings[facing];
      if (!model) continue;

      const g = analyzeGrid(model.still, sheet.width, sheet.height);
      let facingTeam = 0;
      const unknownGlyphs = new Set<string>();
      for (let y = 0; y < sheet.height; y++) {
        const row = model.still[y] ?? "";
        for (let x = 0; x < sheet.width; x++) {
          const ch = row[x] ?? ".";
          if (!isOpaque(ch)) continue;
          const mat = matByGlyph.get(ch);
          if (mat) {
            usedMaterials.add(mat);
            if (mat === "team" || mat === "team-dark" || mat === "team-light") {
              facingTeam++;
            }
          } else {
            unknownGlyphs.add(ch);
          }
        }
      }
      if (unknownGlyphs.size > 0) {
        findings.push({
          code: "UNKNOWN_PALETTE_GLYPH",
          severity: "error",
          message: `Sprite facing "${facing}" still frame uses glyph(s) absent from sprites.palette: ${[...unknownGlyphs].sort().join(", ")}.`,
        });
      }

      const fillPct = Math.round((g.opaqueCount / g.totalCells) * 100);
      const teamPct =
        g.opaqueCount > 0 ? Math.round((facingTeam / g.opaqueCount) * 100) : 0;

      totalOpaque += g.opaqueCount;
      totalTeam += facingTeam;
      if (g.opaqueCount > 0) {
        if (fillPct < minFill) minFill = fillPct;
        if (fillPct > maxFill) maxFill = fillPct;
      }

      facingMetrics.push({
        facing,
        fillPct,
        teamColorPct: teamPct,
        bboxWidth: g.opaqueCount > 0 ? g.maxX - g.minX + 1 : 0,
        bboxHeight: g.opaqueCount > 0 ? g.maxY - g.minY + 1 : 0,
        offsetX: g.offsetX,
        offsetY: g.offsetY,
        isEmpty: g.opaqueCount === 0,
      });

      if (g.opaqueCount === 0) {
        findings.push({
          code: "EMPTY_SPRITE_FRAME",
          severity: "error",
          message: `Sprite facing "${facing}" still frame has zero opaque pixels.`,
        });
      } else if (Math.abs(g.offsetX) >= 2) {
        findings.push({
          code: "OFF_CENTER_SPRITE",
          severity: "warn",
          message: `Sprite facing "${facing}" is horizontally off-center by ${g.offsetX} px.`,
        });
      }
    }

    if (usedMaterials.size > 0) {
      let minLum = 1;
      let maxLum = 0;
      for (const mat of usedMaterials) {
        const lum = relativeLuminance(resolveMaterialColor(mat, "cobalt"));
        if (lum < minLum) minLum = lum;
        if (lum > maxLum) maxLum = lum;
      }
      luminanceSpan = Number((maxLum - minLum).toFixed(2));
      if (usedMaterials.size >= 2 && luminanceSpan < 0.18) {
        findings.push({
          code: "LOW_PALETTE_CONTRAST",
          severity: "warn",
          message: `Used sprite materials have low luminance contrast span (${luminanceSpan}; recommend ≥ 0.18).`,
        });
      }
    }

    teamPixelSharePct =
      totalOpaque > 0 ? Math.round((totalTeam / totalOpaque) * 100) : 0;
    if (totalOpaque > 0 && teamPixelSharePct < 8) {
      findings.push({
        code: "LOW_TEAM_LIVERY_SHARE",
        severity: "warn",
        message: `Team-tinted materials cover only ${teamPixelSharePct}% of sprite pixels (below 8% visibility floor).`,
      });
    }

    if (facingMetrics.filter((f) => !f.isEmpty).length >= 2) {
      fillConsistencySpreadPct = maxFill - minFill;
      if (fillConsistencySpreadPct > 35) {
        findings.push({
          code: "FACING_SILHOUETTE_DRIFT",
          severity: "warn",
          message: `Sprite fill ratio swings by ${fillConsistencySpreadPct}% across facings (above 35% consistency band).`,
        });
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;
  const readabilityScore = Math.max(
    0,
    100 - errorCount * 20 - warnCount * 8,
  );

  return {
    hasDoll,
    dollFillPct,
    dollSymmetryPct,
    dollOffsetX,
    dollOffsetY,
    hasSprites: Boolean(sheet),
    definedFacingCount: facingMetrics.length,
    facingMetrics,
    luminanceSpan,
    teamPixelSharePct,
    fillConsistencySpreadPct,
    readabilityScore,
    findings,
    errorCount,
    warnCount,
  };
}

/**
 * 1-click visual repair: center off-center paper-doll rows and sprite sheet
 * frames (`still`, `moving[]`, `wreck`) without clipping any opaque pixels.
 */
export function autoCenterLookFrames(doc: JsonValue): {
  doc: JsonValue;
  fixedCount: number;
} {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  let fixedCount = 0;

  // Center paper-doll
  const doll = asRecord(clone.doll);
  if (Array.isArray(doll.rows) && doll.rows.length > 0) {
    const rows = doll.rows.map((r) => String(r ?? ""));
    const height = rows.length;
    const width = Math.max(0, ...rows.map((r) => r.length));
    if (width > 0 && height > 0) {
      const res = centerGridRows(rows, width, height);
      if (res.shifted) {
        doll.rows = res.rows;
        clone.doll = doll;
        fixedCount++;
      }
    }
  }

  // Center sprite sheet frames
  const sprites = asRecord(clone.sprites);
  const sSize = Array.isArray(sprites.size) ? sprites.size : null;
  const rawW = sSize && sSize.length >= 2 ? Number(sSize[0]) : 0;
  const rawH = sSize && sSize.length >= 2 ? Number(sSize[1]) : 0;
  const sW = Number.isFinite(rawW) ? Math.floor(rawW) : 0;
  const sH = Number.isFinite(rawH) ? Math.floor(rawH) : 0;

  if (sW > 0 && sH > 0) {
    // Sprites are grounded on `sprites.anchor[1]`: NEVER shift vertically (dy = 0),
    // shift each facing's still/moving/wreck frames horizontally together, and move
    // muzzles + ground anchor X with the shift (B-129 / `mush-pixel/src/look.rs:1292`).
    const facings = asRecord(sprites.facings);
    let anchorDx: number | null = null;
    for (const [facingKey, rawFacing] of Object.entries(facings)) {
      const f = asRecord(rawFacing);
      let facingDx = 0;
      if (Array.isArray(f.still)) {
        const res = centerGridRows(
          f.still.map((r) => String(r ?? "")),
          sW,
          sH,
          false,
        );
        if (res.shifted) {
          f.still = res.rows;
          facingDx = res.dx;
          fixedCount++;
          if (facingKey === "front" || anchorDx === null) {
            anchorDx = res.dx;
          }
          // Shift muzzle X coordinates on this facing by the exact same horizontal delta
          if (f.muzzles && typeof f.muzzles === "object" && !Array.isArray(f.muzzles)) {
            const muzzles = asRecord(f.muzzles);
            for (const [mKey, rawCoord] of Object.entries(muzzles)) {
              if (Array.isArray(rawCoord) && rawCoord.length >= 2) {
                const baseX = Number(rawCoord[0]);
                const baseY = Number(rawCoord[1]);
                const mx = Math.max(
                  0,
                  Math.min(sW - 1, (Number.isFinite(baseX) ? Math.floor(baseX) : 0) + res.dx),
                );
                const my = Math.max(
                  0,
                  Math.min(sH - 1, Number.isFinite(baseY) ? Math.floor(baseY) : 0),
                );
                muzzles[mKey] = [mx, my];
              }
            }
            f.muzzles = muzzles;
          }
        }
      }
      if (Array.isArray(f.moving)) {
        f.moving = f.moving.map((frame) => {
          if (!Array.isArray(frame)) return frame;
          const rows = frame.map((r) => String(r ?? ""));
          const res =
            facingDx !== 0
              ? shiftGridRows(rows, sW, sH, facingDx, 0)
              : centerGridRows(rows, sW, sH, false);
          if (res.shifted) fixedCount++;
          return res.shifted ? res.rows : frame;
        });
      }
      if (Array.isArray(f.wreck)) {
        const rows = f.wreck.map((r) => String(r ?? ""));
        const res =
          facingDx !== 0
            ? shiftGridRows(rows, sW, sH, facingDx, 0)
            : centerGridRows(rows, sW, sH, false);
        if (res.shifted) {
          f.wreck = res.rows;
          fixedCount++;
        }
      }
    }
    if (Array.isArray(sprites.wreck)) {
      sprites.wreck = sprites.wreck.map((frame) => {
        if (!Array.isArray(frame)) return frame;
        const rows = frame.map((r) => String(r ?? ""));
        const res =
          anchorDx !== null && anchorDx !== 0
            ? shiftGridRows(rows, sW, sH, anchorDx, 0)
            : centerGridRows(rows, sW, sH, false);
        if (res.shifted) fixedCount++;
        return res.shifted ? res.rows : frame;
      });
    }
    if (anchorDx !== null && anchorDx !== 0 && Array.isArray(sprites.anchor) && sprites.anchor.length >= 2) {
      const baseAx = Number(sprites.anchor[0]);
      const baseAy = Number(sprites.anchor[1]);
      const nextAx = Math.max(0, Math.min(sW - 1, (Number.isFinite(baseAx) ? Math.floor(baseAx) : 0) + anchorDx));
      const nextAy = Math.max(0, Math.min(sH - 1, Number.isFinite(baseAy) ? Math.floor(baseAy) : 0));
      if (nextAx !== baseAx) {
        sprites.anchor = [nextAx, nextAy];
      }
    }
    sprites.facings = facings;
    clone.sprites = sprites;
  }

  return { doc: fixedCount > 0 ? (clone as unknown as JsonValue) : doc, fixedCount };
}

/**
 * 1-click canonical repair: snap look `size_cm` to the assigned baked model's
 * exact `[width_cm, height_cm]` so `check_look` height (2%) and width (0.5x–2x)
 * bounds pass cleanly.
 */
export function syncLookSizeToModel(
  doc: JsonValue,
  modelsCatalog: readonly ModelCatalogEntry[],
): { doc: JsonValue; changed: boolean } {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const modelId = typeof clone.model === "string" ? clone.model.trim() : "";
  if (!modelId) return { doc, changed: false };
  const matched = modelsCatalog.find((m) => m.id === modelId);
  if (!matched || matched.size_cm[0] <= 0 || matched.size_cm[1] <= 0) {
    return { doc, changed: false };
  }
  const cur = Array.isArray(clone.size_cm) ? clone.size_cm : [];
  if (Number(cur[0]) === matched.size_cm[0] && Number(cur[1]) === matched.size_cm[1]) {
    return { doc, changed: false };
  }
  clone.size_cm = [matched.size_cm[0], matched.size_cm[1]];
  return { doc: clone as unknown as JsonValue, changed: true };
}

export type LookVisualReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface LookVisualReadinessReport {
  audit: LookSilhouetteAuditReport;
  readinessScore: number;
  grade: LookVisualReadinessGrade;
  readyForRelease: boolean;
  hasModel: boolean;
  modelValid: boolean;
  missingRequiredFacings: SpriteFacing[];
  emptyFacingCount: number;
  offCenterFacingCount: number;
  unknownPaletteGlyphs: string[];
  autoFixableCount: number;
  manualActionCount: number;
  nextPriorityAction: string;
}

export interface LookVisualHealResult {
  doc: JsonValue;
  changed: boolean;
  totalFixes: number;
  modelRepaired: boolean;
  modelSizeSnapped: boolean;
  dollCentered: boolean;
  dollMirrored: boolean;
  unknownGlyphsRegistered: number;
  emptyFacingsRepaired: number;
  missingFacingsSeeded: number;
  spriteFramesCentered: number;
  teamLiveryBoosted: boolean;
  contrastEnhanced: boolean;
  beforeScore: number;
  afterScore: number;
  summary: string;
}

const KNOWN_SPRITE_MATERIAL_SET = new Set<string>(SPRITE_MATERIALS);

const DEFAULT_GLYPH_MATERIAL: Record<string, SpriteMaterial> = {
  d: "team-dark",
  t: "team",
  l: "team-light",
  k: "black",
  s: "steel-dark",
  m: "steel",
  h: "steel-light",
  p: "pale",
  r: "rubber",
  u: "rubber-light",
  g: "lamp",
};

const FREE_GLYPH_POOL = "kptlhdmrsug0123456789abcdefijnoqvwxyz";

const AUTO_FIXABLE_CODES = new Set<LookSilhouetteFindingCode>([
  "OFF_CENTER_DOLL",
  "LOW_DOLL_SYMMETRY",
  "UNKNOWN_BAKED_MODEL",
  "MODEL_SIZE_MISMATCH",
  "UNKNOWN_PALETTE_GLYPH",
  "EMPTY_SPRITE_FRAME",
  "OFF_CENTER_SPRITE",
  "LOW_PALETTE_CONTRAST",
  "LOW_TEAM_LIVERY_SHARE",
]);

function isTeamSpriteMaterial(mat: string): boolean {
  return mat === "team" || mat === "team-dark" || mat === "team-light";
}

function materialLuminance(mat: string): number {
  if (!KNOWN_SPRITE_MATERIAL_SET.has(mat)) return 0.5;
  return relativeLuminance(resolveMaterialColor(mat as SpriteMaterial, "cobalt"));
}

function gradeFromScore(score: number): LookVisualReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 65) return "C";
  if (score >= 50) return "D";
  return "F";
}

function ordinalCompare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function oppositeHorizontalSpriteFacing(facing: SpriteFacing): SpriteFacing | null {
  switch (facing) {
    case "right":
      return "left";
    case "left":
      return "right";
    case "front_right":
      return "front_left";
    case "front_left":
      return "front_right";
    case "rear_right":
      return "rear_left";
    case "rear_left":
      return "rear_right";
    default:
      return null;
  }
}

function padOrCropGridRows(rows: readonly string[], width: number, height: number): string[] {
  const out: string[] = [];
  for (let y = 0; y < height; y++) {
    const src = rows[y] ?? "";
    if (src.length >= width) {
      out.push(src.slice(0, width));
    } else {
      out.push(src + ".".repeat(width - src.length));
    }
  }
  return out;
}

function mirrorSpriteRowsHorizontally(rows: readonly string[], width: number, height: number): string[] {
  return padOrCropGridRows(rows, width, height).map((row) => [...row].reverse().join(""));
}

function parseRawDollLegend(
  legendVal: unknown,
): Array<{ glyph: string; section: string; facet: string }> {
  const rec = asRecord(legendVal);
  const out: Array<{ glyph: string; section: string; facet: string }> = [];
  for (const [glyph, entry] of Object.entries(rec)) {
    if (glyph.length !== 1) continue;
    if (Array.isArray(entry)) {
      out.push({
        glyph,
        section: typeof entry[0] === "string" ? entry[0].trim() : "",
        facet: typeof entry[1] === "string" ? entry[1].trim() : "",
      });
    } else if (entry && typeof entry === "object") {
      const eRec = asRecord(entry);
      out.push({
        glyph,
        section: typeof eRec.section === "string" ? eRec.section.trim() : "",
        facet: typeof eRec.facet === "string" ? eRec.facet.trim() : "",
      });
    }
  }
  return out;
}

function mirrorDollSideToken(section: string): string {
  if (section.startsWith("left_")) return `right_${section.slice(5)}`;
  if (section.startsWith("right_")) return `left_${section.slice(6)}`;
  if (section.startsWith("port_")) return `starboard_${section.slice(5)}`;
  if (section.startsWith("starboard_")) return `port_${section.slice(10)}`;
  return section;
}

function mirrorDollFacetToken(facet: string): string {
  if (facet === "left") return "right";
  if (facet === "right") return "left";
  if (facet === "port") return "starboard";
  if (facet === "starboard") return "port";
  return facet;
}

function expectedRawDollMirrorGlyph(
  legend: ReadonlyArray<{ glyph: string; section: string; facet: string }>,
  glyph: string,
): string {
  if (!isOpaque(glyph)) return ".";
  const entry = legend.find((e) => e.glyph === glyph);
  if (!entry) return glyph;
  const mSec = mirrorDollSideToken(entry.section);
  const mFac = mirrorDollFacetToken(entry.facet);
  if (mSec !== entry.section || mFac !== entry.facet) {
    const pair = legend.find((e) => e.section === mSec && e.facet === mFac);
    if (pair) return pair.glyph;
  }
  return glyph;
}

function mirrorRawDollRows(
  rows: readonly string[],
  width: number,
  height: number,
  legendVal: unknown,
): { rows: string[]; changed: boolean } {
  if (width <= 1 || height <= 0) return { rows: [...rows], changed: false };
  const legend = parseRawDollLegend(legendVal);
  const padded = padOrCropGridRows(rows, width, height);
  const half = Math.floor(width / 2);
  let changed = false;
  const out: string[] = [];

  for (let y = 0; y < height; y++) {
    const src = padded[y]!;
    const chars = [...src];
    let leftOpaque = 0;
    let rightOpaque = 0;
    for (let x = 0; x < half; x++) {
      if (isOpaque(chars[x]!)) leftOpaque++;
      if (isOpaque(chars[width - 1 - x]!)) rightOpaque++;
    }
    if (leftOpaque === 0 && rightOpaque > 0) {
      for (let x = 0; x < half; x++) {
        chars[x] = expectedRawDollMirrorGlyph(legend, chars[width - 1 - x]!);
      }
    } else {
      for (let x = 0; x < half; x++) {
        chars[width - 1 - x] = expectedRawDollMirrorGlyph(legend, chars[x]!);
      }
    }
    const nextRow = chars.join("");
    if (nextRow !== src) changed = true;
    out.push(nextRow);
  }
  return { rows: out, changed };
}

function ensurePaletteGlyph(
  paletteObj: Record<string, unknown>,
  matcher: (mat: string) => boolean,
  preferredGlyph: string,
  fallbackMaterial: SpriteMaterial,
): string {
  const keys = Object.keys(paletteObj).sort(ordinalCompare);
  for (const k of keys) {
    const v = paletteObj[k];
    if (k.length === 1 && typeof v === "string" && matcher(v)) {
      return k;
    }
  }
  if (!(preferredGlyph in paletteObj)) {
    paletteObj[preferredGlyph] = fallbackMaterial;
    return preferredGlyph;
  }
  for (const ch of FREE_GLYPH_POOL) {
    if (!(ch in paletteObj)) {
      paletteObj[ch] = fallbackMaterial;
      return ch;
    }
  }
  paletteObj[preferredGlyph] = fallbackMaterial;
  return preferredGlyph;
}

function buildMinimalStarterStill(
  width: number,
  height: number,
  anchorY: number,
  fillGlyph: string,
  outlineGlyph: string,
): string[] {
  const grid: string[][] = Array.from({ length: height }, () =>
    Array.from({ length: width }, () => "."),
  );
  const bw = Math.min(4, width);
  const bh = Math.min(4, height);
  const x0 = Math.floor((width - bw) / 2);
  const bottomY = Math.max(bh - 1, Math.min(height - 1, anchorY));
  const y0 = Math.max(0, bottomY - bh + 1);
  for (let y = y0; y < y0 + bh; y++) {
    for (let x = x0; x < x0 + bw; x++) {
      const isBorder =
        bw >= 3 && bh >= 3 && (x === x0 || x === x0 + bw - 1 || y === y0 || y === y0 + bh - 1);
      grid[y]![x] = isBorder ? outlineGlyph : fillGlyph;
    }
  }
  return grid.map((r) => r.join(""));
}

/**
 * Compute a composite Look Visual Readiness scorecard across baked model binding,
 * paper-doll centering/symmetry, sprite facing coverage, palette integrity, contrast,
 * and team-livery visibility (Engine #79).
 */
export function analyzeLookVisualReadiness(
  doc: JsonValue | null,
  modelsCatalog: readonly ModelCatalogEntry[] = [],
): LookVisualReadinessReport {
  const audit = auditLookSilhouette(doc, modelsCatalog);
  const rec = asRecord(doc);
  const rawModel = typeof rec.model === "string" ? rec.model.trim() : "";
  const hasModel = rawModel.length > 0;
  const modelValid =
    !hasModel ||
    !audit.findings.some(
      (f) => f.code === "UNKNOWN_BAKED_MODEL" || f.code === "MODEL_SIZE_MISMATCH",
    );

  const definedSet = new Set<SpriteFacing>(audit.facingMetrics.map((m) => m.facing));
  const missingRequiredFacings: SpriteFacing[] = audit.hasSprites
    ? REQUIRED_FACINGS.filter((f) => !definedSet.has(f))
    : [];
  const emptyFacingCount = audit.facingMetrics.filter((m) => m.isEmpty).length;
  const offCenterFacingCount = audit.facingMetrics.filter(
    (m) => !m.isEmpty && Math.abs(m.offsetX) >= 2,
  ).length;

  const unknownGlyphSet = new Set<string>();
  const sprites = asRecord(rec.sprites);
  const sSize = Array.isArray(sprites.size) ? sprites.size : null;
  const sW = sSize && sSize.length >= 2 && Number.isFinite(Number(sSize[0])) ? Math.floor(Number(sSize[0])) : 0;
  const sH = sSize && sSize.length >= 2 && Number.isFinite(Number(sSize[1])) ? Math.floor(Number(sSize[1])) : 0;
  if (sW > 0 && sH > 0) {
    const palRec = asRecord(sprites.palette);
    const validGlyphs = new Set<string>();
    for (const [g, m] of Object.entries(palRec)) {
      if (g.length === 1 && typeof m === "string" && KNOWN_SPRITE_MATERIAL_SET.has(m)) {
        validGlyphs.add(g);
      }
    }
    const facingsRec = asRecord(sprites.facings);
    for (const facing of ALL_FACINGS) {
      const fm = asRecord(facingsRec[facing]);
      if (!Array.isArray(fm.still)) continue;
      for (let y = 0; y < sH; y++) {
        const row = String(fm.still[y] ?? "");
        for (let x = 0; x < sW; x++) {
          const ch = row[x] ?? ".";
          if (isOpaque(ch) && !validGlyphs.has(ch)) {
            unknownGlyphSet.add(ch);
          }
        }
      }
    }
  }
  const unknownPaletteGlyphs = [...unknownGlyphSet].sort(ordinalCompare);

  const autoFixableFindings = audit.findings.filter((f) => AUTO_FIXABLE_CODES.has(f.code)).length;
  const autoFixableMissingFacings =
    audit.hasSprites && audit.definedFacingCount > 0 ? missingRequiredFacings.length : 0;
  const autoFixableCount = autoFixableFindings + autoFixableMissingFacings;

  const driftFindings = audit.findings.filter((f) => f.code === "FACING_SILHOUETTE_DRIFT").length;
  const manualActionCount =
    driftFindings + (!hasModel && !audit.hasSprites ? 1 : 0) + (!audit.hasDoll ? 1 : 0);

  const rawScore =
    audit.readabilityScore -
    (!hasModel && !audit.hasSprites ? 25 : 0) -
    (!audit.hasDoll ? 10 : 0) -
    missingRequiredFacings.length * 8;
  const readinessScore = Math.max(0, Math.min(100, rawScore));
  const grade = gradeFromScore(readinessScore);
  const readyForRelease =
    audit.errorCount === 0 &&
    missingRequiredFacings.length === 0 &&
    (hasModel || audit.hasSprites) &&
    readinessScore >= 80;

  let nextPriorityAction = "Visual readiness checks passed";
  if (autoFixableCount > 0) {
    nextPriorityAction = `Heal ${autoFixableCount} visual/silhouette defect(s) in 1 click`;
  } else if (!hasModel && !audit.hasSprites) {
    nextPriorityAction = "Bind a baked 3D model or create a custom sprite sheet";
  } else if (!audit.hasDoll) {
    nextPriorityAction = "Stamp or auto-fit a damage paper-doll";
  } else if (driftFindings > 0) {
    nextPriorityAction = "Rebalance facing silhouette proportions manually";
  }

  return {
    audit,
    readinessScore,
    grade,
    readyForRelease,
    hasModel,
    modelValid,
    missingRequiredFacings,
    emptyFacingCount,
    offCenterFacingCount,
    unknownPaletteGlyphs,
    autoFixableCount,
    manualActionCount,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent Look Visual Quality Healer: repairs baked model bindings & size parity,
 * centers and semantically mirrors paper-doll silhouettes, registers unknown sprite palette
 * glyphs, repairs empty/missing required sprite facings, horizontally centers off-center sprite
 * frames (preserving B-129 anchor/muzzle sync), boosts team-livery visibility, and restores
 * palette luminance contrast (Engine #79).
 */
export function healLookVisualQuality(
  doc: JsonValue,
  modelsCatalog: readonly ModelCatalogEntry[] = [],
): LookVisualHealResult {
  const beforeReport = analyzeLookVisualReadiness(doc, modelsCatalog);
  const beforeScore = beforeReport.readinessScore;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;

  let modelRepaired = false;
  let modelSizeSnapped = false;
  let dollCentered = false;
  let dollMirrored = false;
  let unknownGlyphsRegistered = 0;
  let emptyFacingsRepaired = 0;
  let missingFacingsSeeded = 0;
  let spriteFramesCentered = 0;
  let teamLiveryBoosted = false;
  let contrastEnhanced = false;

  const hasValidSprites = (() => {
    const sp = asRecord(clone.sprites);
    const sz = Array.isArray(sp.size) ? sp.size : null;
    const w = sz && sz.length >= 2 && Number.isFinite(Number(sz[0])) ? Math.floor(Number(sz[0])) : 0;
    const h = sz && sz.length >= 2 && Number.isFinite(Number(sz[1])) ? Math.floor(Number(sz[1])) : 0;
    return w > 0 && h > 0;
  })();

  // Stage 1: Baked model & size parity
  const rawModel = typeof clone.model === "string" ? clone.model.trim() : "";
  if (rawModel && modelsCatalog.length > 0) {
    const matched = modelsCatalog.find((m) => m.id === rawModel);
    if (!matched) {
      if (hasValidSprites) {
        delete clone.model;
        modelRepaired = true;
      } else {
        const curSize = Array.isArray(clone.size_cm) ? clone.size_cm : [];
        const lw = Number.isFinite(Number(curSize[0])) && Number(curSize[0]) > 0 ? Math.round(Number(curSize[0])) : 400;
        const lh = Number.isFinite(Number(curSize[1])) && Number(curSize[1]) > 0 ? Math.round(Number(curSize[1])) : 200;
        const sizedModels = modelsCatalog.filter((m) => m.size_cm[0] > 0 && m.size_cm[1] > 0);
        const pool = sizedModels.length > 0 ? sizedModels : [...modelsCatalog];
        const sortedPool = [...pool].sort((a, b) => {
          const da = Math.abs(a.size_cm[1] - lh) * 2 + Math.abs(a.size_cm[0] - lw);
          const db = Math.abs(b.size_cm[1] - lh) * 2 + Math.abs(b.size_cm[0] - lw);
          if (da !== db) return da - db;
          return ordinalCompare(a.id, b.id);
        });
        const best = sortedPool[0];
        if (best) {
          clone.model = best.id;
          modelRepaired = true;
          if (
            best.size_cm[0] > 0 &&
            best.size_cm[1] > 0 &&
            (Number(curSize[0]) !== best.size_cm[0] || Number(curSize[1]) !== best.size_cm[1])
          ) {
            clone.size_cm = [best.size_cm[0], best.size_cm[1]];
            modelSizeSnapped = true;
          }
        }
      }
    } else if (matched.size_cm[0] > 0 && matched.size_cm[1] > 0) {
      const curSize = Array.isArray(clone.size_cm) ? clone.size_cm : [];
      const lw = Number.isFinite(Number(curSize[0])) ? Math.round(Number(curSize[0])) : 0;
      const lh = Number.isFinite(Number(curSize[1])) ? Math.round(Number(curSize[1])) : 0;
      const mw = matched.size_cm[0];
      const mh = matched.size_cm[1];
      const heightRefused = lw > 0 && lh > 0 && Math.abs(mh - lh) * 50 > lh;
      const widthRefused = lw > 0 && lh > 0 && (mw * 2 < lw || mw > lw * 2);
      if (heightRefused || widthRefused) {
        clone.size_cm = [mw, mh];
        modelSizeSnapped = true;
      }
    }
  }

  // Stage 2: Paper-doll centering & semantic symmetry
  const doll = asRecord(clone.doll);
  if (Array.isArray(doll.rows) && doll.rows.length > 0) {
    let rows = doll.rows.map((r) => String(r ?? ""));
    const height = rows.length;
    const width = Math.max(0, ...rows.map((r) => r.length));
    if (width > 0 && height > 0) {
      const g = analyzeGrid(rows, width, height);
      if (g.opaqueCount > 0 && (Math.abs(g.offsetX) >= 2 || Math.abs(g.offsetY) >= 2)) {
        const centered = centerGridRows(rows, width, height, true);
        if (centered.shifted) {
          rows = centered.rows;
          doll.rows = rows;
          clone.doll = doll;
          dollCentered = true;
        }
      }
      const gAfterCenter = analyzeGrid(rows, width, height);
      if (gAfterCenter.opaqueCount > 0 && gAfterCenter.symmetryPct < 75) {
        const mirrored = mirrorRawDollRows(rows, width, height, doll.legend);
        if (mirrored.changed) {
          rows = mirrored.rows;
          doll.rows = rows;
          clone.doll = doll;
          dollMirrored = true;
        }
      }
    }
  }

  // Stages 3..7: Sprite sheet repairs
  const sprites = asRecord(clone.sprites);
  const sSize = Array.isArray(sprites.size) ? sprites.size : null;
  const sW = sSize && sSize.length >= 2 && Number.isFinite(Number(sSize[0])) ? Math.floor(Number(sSize[0])) : 0;
  const sH = sSize && sSize.length >= 2 && Number.isFinite(Number(sSize[1])) ? Math.floor(Number(sSize[1])) : 0;

  if (sW > 0 && sH > 0) {
    const paletteObj: Record<string, unknown> =
      sprites.palette && typeof sprites.palette === "object" && !Array.isArray(sprites.palette)
        ? (sprites.palette as Record<string, unknown>)
        : {};
    sprites.palette = paletteObj;
    const facingsObj: Record<string, unknown> =
      sprites.facings && typeof sprites.facings === "object" && !Array.isArray(sprites.facings)
        ? (sprites.facings as Record<string, unknown>)
        : {};
    sprites.facings = facingsObj;

    // Stage 3: Register unknown opaque glyphs across all sprite frames
    const unknownGlyphs = new Set<string>();
    const scanFrameForUnknown = (rawRows: unknown): void => {
      if (!Array.isArray(rawRows)) return;
      for (let y = 0; y < sH; y++) {
        const row = String(rawRows[y] ?? "");
        for (let x = 0; x < sW; x++) {
          const ch = row[x] ?? ".";
          if (!isOpaque(ch)) continue;
          const existingMat = paletteObj[ch];
          if (typeof existingMat !== "string" || !KNOWN_SPRITE_MATERIAL_SET.has(existingMat)) {
            unknownGlyphs.add(ch);
          }
        }
      }
    };
    for (const facing of ALL_FACINGS) {
      const fm = asRecord(facingsObj[facing]);
      if (Object.keys(fm).length === 0) continue;
      scanFrameForUnknown(fm.still);
      if (Array.isArray(fm.moving)) {
        for (const mf of fm.moving) scanFrameForUnknown(mf);
      }
      scanFrameForUnknown(fm.wreck);
    }
    if (Array.isArray(sprites.wreck)) {
      for (const wf of sprites.wreck) scanFrameForUnknown(wf);
    }
    for (const g of [...unknownGlyphs].sort(ordinalCompare)) {
      paletteObj[g] = DEFAULT_GLYPH_MATERIAL[g] ?? "steel";
      unknownGlyphsRegistered++;
    }

    // Stage 4: Repair empty sprite frames & seed missing required facings
    const isNonEmptyFacing = (fName: SpriteFacing): boolean => {
      const fm = facingsObj[fName];
      if (!fm || typeof fm !== "object" || Array.isArray(fm)) return false;
      const still = (fm as Record<string, unknown>).still;
      if (!Array.isArray(still)) return false;
      return analyzeGrid(still.map((r) => String(r ?? "")), sW, sH).opaqueCount > 0;
    };

    const cloneFacingContent = (
      srcFacing: SpriteFacing,
      mirror: boolean,
    ): { still: string[]; moving: string[][]; muzzles?: Record<string, [number, number]> } => {
      const src = asRecord(facingsObj[srcFacing]);
      const srcStill = Array.isArray(src.still) ? src.still.map((r) => String(r ?? "")) : [];
      const still = mirror
        ? mirrorSpriteRowsHorizontally(srcStill, sW, sH)
        : padOrCropGridRows(srcStill, sW, sH);
      const moving: string[][] = Array.isArray(src.moving)
        ? src.moving
            .filter((frame): frame is unknown[] => Array.isArray(frame))
            .map((frame) => {
              const r = frame.map((row) => String(row ?? ""));
              return mirror ? mirrorSpriteRowsHorizontally(r, sW, sH) : padOrCropGridRows(r, sW, sH);
            })
        : [];
      let muzzles: Record<string, [number, number]> | undefined;
      if (src.muzzles && typeof src.muzzles === "object" && !Array.isArray(src.muzzles)) {
        const mOut: Record<string, [number, number]> = {};
        for (const [mKey, rawCoord] of Object.entries(asRecord(src.muzzles))) {
          if (Array.isArray(rawCoord) && rawCoord.length >= 2) {
            const bx = Number.isFinite(Number(rawCoord[0])) ? Math.floor(Number(rawCoord[0])) : 0;
            const by = Number.isFinite(Number(rawCoord[1])) ? Math.floor(Number(rawCoord[1])) : 0;
            const mx = mirror ? Math.max(0, Math.min(sW - 1, sW - 1 - bx)) : Math.max(0, Math.min(sW - 1, bx));
            const my = Math.max(0, Math.min(sH - 1, by));
            mOut[mKey] = [mx, my];
          }
        }
        if (Object.keys(mOut).length > 0) muzzles = mOut;
      }
      return { still, moving, muzzles };
    };

    const findSourceFacing = (target: SpriteFacing): { src: SpriteFacing; mirror: boolean } | null => {
      const opp = oppositeHorizontalSpriteFacing(target);
      if (opp && isNonEmptyFacing(opp)) return { src: opp, mirror: true };
      if (target !== "front" && isNonEmptyFacing("front")) return { src: "front", mirror: false };
      for (const cand of ALL_FACINGS) {
        if (cand !== target && isNonEmptyFacing(cand)) return { src: cand, mirror: false };
      }
      return null;
    };

    // 4a: Repair authored empty facings
    const authoredFacings = ALL_FACINGS.filter(
      (f) => facingsObj[f] && typeof facingsObj[f] === "object" && !Array.isArray(facingsObj[f]),
    );
    for (const facing of authoredFacings) {
      if (isNonEmptyFacing(facing)) continue;
      const fm = asRecord(facingsObj[facing]);
      const source = findSourceFacing(facing);
      if (source) {
        const built = cloneFacingContent(source.src, source.mirror);
        fm.still = built.still;
        if (!Array.isArray(fm.moving) || fm.moving.length === 0) {
          fm.moving = built.moving;
        }
        if (built.muzzles && (!fm.muzzles || Object.keys(asRecord(fm.muzzles)).length === 0)) {
          fm.muzzles = built.muzzles;
        }
      } else {
        const fillGlyph = ensurePaletteGlyph(paletteObj, isTeamSpriteMaterial, "t", "team");
        const darkGlyph = ensurePaletteGlyph(paletteObj, (m) => materialLuminance(m) <= 0.2, "k", "black");
        const anchorY =
          Array.isArray(sprites.anchor) && sprites.anchor.length >= 2 && Number.isFinite(Number(sprites.anchor[1]))
            ? Math.floor(Number(sprites.anchor[1]))
            : sH - 1;
        fm.still = buildMinimalStarterStill(sW, sH, anchorY, fillGlyph, darkGlyph);
        if (!Array.isArray(fm.moving)) fm.moving = [];
      }
      facingsObj[facing] = fm;
      emptyFacingsRepaired++;
    }

    // 4b: Seed missing required facings (front, rear, right) when at least one facing is authored
    if (authoredFacings.length > 0) {
      for (const req of REQUIRED_FACINGS) {
        if (facingsObj[req] && typeof facingsObj[req] === "object" && !Array.isArray(facingsObj[req])) {
          continue;
        }
        const source = findSourceFacing(req);
        if (!source) continue;
        const built = cloneFacingContent(source.src, source.mirror);
        const created: Record<string, unknown> = {
          still: built.still,
          moving: built.moving,
        };
        if (built.muzzles) created.muzzles = built.muzzles;
        facingsObj[req] = created;
        missingFacingsSeeded++;
      }
    }

    // Stage 5: Horizontal auto-centering for off-center sprite facings (|offsetX| >= 2, B-129 grounded)
    let anchorDx: number | null = null;
    for (const facing of ALL_FACINGS) {
      const rawFacing = facingsObj[facing];
      if (!rawFacing || typeof rawFacing !== "object" || Array.isArray(rawFacing)) continue;
      const fm = asRecord(rawFacing);
      if (!Array.isArray(fm.still)) continue;
      const stillRows = fm.still.map((r) => String(r ?? ""));
      const geom = analyzeGrid(stillRows, sW, sH);
      if (geom.opaqueCount === 0 || Math.abs(geom.offsetX) < 2) continue;

      const res = centerGridRows(stillRows, sW, sH, false);
      if (!res.shifted) continue;
      fm.still = res.rows;
      const facingDx = res.dx;
      spriteFramesCentered++;
      if (facing === "front" || anchorDx === null) {
        anchorDx = facingDx;
      }
      if (fm.muzzles && typeof fm.muzzles === "object" && !Array.isArray(fm.muzzles)) {
        const muzzles = asRecord(fm.muzzles);
        for (const [mKey, rawCoord] of Object.entries(muzzles)) {
          if (Array.isArray(rawCoord) && rawCoord.length >= 2) {
            const baseX = Number(rawCoord[0]);
            const baseY = Number(rawCoord[1]);
            const mx = Math.max(0, Math.min(sW - 1, (Number.isFinite(baseX) ? Math.floor(baseX) : 0) + facingDx));
            const my = Math.max(0, Math.min(sH - 1, Number.isFinite(baseY) ? Math.floor(baseY) : 0));
            muzzles[mKey] = [mx, my];
          }
        }
        fm.muzzles = muzzles;
      }
      if (Array.isArray(fm.moving)) {
        fm.moving = fm.moving.map((frame) => {
          if (!Array.isArray(frame)) return frame;
          const shifted = shiftGridRows(frame.map((r) => String(r ?? "")), sW, sH, facingDx, 0);
          return shifted.shifted ? shifted.rows : frame;
        });
      }
      if (Array.isArray(fm.wreck)) {
        const shifted = shiftGridRows(fm.wreck.map((r) => String(r ?? "")), sW, sH, facingDx, 0);
        if (shifted.shifted) fm.wreck = shifted.rows;
      }
      facingsObj[facing] = fm;
    }
    if (anchorDx !== null && anchorDx !== 0) {
      if (Array.isArray(sprites.wreck)) {
        sprites.wreck = sprites.wreck.map((frame) => {
          if (!Array.isArray(frame)) return frame;
          const shifted = shiftGridRows(frame.map((r) => String(r ?? "")), sW, sH, anchorDx!, 0);
          return shifted.shifted ? shifted.rows : frame;
        });
      }
      if (Array.isArray(sprites.anchor) && sprites.anchor.length >= 2) {
        const baseAx = Number(sprites.anchor[0]);
        const baseAy = Number(sprites.anchor[1]);
        const nextAx = Math.max(0, Math.min(sW - 1, (Number.isFinite(baseAx) ? Math.floor(baseAx) : 0) + anchorDx));
        const nextAy = Math.max(0, Math.min(sH - 1, Number.isFinite(baseAy) ? Math.floor(baseAy) : 0));
        if (nextAx !== baseAx) {
          sprites.anchor = [nextAx, nextAy];
        }
      }
    }

    clone.sprites = sprites;

    // Stage 6: Team-livery visibility floor (LOW_TEAM_LIVERY_SHARE)
    const auditBeforeTeam = auditLookSilhouette(clone as unknown as JsonValue, modelsCatalog);
    if (auditBeforeTeam.findings.some((f) => f.code === "LOW_TEAM_LIVERY_SHARE")) {
      const teamGlyph = ensurePaletteGlyph(paletteObj, isTeamSpriteMaterial, "t", "team");
      let paintedAny = false;
      for (const facing of ALL_FACINGS) {
        const rawFacing = facingsObj[facing];
        if (!rawFacing || typeof rawFacing !== "object" || Array.isArray(rawFacing)) continue;
        const fm = asRecord(rawFacing);
        if (!Array.isArray(fm.still)) continue;
        const grid = padOrCropGridRows(
          fm.still.map((r) => String(r ?? "")),
          sW,
          sH,
        ).map((r) => [...r]);

        const opaque: Array<[number, number]> = [];
        let curTeam = 0;
        for (let y = 0; y < sH; y++) {
          for (let x = 0; x < sW; x++) {
            const ch = grid[y]![x]!;
            if (!isOpaque(ch)) continue;
            opaque.push([x, y]);
            const mat = typeof paletteObj[ch] === "string" ? (paletteObj[ch] as string) : "";
            if (isTeamSpriteMaterial(mat)) curTeam++;
          }
        }
        if (opaque.length === 0) continue;
        const targetTeam = Math.max(1, Math.floor((opaque.length * 15 + 99) / 100));
        if (curTeam >= targetTeam) continue;

        const interior: Array<[number, number]> = [];
        const border: Array<[number, number]> = [];
        for (const [x, y] of opaque) {
          const ch = grid[y]![x]!;
          const mat = typeof paletteObj[ch] === "string" ? (paletteObj[ch] as string) : "";
          if (isTeamSpriteMaterial(mat)) continue;
          const isEdge =
            x === 0 ||
            x === sW - 1 ||
            y === 0 ||
            y === sH - 1 ||
            !isOpaque(grid[y - 1]![x]!) ||
            !isOpaque(grid[y + 1]![x]!) ||
            !isOpaque(grid[y]![x - 1]!) ||
            !isOpaque(grid[y]![x + 1]!);
          if (isEdge) border.push([x, y]);
          else interior.push([x, y]);
        }
        const candidates = [...interior, ...border];
        let modifiedFrame = false;
        for (const [x, y] of candidates) {
          if (curTeam >= targetTeam) break;
          grid[y]![x] = teamGlyph;
          curTeam++;
          modifiedFrame = true;
          paintedAny = true;
        }
        if (modifiedFrame) {
          fm.still = grid.map((r) => r.join(""));
          facingsObj[facing] = fm;
        }
      }
      if (paintedAny) teamLiveryBoosted = true;
    }

    // Stage 7: Palette luminance contrast (LOW_PALETTE_CONTRAST)
    const auditBeforeContrast = auditLookSilhouette(clone as unknown as JsonValue, modelsCatalog);
    if (auditBeforeContrast.findings.some((f) => f.code === "LOW_PALETTE_CONTRAST")) {
      let minLum = 1;
      let maxLum = 0;
      for (const facing of ALL_FACINGS) {
        const rawFacing = facingsObj[facing];
        if (!rawFacing || typeof rawFacing !== "object" || Array.isArray(rawFacing)) continue;
        const fm = asRecord(rawFacing);
        if (!Array.isArray(fm.still)) continue;
        for (let y = 0; y < sH; y++) {
          const row = String(fm.still[y] ?? "");
          for (let x = 0; x < sW; x++) {
            const ch = row[x] ?? ".";
            if (!isOpaque(ch)) continue;
            const mat = typeof paletteObj[ch] === "string" ? (paletteObj[ch] as string) : "";
            if (!KNOWN_SPRITE_MATERIAL_SET.has(mat)) continue;
            const lum = materialLuminance(mat);
            if (lum < minLum) minLum = lum;
            if (lum > maxLum) maxLum = lum;
          }
        }
      }
      const needDark = minLum > 0.2;
      const needBright = maxLum < 0.72;
      const darkGlyph = needDark
        ? ensurePaletteGlyph(paletteObj, (m) => materialLuminance(m) <= 0.2, "k", "black")
        : null;
      const brightGlyph = needBright
        ? ensurePaletteGlyph(paletteObj, (m) => materialLuminance(m) >= 0.72, "p", "pale")
        : null;

      let paintedContrast = false;
      for (const facing of ALL_FACINGS) {
        const rawFacing = facingsObj[facing];
        if (!rawFacing || typeof rawFacing !== "object" || Array.isArray(rawFacing)) continue;
        const fm = asRecord(rawFacing);
        if (!Array.isArray(fm.still)) continue;
        const grid = padOrCropGridRows(
          fm.still.map((r) => String(r ?? "")),
          sW,
          sH,
        ).map((r) => [...r]);

        const opaque: Array<[number, number]> = [];
        let frameTeamCount = 0;
        for (let y = 0; y < sH; y++) {
          for (let x = 0; x < sW; x++) {
            const ch = grid[y]![x]!;
            if (!isOpaque(ch)) continue;
            opaque.push([x, y]);
            const mat = typeof paletteObj[ch] === "string" ? (paletteObj[ch] as string) : "";
            if (isTeamSpriteMaterial(mat)) frameTeamCount++;
          }
        }
        if (opaque.length < 2) continue;
        const minTeamNeeded = Math.max(1, Math.floor((opaque.length * 8 + 99) / 100));
        let darkIndex = -1;
        let modifiedFrame = false;

        if (darkGlyph) {
          for (let i = opaque.length - 1; i >= 0; i--) {
            const [x, y] = opaque[i]!;
            const ch = grid[y]![x]!;
            const mat = typeof paletteObj[ch] === "string" ? (paletteObj[ch] as string) : "";
            if (materialLuminance(mat) <= 0.2) {
              darkIndex = i;
              break;
            }
            const isTeam = isTeamSpriteMaterial(mat);
            if (!isTeam || frameTeamCount > minTeamNeeded) {
              grid[y]![x] = darkGlyph;
              if (isTeam) frameTeamCount--;
              darkIndex = i;
              modifiedFrame = true;
              paintedContrast = true;
              break;
            }
          }
        }

        if (brightGlyph) {
          let placedBright = false;
          for (let i = 0; i < opaque.length; i++) {
            if (i === darkIndex) continue;
            const [x, y] = opaque[i]!;
            const ch = grid[y]![x]!;
            const mat = typeof paletteObj[ch] === "string" ? (paletteObj[ch] as string) : "";
            if (materialLuminance(mat) >= 0.72) {
              placedBright = true;
              break;
            }
            const isTeam = isTeamSpriteMaterial(mat);
            if (!isTeam || frameTeamCount > minTeamNeeded) {
              grid[y]![x] = brightGlyph;
              if (isTeam) frameTeamCount--;
              modifiedFrame = true;
              paintedContrast = true;
              placedBright = true;
              break;
            }
          }
          if (!placedBright) {
            const teamBrightGlyph = ensurePaletteGlyph(
              paletteObj,
              (m) => isTeamSpriteMaterial(m) && materialLuminance(m) >= 0.72,
              "l",
              "team-light",
            );
            for (let i = 0; i < opaque.length; i++) {
              if (i === darkIndex) continue;
              const [x, y] = opaque[i]!;
              grid[y]![x] = teamBrightGlyph;
              modifiedFrame = true;
              paintedContrast = true;
              break;
            }
          }
        }

        if (modifiedFrame) {
          fm.still = grid.map((r) => r.join(""));
          facingsObj[facing] = fm;
        }
      }
      if (paintedContrast) contrastEnhanced = true;
    }

    clone.sprites = sprites;
  }

  const totalFixes =
    (modelRepaired ? 1 : 0) +
    (modelSizeSnapped ? 1 : 0) +
    (dollCentered ? 1 : 0) +
    (dollMirrored ? 1 : 0) +
    unknownGlyphsRegistered +
    emptyFacingsRepaired +
    missingFacingsSeeded +
    spriteFramesCentered +
    (teamLiveryBoosted ? 1 : 0) +
    (contrastEnhanced ? 1 : 0);

  if (totalFixes === 0) {
    return {
      doc,
      changed: false,
      totalFixes: 0,
      modelRepaired: false,
      modelSizeSnapped: false,
      dollCentered: false,
      dollMirrored: false,
      unknownGlyphsRegistered: 0,
      emptyFacingsRepaired: 0,
      missingFacingsSeeded: 0,
      spriteFramesCentered: 0,
      teamLiveryBoosted: false,
      contrastEnhanced: false,
      beforeScore,
      afterScore: beforeScore,
      summary: "Look visual quality is already clean (0 fixes needed).",
    };
  }

  const nextDoc = clone as unknown as JsonValue;
  const afterReport = analyzeLookVisualReadiness(nextDoc, modelsCatalog);
  const parts: string[] = [];
  if (modelRepaired) parts.push("repaired baked model");
  if (modelSizeSnapped) parts.push("snapped size_cm");
  if (dollCentered) parts.push("centered paper-doll");
  if (dollMirrored) parts.push("mirrored doll symmetry");
  if (unknownGlyphsRegistered > 0) parts.push(`registered ${unknownGlyphsRegistered} glyph(s)`);
  if (emptyFacingsRepaired > 0) parts.push(`filled ${emptyFacingsRepaired} empty facing(s)`);
  if (missingFacingsSeeded > 0) parts.push(`seeded ${missingFacingsSeeded} required facing(s)`);
  if (spriteFramesCentered > 0) parts.push(`centered ${spriteFramesCentered} sprite facing(s)`);
  if (teamLiveryBoosted) parts.push("boosted team livery");
  if (contrastEnhanced) parts.push("enhanced contrast");

  return {
    doc: nextDoc,
    changed: true,
    totalFixes,
    modelRepaired,
    modelSizeSnapped,
    dollCentered,
    dollMirrored,
    unknownGlyphsRegistered,
    emptyFacingsRepaired,
    missingFacingsSeeded,
    spriteFramesCentered,
    teamLiveryBoosted,
    contrastEnhanced,
    beforeScore,
    afterScore: afterReport.readinessScore,
    summary: `Healed look visuals (${parts.join(", ")}): ${beforeScore}% -> ${afterReport.readinessScore}% (Grade ${afterReport.grade}).`,
  };
}
