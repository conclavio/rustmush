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

const KNOWN_SPRITE_MATERIAL_SET = new Set<string>(SPRITE_MATERIALS);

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
    nextPriorityAction = `Look at ${autoFixableCount} visual/silhouette defect(s)`;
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

