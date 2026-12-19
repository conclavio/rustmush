// Pure DOM-free Unit Look Paper-Doll & Sprite Sheet Silhouette, Palette Contrast,
// Team-Livery Readability, and Frame Auto-Center Auditor (Content Studio PR 49).
import type { JsonValue } from "../proto";
import type { ModelCatalogEntry } from "./store";
import {
  ALL_FACINGS,
  parseSpriteSheet,
  resolveMaterialColor,
  type SpriteFacing,
  type SpriteMaterial,
} from "./sprite-sheet-editor";
import { parseUnitLook } from "./look-editor";

export type LookSilhouetteFindingCode =
  | "OFF_CENTER_DOLL"
  | "LOW_DOLL_SYMMETRY"
  | "EMPTY_SPRITE_FRAME"
  | "OFF_CENTER_SPRITE"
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

function centerGridRows(rows: readonly string[], width: number, height: number): {
  rows: string[];
  shifted: boolean;
} {
  const geom = analyzeGrid(rows, width, height);
  if (geom.opaqueCount === 0) {
    return { rows: [...rows], shifted: false };
  }
  const dx = -geom.offsetX;
  const dy = -geom.offsetY;
  if (dx === 0 && dy === 0) {
    return { rows: [...rows], shifted: false };
  }
  // Ensure shift does not clip any opaque pixel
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

  // Model binding & size parity
  if (look?.model && modelsCatalog.length > 0) {
    const matched = modelsCatalog.find((m) => m.id === look.model);
    if (!matched) {
      findings.push({
        code: "UNKNOWN_BAKED_MODEL",
        severity: "error",
        message: `Assigned baked model "${look.model}" is not in the compiled model catalog.`,
      });
    } else if (matched.size_cm[0] > 0 && matched.size_cm[1] > 0) {
      const wDrift = Math.abs(look.sizeWidthCm - matched.size_cm[0]) / matched.size_cm[0];
      const hDrift = Math.abs(look.sizeHeightCm - matched.size_cm[1]) / matched.size_cm[1];
      if (wDrift > 0.25 || hDrift > 0.25) {
        findings.push({
          code: "MODEL_SIZE_MISMATCH",
          severity: "warn",
          message: `Look dimensions (${look.sizeWidthCm}×${look.sizeHeightCm} cm) differ >25% from baked model (${matched.size_cm[0]}×${matched.size_cm[1]} cm).`,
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
          }
        }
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
      } else if (Math.abs(g.offsetX) >= 2 || Math.abs(g.offsetY) >= 2) {
        findings.push({
          code: "OFF_CENTER_SPRITE",
          severity: "warn",
          message: `Sprite facing "${facing}" is off-center by (${g.offsetX}, ${g.offsetY}) px.`,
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
  const sW = sSize && sSize.length >= 2 ? Number(sSize[0]) : 0;
  const sH = sSize && sSize.length >= 2 ? Number(sSize[1]) : 0;

  if (sW > 0 && sH > 0) {
    const facings = asRecord(sprites.facings);
    for (const rawFacing of Object.values(facings)) {
      const f = asRecord(rawFacing);
      if (Array.isArray(f.still)) {
        const res = centerGridRows(
          f.still.map((r) => String(r ?? "")),
          sW,
          sH,
        );
        if (res.shifted) {
          f.still = res.rows;
          fixedCount++;
        }
      }
      if (Array.isArray(f.moving)) {
        f.moving = f.moving.map((frame) => {
          if (!Array.isArray(frame)) return frame;
          const res = centerGridRows(
            frame.map((r) => String(r ?? "")),
            sW,
            sH,
          );
          if (res.shifted) fixedCount++;
          return res.shifted ? res.rows : frame;
        });
      }
      if (Array.isArray(f.wreck)) {
        const res = centerGridRows(
          f.wreck.map((r) => String(r ?? "")),
          sW,
          sH,
        );
        if (res.shifted) {
          f.wreck = res.rows;
          fixedCount++;
        }
      }
    }
    sprites.facings = facings;
    clone.sprites = sprites;
  }

  return { doc: clone as unknown as JsonValue, fixedCount };
}
