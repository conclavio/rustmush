// DOM-free Unit Look, Damage Paper-Doll Grid Painter, and Baked Model Studio
// model (mirrors `crates/mush-pixel/src/look.rs` invariants).
import type { JsonValue } from "../proto";
import type { LookCheck } from "../pixel/wasm";
import type { CatalogData, ModelCatalogEntry, UnitCatalogEntry } from "./store";

export const DOLL_MAX_W = 24;
export const DOLL_MAX_H = 16;
export const MAX_SIZE_CM = 100_000;

export type DollViewKind = "top" | "upright";

export interface DollLegendEntry {
  glyph: string;
  section: string;
  facet: string | null;
}

export interface DollModel {
  view: DollViewKind;
  width: number;
  height: number;
  rows: string[];
  legend: DollLegendEntry[];
}

export interface UnitLookModel {
  units: string[];
  label: string;
  short: string;
  model: string;
  sizeWidthCm: number;
  sizeHeightCm: number;
  weapons: Record<string, string>;
  doll: DollModel | null;
  hasSprites: boolean;
}

export interface LookValidationIssue {
  severity: "error" | "warning";
  message: string;
}

export interface UnitLookCoverageRow {
  unitId: string;
  label: string;
  unitClass: string;
  isShip: boolean;
  coveredByLookId: string | null;
}

const SECTION_SWATCHES: string[] = [
  "#58a6ff",
  "#3fb950",
  "#d29922",
  "#bc8cff",
  "#f778ba",
  "#39c5cf",
  "#ffa657",
  "#79c0ff",
  "#56d364",
  "#e3b341",
];

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

/** Parse a `crates/mush-pixel/looks/*.json` document into a structured look model. */
export function parseUnitLook(doc: JsonValue | null): UnitLookModel | null {
  if (!isRecord(doc)) return null;
  if (!Array.isArray(doc.units) && typeof doc.label !== "string") return null;

  const units = Array.isArray(doc.units)
    ? doc.units.filter((u): u is string => typeof u === "string")
    : [];
  const label = typeof doc.label === "string" ? doc.label : "";
  const short = typeof doc.short === "string" ? doc.short : "";
  const model = typeof doc.model === "string" ? doc.model : "";
  const sizeArr = Array.isArray(doc.size_cm) ? doc.size_cm : [400, 200];
  const sizeWidthCm =
    typeof sizeArr[0] === "number" && Number.isFinite(sizeArr[0]) ? Math.round(sizeArr[0]) : 400;
  const sizeHeightCm =
    typeof sizeArr[1] === "number" && Number.isFinite(sizeArr[1]) ? Math.round(sizeArr[1]) : 200;

  const weapons: Record<string, string> = {};
  if (isRecord(doc.weapons)) {
    for (const [k, v] of Object.entries(doc.weapons)) {
      if (typeof v === "string") weapons[k] = v;
    }
  }

  let doll: DollModel | null = null;
  if (isRecord(doc.doll)) {
    const view: DollViewKind = doc.doll.view === "upright" ? "upright" : "top";
    const rows = Array.isArray(doc.doll.rows)
      ? doc.doll.rows.filter((r): r is string => typeof r === "string")
      : [];
    const height = rows.length;
    const width = rows[0]?.length ?? 0;
    const legend: DollLegendEntry[] = [];
    if (isRecord(doc.doll.legend)) {
      for (const [glyph, entry] of Object.entries(doc.doll.legend)) {
        if (!isRecord(entry)) continue;
        legend.push({
          glyph,
          section: typeof entry.section === "string" ? entry.section : "",
          facet: typeof entry.facet === "string" ? entry.facet : null,
        });
      }
    }
    doll = { view, width, height, rows, legend };
  }

  return {
    units,
    label,
    short,
    model,
    sizeWidthCm,
    sizeHeightCm,
    weapons,
    doll,
    hasSprites: isRecord(doc.sprites),
  };
}

/** Write a structured look model into the document it was read from. A field that the model does not know stays. */
export function applyUnitLookToDoc(
  originalDoc: JsonValue | null,
  next: UnitLookModel,
): JsonValue {
  const out = (isRecord(originalDoc) ? JSON.parse(JSON.stringify(originalDoc)) : {}) as Record<
    string,
    JsonValue
  >;
  const oldDoll = isRecord(out.doll) ? (out.doll as Record<string, JsonValue>) : {};
  const oldLegend = isRecord(oldDoll.legend) ? (oldDoll.legend as Record<string, JsonValue>) : {};
  out.units = [...next.units];
  out.label = next.label;
  out.short = next.short;
  if (next.model.trim().length > 0) {
    out.model = next.model.trim();
  } else {
    delete out.model;
  }
  const safeW = Number.isFinite(next.sizeWidthCm) ? Math.round(next.sizeWidthCm) : 400;
  const safeH = Number.isFinite(next.sizeHeightCm) ? Math.round(next.sizeHeightCm) : 200;
  out.size_cm = [
    Math.max(1, Math.min(MAX_SIZE_CM, safeW)),
    Math.max(1, Math.min(MAX_SIZE_CM, safeH)),
  ];
  const weaponEntries = Object.entries(next.weapons).filter(
    ([k, v]) => k.trim().length > 0 && v.trim().length > 0,
  );
  if (weaponEntries.length > 0) {
    const wObj: Record<string, JsonValue> = {};
    for (const [k, v] of weaponEntries) {
      wObj[k.trim()] = v.trim();
    }
    out.weapons = wObj;
  } else {
    delete out.weapons;
  }
  if (next.doll) {
    const legendObj: Record<string, JsonValue> = {};
    for (const item of next.doll.legend) {
      if (item.glyph.length !== 1 || item.glyph === "." || item.glyph === " ") continue;
      const old = oldLegend[item.glyph];
      const entry: Record<string, JsonValue> = {
        ...(isRecord(old) ? (old as Record<string, JsonValue>) : {}),
        section: item.section,
      };
      if (item.facet && item.facet.trim().length > 0) {
        entry.facet = item.facet.trim();
      } else {
        delete entry.facet;
      }
      legendObj[item.glyph] = entry;
    }
    out.doll = {
      ...oldDoll,
      view: next.doll.view,
      rows: [...next.doll.rows],
      legend: legendObj,
    };
  } else {
    delete out.doll;
  }
  return out;
}

/**
 * What the picture module says of a look beside the units it draws: the rules that a repository test holds
 * every shipped look to (`check_look` in crates/mush-pixel/src/design.rs). `check` judges one unit at a
 * time, so a fault that does not name the unit counts only when the look has it with every one of them.
 */
export function checkLookAgainstUnits(
  look: JsonValue | null,
  catalogUnits: ReadonlyArray<UnitCatalogEntry>,
  check: (look: unknown, rules: unknown) => LookCheck,
): LookCheck {
  const bound = isRecord(look) && Array.isArray(look.units) ? look.units : [];
  const found = bound.flatMap((id) => {
    const unit = catalogUnits.find((u) => u.unit_id === id);
    // Without its sections a row cannot be judged: the audit names a unit that the catalog lacks.
    if (!unit?.sections) return [];
    const rules = {
      sections: unit.sections.map((s) => ({
        id: s,
        facets: (unit.section_facets?.[s] ?? []).map((facet) => ({ id: facet })),
      })),
      components: (unit.weapon_slots ?? []).map((slot) => ({ id: slot, role: { kind: "weapon" } })),
    };
    return [{ unitId: unit.unit_id, ...check({ ...(look as object), units: [unit.unit_id] }, rules) }];
  });
  const refusals = found.flatMap((one) =>
    one.refusals.filter(
      (line) => line.startsWith(one.unitId) || found.every((other) => other.refusals.includes(line)),
    ),
  );
  return {
    refusals: [...new Set(refusals)],
    notes: [...new Set(found.flatMap((one) => one.notes))],
  };
}

/** Paint a single pixel cell in the paper-doll grid, optionally mirroring horizontally. */
export function paintDollCell(
  doll: DollModel,
  x: number,
  y: number,
  glyph: string,
  mirrorHorizontal = false,
): DollModel {
  if (y < 0 || y >= doll.rows.length || x < 0 || x >= doll.width) return doll;
  const brush = glyph.length === 1 ? glyph : ".";
  const rows = [...doll.rows];
  const rowChars = [...(rows[y] ?? "")];
  while (rowChars.length < doll.width) rowChars.push(".");
  rowChars[x] = brush;
  if (mirrorHorizontal) {
    const mx = doll.width - 1 - x;
    if (mx >= 0 && mx < rowChars.length) {
      rowChars[mx] = brush;
    }
  }
  rows[y] = rowChars.join("");
  return { ...doll, rows };
}

/** Sample the glyph at `(x, y)` in the paper-doll grid (`'.'` if out of bounds). */
export function sampleDollGlyph(doll: DollModel, x: number, y: number): string {
  if (y < 0 || y >= doll.rows.length || x < 0 || x >= doll.width) return ".";
  const row = doll.rows[y] ?? "";
  return x < row.length ? row[x]! : ".";
}

/** 4-connected BFS flood fill on a paper-doll grid, optionally filling the horizontally mirrored seed. */
export function floodFillDoll(
  doll: DollModel,
  x: number,
  y: number,
  glyph: string,
  mirrorHorizontal = false,
): DollModel {
  const w = doll.width;
  const h = doll.rows.length;
  if (w <= 0 || h <= 0 || x < 0 || x >= w || y < 0 || y >= h) return doll;
  const brush = glyph.length === 1 ? glyph : ".";
  const grid = doll.rows.map((r) => {
    const chars = [...r.slice(0, w)];
    while (chars.length < w) chars.push(".");
    return chars;
  });
  const targetGlyph = grid[y]![x]!;
  if (targetGlyph === brush) return doll;

  const fillFrom = (sx: number, sy: number) => {
    if (sx < 0 || sx >= w || sy < 0 || sy >= h) return;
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
        if (nx >= 0 && nx < w && ny >= 0 && ny < h && grid[ny]![nx] === targetGlyph) {
          grid[ny]![nx] = brush;
          queue.push([nx, ny]);
        }
      }
    }
  };

  fillFrom(x, y);
  if (mirrorHorizontal) {
    fillFrom(w - 1 - x, y);
  }
  return { ...doll, rows: grid.map((r) => r.join("")) };
}

/** Shift all drawn cells in a paper-doll grid by `(dx, dy)`, filling vacated cells with `.`. */
export function shiftDollGrid(doll: DollModel, dx: number, dy: number): DollModel {
  const w = doll.width;
  const h = doll.rows.length;
  if (w <= 0 || h <= 0) return doll;
  const sdx = Number.isFinite(dx) ? Math.trunc(dx) : 0;
  const sdy = Number.isFinite(dy) ? Math.trunc(dy) : 0;
  if (sdx === 0 && sdy === 0) return doll;
  const nextRows: string[] = [];
  for (let y = 0; y < h; y++) {
    const sy = y - sdy;
    const srcRow = sy >= 0 && sy < h ? (doll.rows[sy] ?? "") : "";
    let out = "";
    for (let x = 0; x < w; x++) {
      const sx = x - sdx;
      out += sx >= 0 && sx < w && sx < srcRow.length ? srcRow[sx]! : ".";
    }
    nextRows.push(out);
  }
  return { ...doll, rows: nextRows };
}

/** Flip all rows in a paper-doll grid horizontally. */
export function flipDollHorizontal(doll: DollModel): DollModel {
  const w = doll.width;
  if (w <= 0 || doll.rows.length === 0) return doll;
  const nextRows = doll.rows.map((r) => {
    const padded = r.length >= w ? r.slice(0, w) : r + ".".repeat(w - r.length);
    return [...padded].reverse().join("");
  });
  return { ...doll, rows: nextRows };
}

/** Resize the paper-doll grid cleanly within `1..=24` x `1..=16`, padding with `.` or cropping. */
export function resizeDollGrid(doll: DollModel, nextW: number, nextH: number): DollModel {
  const safeW = Number.isFinite(nextW) ? Math.round(nextW) : Math.max(1, doll.width);
  const safeH = Number.isFinite(nextH) ? Math.round(nextH) : Math.max(1, doll.height);
  const w = Math.max(1, Math.min(DOLL_MAX_W, safeW));
  const h = Math.max(1, Math.min(DOLL_MAX_H, safeH));
  const rows: string[] = [];
  for (let y = 0; y < h; y++) {
    const existing = doll.rows[y] ?? "";
    if (existing.length >= w) {
      rows.push(existing.slice(0, w));
    } else {
      rows.push(existing + ".".repeat(w - existing.length));
    }
  }
  return { ...doll, width: w, height: h, rows };
}

/** Remove legend entries not currently drawn in `rows` (so `Look::parse` succeeds). */
export function pruneUnusedLegend(doll: DollModel): DollModel {
  const drawn = new Set<string>();
  for (const row of doll.rows) {
    for (const ch of row) {
      if (ch !== "." && ch !== " ") drawn.add(ch);
    }
  }
  return {
    ...doll,
    legend: doll.legend.filter((e) => drawn.has(e.glyph)),
  };
}

/** Generate a clean starter paper-doll template (`top` armored chassis or `upright` walker). */
export function buildStarterDoll(kind: DollViewKind): DollModel {
  if (kind === "upright") {
    const rows = [
      "....HHHH....",
      "....HHHH....",
      ".LL.TTTT.RR.",
      ".LL.TTTT.RR.",
      ".LL.TTTT.RR.",
      ".LL.CCCC.RR.",
      "....CCCC....",
      "...ll..rr...",
      "...ll..rr...",
      "...ll..rr...",
      "..lll..rrr..",
    ];
    return {
      view: "upright",
      width: 12,
      height: rows.length,
      rows,
      legend: [
        { glyph: "H", section: "head", facet: null },
        { glyph: "T", section: "torso", facet: "front" },
        { glyph: "C", section: "torso", facet: null },
        { glyph: "L", section: "left_arm", facet: null },
        { glyph: "R", section: "right_arm", facet: null },
        { glyph: "l", section: "left_leg", facet: null },
        { glyph: "r", section: "right_leg", facet: null },
      ],
    };
  }
  const rows = [
    "ll.FFFFFFFF.rr",
    "ll.LHHHHHHR.rr",
    "ll.LHHTTTHR.rr",
    "ll.LHHTTTHR.rr",
    "ll.LHHTTTHR.rr",
    "ll.LHEEEEHR.rr",
    "ll.LHEEEEHR.rr",
    "ll.BBBBBBBB.rr",
  ];
  return {
    view: "top",
    width: 14,
    height: rows.length,
    rows,
    legend: [
      { glyph: "F", section: "hull", facet: "front" },
      { glyph: "B", section: "hull", facet: "rear" },
      { glyph: "L", section: "hull", facet: "left" },
      { glyph: "R", section: "hull", facet: "right" },
      { glyph: "H", section: "hull", facet: null },
      { glyph: "T", section: "turret", facet: null },
      { glyph: "E", section: "engine", facet: null },
      { glyph: "l", section: "left_track", facet: null },
      { glyph: "r", section: "right_track", facet: null },
    ],
  };
}

/** Deterministic swatch color for a legend glyph index (or damage-simulation tint). */
export function dollCellColor(
  legendIndex: number,
  damagePct = 0,
): string {
  if (damagePct > 0) {
    const remain = Math.max(0, 100 - damagePct);
    if (remain <= 0) return "#3a2229";
    if (remain <= 30) return "#f85149";
    if (remain <= 65) return "#d29922";
    return "#3fb950";
  }
  return SECTION_SWATCHES[legendIndex % SECTION_SWATCHES.length] ?? "#58a6ff";
}

/** Count how many grid cells use each legend glyph. */
export function countDollGlyphs(doll: DollModel): Record<string, number> {
  const counts: Record<string, number> = {};
  for (const row of doll.rows) {
    for (const ch of row) {
      if (ch === "." || ch === " ") continue;
      counts[ch] = (counts[ch] ?? 0) + 1;
    }
  }
  return counts;
}

/** Validate a look against `mush_pixel::look::Look::parse` + baked model catalog rules. */
export function validateUnitLook(
  look: UnitLookModel,
  models: ModelCatalogEntry[] = [],
): LookValidationIssue[] {
  const issues: LookValidationIssue[] = [];
  if (look.units.length === 0) {
    issues.push({ severity: "error", message: "Look must target at least one unit id." });
  } else {
    const seenUnits = new Set<string>();
    for (const rawUnit of look.units) {
      const uid = rawUnit.trim();
      if (!uid) {
        issues.push({ severity: "error", message: "Look contains a blank unit id." });
      } else if (seenUnits.has(uid)) {
        issues.push({ severity: "warning", message: `Duplicate unit binding "${uid}".` });
      } else {
        seenUnits.add(uid);
      }
    }
  }
  if (look.label.trim().length === 0) {
    issues.push({ severity: "error", message: "Label cannot be empty." });
  }
  if (look.short.trim().length === 0) {
    issues.push({ severity: "error", message: "Short badge code cannot be empty." });
  }
  if (
    look.sizeWidthCm <= 0 ||
    look.sizeHeightCm <= 0 ||
    look.sizeWidthCm > MAX_SIZE_CM ||
    look.sizeHeightCm > MAX_SIZE_CM
  ) {
    issues.push({
      severity: "error",
      message: `size_cm [${look.sizeWidthCm}, ${look.sizeHeightCm}] must be within 1..=${MAX_SIZE_CM}.`,
    });
  }
  if (look.model.trim().length > 0 && models.length > 0) {
    const matched = models.find((m) => m.id === look.model.trim());
    if (!matched) {
      issues.push({
        severity: "error",
        message: `Baked model "${look.model}" is not in the shipped model catalog.`,
      });
    } else if (
      matched.size_cm[0] > 0 &&
      matched.size_cm[1] > 0 &&
      look.sizeWidthCm > 0 &&
      look.sizeHeightCm > 0
    ) {
      const lw = look.sizeWidthCm;
      const lh = look.sizeHeightCm;
      const mw = matched.size_cm[0];
      const mh = matched.size_cm[1];
      if (Math.abs(mh - lh) * 50 > lh) {
        issues.push({
          severity: "error",
          message: `Look height ${lh} cm exceeds 2% tolerance of model "${matched.id}" height (${mh} cm).`,
        });
      }
      if (mw * 2 < lw || mw > lw * 2) {
        issues.push({
          severity: "error",
          message: `Look width ${lw} cm is outside 0.5x–2x of model "${matched.id}" width (${mw} cm).`,
        });
      }
    }
  } else if (look.model.trim().length === 0 && !look.hasSprites) {
    issues.push({
      severity: "warning",
      message: "Look has neither a baked model nor hand-drawn sprites.",
    });
  }

  if (look.doll) {
    const { rows, width, height, legend } = look.doll;
    if (height === 0 || width === 0 || width > DOLL_MAX_W || height > DOLL_MAX_H) {
      issues.push({
        severity: "error",
        message: `Doll grid ${width}x${height} must be within 1..=${DOLL_MAX_W} x 1..=${DOLL_MAX_H}.`,
      });
    }
    const legendGlyphs = new Set<string>();
    for (const item of legend) {
      if (item.glyph.length !== 1 || item.glyph === "." || item.glyph === " ") {
        issues.push({
          severity: "error",
          message: `Legend key "${item.glyph}" must be a single non-empty character.`,
        });
      }
      if (item.section.trim().length === 0) {
        issues.push({
          severity: "error",
          message: `Legend "${item.glyph}" must specify a section name.`,
        });
      }
      if (legendGlyphs.has(item.glyph)) {
        issues.push({
          severity: "error",
          message: `Legend glyph "${item.glyph}" is declared more than once.`,
        });
      } else {
        legendGlyphs.add(item.glyph);
      }
    }
    const counts = countDollGlyphs(look.doll);
    rows.forEach((row, y) => {
      if (row.length !== width) {
        issues.push({
          severity: "error",
          message: `Doll row ${y} has width ${row.length}, expected ${width}.`,
        });
      }
      for (const ch of row) {
        if (ch !== "." && ch !== " " && !legendGlyphs.has(ch)) {
          issues.push({
            severity: "error",
            message: `Doll row ${y} uses glyph "${ch}" which is missing from legend.`,
          });
        }
      }
    });
    for (const item of legend) {
      if ((counts[item.glyph] ?? 0) === 0) {
        issues.push({
          severity: "error",
          message: `Legend glyph "${item.glyph}" (${item.section}) is never drawn on the grid.`,
        });
      }
    }
  }

  return issues;
}

/** Build unit-to-look coverage across the entire catalog. */
export function computeUnitLookCoverage(catalog: CatalogData): UnitLookCoverageRow[] {
  const unitToLook = new Map<string, string>();
  for (const lk of catalog.looks) {
    for (const uid of lk.units) {
      if (!unitToLook.has(uid)) {
        unitToLook.set(uid, lk.id);
      }
    }
  }
  return catalog.units.map((u) => ({
    unitId: u.unit_id,
    label: u.label,
    unitClass: u.class,
    isShip: u.is_ship,
    coveredByLookId: unitToLook.get(u.unit_id) ?? null,
  }));
}

export type LookBindingFindingCode =
  | "UNKNOWN_BOUND_UNIT"
  | "ORPHAN_DOLL_SECTION"
  | "ORPHAN_DOLL_FACET"
  | "UNCOVERED_UNIT_SECTION"
  | "MISSING_WEAPON_SHORT_LABEL"
  | "ORPHAN_WEAPON_SHORT_LABEL";

export interface LookBindingFinding {
  severity: "error" | "warning";
  code: LookBindingFindingCode;
  message: string;
}

export interface LookUnitBindingAuditReport {
  boundUnitsMatched: number;
  totalBoundUnits: number;
  coveredSections: string[];
  missingSections: string[];
  orphanLegendGlyphs: string[];
  missingWeaponSlots: string[];
  orphanWeaponSlots: string[];
  errorCount: number;
  warningCount: number;
  bindingScore: number;
  findings: LookBindingFinding[];
}

function defaultWeaponBadge(slotId: string): string {
  const low = slotId.toLowerCase();
  if (low.includes("autocannon")) return "30MM";
  if (low.includes("cannon")) return "105";
  if (low.includes("laser")) return "LSR";
  if (low.includes("machine_gun") || low === "mg") return "MG";
  if (low.includes("missile")) return "MSL";
  const cleaned = slotId.replace(/[^a-zA-Z0-9]/g, "").toUpperCase();
  return (cleaned || "WPN").slice(0, 4);
}

/**
 * Cross-check a Unit Look's bound `units[]`, paper-doll `legend[*].section`/`facet`,
 * and `weapons` short-label keys against `catalog.units` structural metadata.
 */
export function auditLookUnitBinding(
  look: UnitLookModel | null,
  catalogUnits: ReadonlyArray<UnitCatalogEntry>,
): LookUnitBindingAuditReport {
  const empty: LookUnitBindingAuditReport = {
    boundUnitsMatched: 0,
    totalBoundUnits: look?.units.length ?? 0,
    coveredSections: [],
    missingSections: [],
    orphanLegendGlyphs: [],
    missingWeaponSlots: [],
    orphanWeaponSlots: [],
    errorCount: 0,
    warningCount: 0,
    bindingScore: 100,
    findings: [],
  };
  if (!look || catalogUnits.length === 0) return empty;

  const byId = new Map<string, UnitCatalogEntry>();
  for (const u of catalogUnits) byId.set(u.unit_id, u);

  const findings: LookBindingFinding[] = [];
  const matchedUnits: UnitCatalogEntry[] = [];
  for (const uid of look.units) {
    const clean = uid.trim();
    if (!clean || clean === "*") continue;
    const found = byId.get(clean);
    if (!found) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_BOUND_UNIT",
        message: `Look binds unknown unit "${clean}" (not in shipped unit catalog).`,
      });
    } else {
      matchedUnits.push(found);
    }
  }

  const unionSections = new Set<string>();
  const unionFacets = new Map<string, Set<string>>();
  const unionWeaponSlots = new Set<string>();
  let hasSectionMetadata = false;

  for (const u of matchedUnits) {
    if (Array.isArray(u.sections) && u.sections.length > 0) {
      hasSectionMetadata = true;
      for (const sid of u.sections) unionSections.add(sid);
    }
    if (u.section_facets) {
      for (const [sid, fList] of Object.entries(u.section_facets)) {
        const set = unionFacets.get(sid) ?? new Set<string>();
        for (const f of fList) set.add(f);
        unionFacets.set(sid, set);
      }
    }
    if (Array.isArray(u.weapon_slots)) {
      for (const ws of u.weapon_slots) unionWeaponSlots.add(ws);
    }
  }

  const coveredSectionsSet = new Set<string>();
  const orphanLegendGlyphs: string[] = [];

  if (look.doll && hasSectionMetadata) {
    for (const entry of look.doll.legend) {
      const sec = entry.section.trim();
      if (!sec || !unionSections.has(sec)) {
        orphanLegendGlyphs.push(entry.glyph);
        findings.push({
          severity: "error",
          code: "ORPHAN_DOLL_SECTION",
          message: `Paper-doll glyph "${entry.glyph}" targets section "${sec || "(empty)"}", which does not exist on bound unit(s).`,
        });
      } else {
        coveredSectionsSet.add(sec);
        if (entry.facet && entry.facet.trim().length > 0) {
          const validFacets = unionFacets.get(sec);
          if (validFacets && validFacets.size > 0 && !validFacets.has(entry.facet.trim())) {
            findings.push({
              severity: "warning",
              code: "ORPHAN_DOLL_FACET",
              message: `Paper-doll glyph "${entry.glyph}" targets facet "${sec}.${entry.facet}", not declared on bound unit(s).`,
            });
          }
        }
      }
    }
  }

  const missingSections: string[] = [];
  if (look.doll && hasSectionMetadata) {
    for (const sid of unionSections) {
      if (!coveredSectionsSet.has(sid)) {
        missingSections.push(sid);
        findings.push({
          severity: "warning",
          code: "UNCOVERED_UNIT_SECTION",
          message: `Bound unit section "${sid}" has no damage paper-doll legend glyph.`,
        });
      }
    }
  }

  const missingWeaponSlots: string[] = [];
  for (const slot of unionWeaponSlots) {
    if (!look.weapons[slot] || look.weapons[slot]!.trim().length === 0) {
      missingWeaponSlots.push(slot);
      findings.push({
        severity: "warning",
        code: "MISSING_WEAPON_SHORT_LABEL",
        message: `Weapon slot "${slot}" has no short badge label in look.weapons.`,
      });
    }
  }

  // Canonical Rust check_look refusal: every key in look.weapons must be fitted to at least one bound unit
  const orphanWeaponSlots: string[] = [];
  if (unionWeaponSlots.size > 0) {
    for (const key of Object.keys(look.weapons)) {
      const clean = key.trim();
      if (clean && !unionWeaponSlots.has(clean)) {
        orphanWeaponSlots.push(clean);
        findings.push({
          severity: "error",
          code: "ORPHAN_WEAPON_SHORT_LABEL",
          message: `Weapon badge "${clean}" in look.weapons is fitted to none of the bound unit(s).`,
        });
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const bindingScore = Math.max(0, 100 - errorCount * 20 - warningCount * 8);

  return {
    boundUnitsMatched: matchedUnits.length,
    totalBoundUnits: look.units.length,
    coveredSections: Array.from(coveredSectionsSet),
    missingSections,
    orphanLegendGlyphs,
    missingWeaponSlots,
    orphanWeaponSlots,
    errorCount,
    warningCount,
    bindingScore,
    findings,
  };
}

/** Synthesize a symmetric, centered 14x8 paper-doll covering every provided unit section ID. */
export function buildUnitFittedDoll(
  sectionIds: ReadonlyArray<string>,
  view: DollViewKind = "top",
): DollModel {
  const uniqueSections = Array.from(new Set(sectionIds.filter((s) => s.trim().length > 0)));
  if (uniqueSections.length === 0) return buildStarterDoll(view);

  const usedGlyphs = new Set<string>([".", " "]);
  const fallbackPool = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz123456789";
  const legend: DollLegendEntry[] = [];

  for (const sec of uniqueSections) {
    let chosen = "";
    const candidates = [
      sec[0]?.toUpperCase() ?? "",
      sec[0]?.toLowerCase() ?? "",
      ...sec.replace(/[^a-zA-Z0-9]/g, "").toUpperCase().split(""),
      ...fallbackPool.split(""),
    ];
    for (const c of candidates) {
      if (c.length === 1 && !usedGlyphs.has(c)) {
        chosen = c;
        break;
      }
    }
    if (!chosen) continue;
    usedGlyphs.add(chosen);
    legend.push({ glyph: chosen, section: sec, facet: null });
  }
  if (legend.length === 0) return buildStarterDoll(view);

  const width = 14;
  const height = 8;
  const grid: string[][] = Array.from({ length: height }, () => Array(width).fill("."));

  // Paint centered symmetric 10x6 hull silhouette (x = 2..11, y = 1..6) split evenly across sections
  const n = legend.length;
  if (n <= 6) {
    for (let i = 0; i < n; i++) {
      const y0 = 1 + Math.floor((i * 6) / n);
      const y1 = Math.max(y0 + 1, 1 + Math.floor(((i + 1) * 6) / n));
      const glyph = legend[i]!.glyph;
      for (let y = y0; y < Math.min(7, y1); y++) {
        for (let x = 2; x <= 11; x++) {
          grid[y]![x] = glyph;
        }
      }
    }
  } else {
    // 7+ sections: fill 10x6 interior cells in mirrored horizontal pairs so every section appears symmetrically
    const rowsToUse = 6;
    const halfCols = 5;
    let idx = 0;
    for (let y = 1; y < 1 + rowsToUse; y++) {
      for (let h = 0; h < halfCols; h++) {
        const glyph = legend[idx % n]!.glyph;
        grid[y]![2 + h] = glyph;
        grid[y]![11 - h] = glyph;
        idx++;
      }
    }
  }

  return {
    view,
    width,
    height,
    rows: grid.map((r) => r.join("")),
    legend,
  };
}

/** 1-click deterministic sync aligning a Look's paper-doll legend/grid and weapon badges to bound catalog units. */
export function syncLookToBoundUnits(
  look: UnitLookModel,
  catalogUnits: ReadonlyArray<UnitCatalogEntry>,
): { look: UnitLookModel; fixedCount: number } {
  const byId = new Map<string, UnitCatalogEntry>();
  for (const u of catalogUnits) byId.set(u.unit_id, u);

  let fixedCount = 0;
  let nextUnits = [...look.units];
  const seenValidUnits = new Set<string>();
  const validUnits: string[] = [];
  let trimmedUnits = 0;
  for (const u of nextUnits) {
    const clean = u.trim();
    if (byId.has(clean) && !seenValidUnits.has(clean)) {
      seenValidUnits.add(clean);
      validUnits.push(clean);
      if (clean !== u) trimmedUnits++;
    }
  }
  if (validUnits.length > 0 && (validUnits.length < nextUnits.length || trimmedUnits > 0)) {
    fixedCount += (nextUnits.length - validUnits.length) + trimmedUnits;
    nextUnits = validUnits;
  }

  const matched = nextUnits
    .map((u) => byId.get(u.trim()))
    .filter((u): u is UnitCatalogEntry => Boolean(u));
  if (matched.length === 0) {
    return { look: fixedCount > 0 ? { ...look, units: nextUnits } : look, fixedCount };
  }

  const unionSections: string[] = [];
  const seenSec = new Set<string>();
  const unionWeapons: string[] = [];
  const seenWpn = new Set<string>();
  for (const u of matched) {
    for (const s of u.sections ?? []) {
      if (!seenSec.has(s)) {
        seenSec.add(s);
        unionSections.push(s);
      }
    }
    for (const w of u.weapon_slots ?? []) {
      if (!seenWpn.has(w)) {
        seenWpn.add(w);
        unionWeapons.push(w);
      }
    }
  }

  const nextWeapons: Record<string, string> = {};
  for (const [key, val] of Object.entries(look.weapons)) {
    const cleanKey = key.trim();
    if (!cleanKey) {
      fixedCount++;
      continue;
    }
    if (unionWeapons.length > 0 && !seenWpn.has(cleanKey)) {
      fixedCount++;
      continue;
    }
    if (cleanKey !== key) {
      fixedCount++;
    }
    if (!nextWeapons[cleanKey] || nextWeapons[cleanKey]!.trim().length === 0 || cleanKey === key) {
      nextWeapons[cleanKey] = val;
    }
  }
  for (const slot of unionWeapons) {
    if (!nextWeapons[slot] || nextWeapons[slot]!.trim().length === 0) {
      nextWeapons[slot] = defaultWeaponBadge(slot);
      fixedCount++;
    }
  }

  let nextDoll = look.doll;
  const audit = auditLookUnitBinding({ ...look, units: nextUnits }, catalogUnits);
  const needsDollSync =
    unionSections.length > 0 &&
    (!look.doll ||
      audit.orphanLegendGlyphs.length > 0 ||
      audit.missingSections.length > 0 ||
      audit.findings.some((f) => f.code === "ORPHAN_DOLL_FACET"));

  if (needsDollSync) {
    const view: DollViewKind =
      look.doll?.view ?? (matched.some((u) => u.class === "walker") ? "upright" : "top");
    nextDoll = buildUnitFittedDoll(unionSections, view);
    fixedCount += Math.max(1, audit.orphanLegendGlyphs.length + audit.missingSections.length);
  }

  if (fixedCount === 0) {
    return { look, fixedCount: 0 };
  }

  return {
    look: {
      ...look,
      units: nextUnits,
      weapons: nextWeapons,
      doll: nextDoll,
    },
    fixedCount,
  };
}

export type DollArchetypeStampId =
  | "line_tank"
  | "heavy_walker"
  | "freighter_hull"
  | "gunship_corvette"
  | "fixed_turret";

export interface DollArchetypeStampMeta {
  id: DollArchetypeStampId;
  label: string;
  view: DollViewKind;
}

export const DOLL_ARCHETYPE_STAMPS: readonly DollArchetypeStampMeta[] = [
  { id: "line_tank", label: "Line Tank (Top 14x8)", view: "top" },
  { id: "heavy_walker", label: "Biped Walker (Upright 12x11)", view: "upright" },
  { id: "freighter_hull", label: "Freighter Ship (Top 12x10)", view: "top" },
  { id: "gunship_corvette", label: "Armed Corvette (Top 14x10)", view: "top" },
  { id: "fixed_turret", label: "Turret Emplacement (Top 10x10)", view: "top" },
] as const;

/** Build one of the 5 canonical, 100%-symmetric paper-doll archetype templates. */
export function buildArchetypeDoll(stampId: DollArchetypeStampId | string): DollModel {
  if (stampId === "heavy_walker") {
    return buildStarterDoll("upright");
  }
  if (stampId === "freighter_hull") {
    const rows = [
      "....FFFF....",
      "...FBBBBF...",
      "..FLCCCCRF..",
      ".ALCCCCCCRA.",
      ".ALCCCCCCRA.",
      ".ALCCCCCCRA.",
      ".ALCCCCCCRA.",
      "..LDDDDDDR..",
      "..LDDDDDDR..",
      "...EEEEEE...",
    ];
    return {
      view: "top",
      width: 12,
      height: rows.length,
      rows,
      legend: [
        { glyph: "F", section: "hull", facet: "front" },
        { glyph: "B", section: "bridge", facet: null },
        { glyph: "L", section: "hull", facet: "left" },
        { glyph: "R", section: "hull", facet: "right" },
        { glyph: "C", section: "cargo", facet: null },
        { glyph: "A", section: "radiator", facet: null },
        { glyph: "D", section: "drive", facet: null },
        { glyph: "E", section: "hull", facet: "rear" },
      ],
    };
  }
  if (stampId === "gunship_corvette") {
    const rows = [
      "......FF......",
      ".....FFFF.....",
      "....WFFFFW....",
      "...WLBBBBRW...",
      "..WWLHHHHRWW..",
      "..LHHHHHHHHR..",
      "..LHHDDDDHHR..",
      "...LDDDDDDR...",
      "....LEEEER....",
      ".....EEEE.....",
    ];
    return {
      view: "top",
      width: 14,
      height: rows.length,
      rows,
      legend: [
        { glyph: "F", section: "hull", facet: "front" },
        { glyph: "W", section: "weapons", facet: null },
        { glyph: "B", section: "bridge", facet: null },
        { glyph: "L", section: "hull", facet: "left" },
        { glyph: "R", section: "hull", facet: "right" },
        { glyph: "H", section: "hull", facet: null },
        { glyph: "D", section: "drive", facet: null },
        { glyph: "E", section: "hull", facet: "rear" },
      ],
    };
  }
  if (stampId === "fixed_turret") {
    const rows = [
      "...FFFF...",
      "..FTTTTF..",
      ".LTTTTTTR.",
      ".LTTGGTTR.",
      ".LTGPPGTR.",
      ".LTGPPGTR.",
      ".LTTGGTTR.",
      ".LTTTTTTR.",
      "..BTTTTB..",
      "...BBBB...",
    ];
    return {
      view: "top",
      width: 10,
      height: rows.length,
      rows,
      legend: [
        { glyph: "F", section: "hull", facet: "front" },
        { glyph: "B", section: "hull", facet: "rear" },
        { glyph: "L", section: "hull", facet: "left" },
        { glyph: "R", section: "hull", facet: "right" },
        { glyph: "T", section: "turret", facet: null },
        { glyph: "G", section: "gun", facet: null },
        { glyph: "P", section: "power", facet: null },
      ],
    };
  }
  const rows = [
    "ll.FFFFFFFF.rr",
    "ll.LHHHHHHR.rr",
    "ll.LHTTTTHR.rr",
    "ll.LHTTTTHR.rr",
    "ll.LHTTTTHR.rr",
    "ll.LHEEEEHR.rr",
    "ll.LHEEEEHR.rr",
    "ll.BBBBBBBB.rr",
  ];
  return {
    view: "top",
    width: 14,
    height: rows.length,
    rows,
    legend: [
      { glyph: "F", section: "hull", facet: "front" },
      { glyph: "B", section: "hull", facet: "rear" },
      { glyph: "L", section: "hull", facet: "left" },
      { glyph: "R", section: "hull", facet: "right" },
      { glyph: "H", section: "hull", facet: null },
      { glyph: "T", section: "turret", facet: null },
      { glyph: "E", section: "engine", facet: null },
      { glyph: "l", section: "left_track", facet: null },
      { glyph: "r", section: "right_track", facet: null },
    ],
  };
}

function mirrorSideToken(section: string): string {
  if (section.startsWith("left_")) return `right_${section.slice(5)}`;
  if (section.startsWith("right_")) return `left_${section.slice(6)}`;
  if (section.startsWith("port_")) return `starboard_${section.slice(5)}`;
  if (section.startsWith("starboard_")) return `port_${section.slice(10)}`;
  return section;
}

function mirrorFacetToken(facet: string | null): string {
  const f = (facet ?? "").trim();
  if (f === "left") return "right";
  if (f === "right") return "left";
  if (f === "port") return "starboard";
  if (f === "starboard") return "port";
  return f;
}

function expectedMirrorGlyph(doll: DollModel, glyph: string): string {
  if (glyph === "." || glyph === " ") return ".";
  const entry = doll.legend.find((e) => e.glyph === glyph);
  if (!entry) return glyph;
  const mSec = mirrorSideToken(entry.section);
  const mFac = mirrorFacetToken(entry.facet);
  const curFac = (entry.facet ?? "").trim();
  if (mSec !== entry.section || mFac !== curFac) {
    const pair = doll.legend.find(
      (e) => e.section === mSec && (e.facet ?? "").trim() === mFac,
    );
    if (pair) return pair.glyph;
  }
  return glyph;
}

export interface DollSectionCoverageRow {
  glyph: string;
  section: string;
  facet: string | null;
  cells: number;
  sharePct: number;
}

export interface DollCoverageReport {
  totalFilledCells: number;
  totalGridCells: number;
  fillPct: number;
  semanticSymmetryPct: number;
  asymmetricCells: number;
  sections: DollSectionCoverageRow[];
}

/**
 * Analyze section/facet cell share and semantic left-right mirror symmetry
 * (recognizing left/right track, arm, leg, and facet pairs as symmetric).
 */
export function analyzeDollCoverage(doll: DollModel | null): DollCoverageReport {
  if (!doll || doll.width <= 0 || doll.rows.length === 0) {
    return {
      totalFilledCells: 0,
      totalGridCells: 0,
      fillPct: 0,
      semanticSymmetryPct: 100,
      asymmetricCells: 0,
      sections: [],
    };
  }
  const w = doll.width;
  const h = doll.rows.length;
  const totalGridCells = w * h;
  const counts = new Map<string, number>();
  let totalFilledCells = 0;
  let symmetricFilled = 0;

  for (let y = 0; y < h; y++) {
    const row = doll.rows[y] ?? "";
    for (let x = 0; x < w; x++) {
      const ch = x < row.length ? row[x]! : ".";
      if (ch === "." || ch === " ") continue;
      totalFilledCells++;
      counts.set(ch, (counts.get(ch) ?? 0) + 1);
      const mx = w - 1 - x;
      const mCh = mx < row.length ? row[mx]! : ".";
      if (mCh === expectedMirrorGlyph(doll, ch)) {
        symmetricFilled++;
      }
    }
  }

  const fillPct =
    totalGridCells > 0 ? Math.round((totalFilledCells * 100) / totalGridCells) : 0;
  const semanticSymmetryPct =
    totalFilledCells > 0
      ? Math.round((symmetricFilled * 100) / totalFilledCells)
      : 100;
  const asymmetricCells = totalFilledCells - symmetricFilled;

  const legendByGlyph = new Map(doll.legend.map((e) => [e.glyph, e]));
  const sections: DollSectionCoverageRow[] = Array.from(counts.entries())
    .map(([glyph, cells]) => {
      const leg = legendByGlyph.get(glyph);
      return {
        glyph,
        section: leg?.section ?? "(unmapped)",
        facet: leg?.facet ?? null,
        cells,
        sharePct:
          totalFilledCells > 0
            ? Math.round((cells * 100) / totalFilledCells)
            : 0,
      };
    })
    .sort((a, b) => b.cells - a.cells || a.glyph.localeCompare(b.glyph));

  return {
    totalFilledCells,
    totalGridCells,
    fillPct,
    semanticSymmetryPct,
    asymmetricCells,
    sections,
  };
}

/** Mirror the left half of a paper-doll onto the right half using semantic left/right glyph pairs. */
export function mirrorLeftToRightDoll(doll: DollModel): DollModel {
  const w = doll.width;
  if (w <= 1 || doll.rows.length === 0) return doll;
  const half = Math.floor(w / 2);
  const nextRows = doll.rows.map((r) => {
    const chars = [...r.slice(0, w)];
    while (chars.length < w) chars.push(".");
    for (let x = 0; x < half; x++) {
      chars[w - 1 - x] = expectedMirrorGlyph(doll, chars[x]!);
    }
    return chars.join("");
  });
  return { ...doll, rows: nextRows };
}

export type CatalogLookCoverageFindingCode =
  | "UNCOVERED_GROUND_UNIT"
  | "DUPLICATE_LOOK_BINDING"
  | "ORPHAN_LOOK_BINDING"
  | "LOOK_MISSING_VISUAL_ASSET"
  | "LOOK_UNKNOWN_MODEL"
  | "LOOK_MISSING_DOLL"
  | "LOOK_VIEW_MISMATCH"
  | "LOOK_DUPLICATE_SHORT_CODE";

export interface CatalogLookCoverageFinding {
  severity: "error" | "warn";
  code: CatalogLookCoverageFindingCode;
  targetId: string;
  message: string;
}

export interface LookScaffoldTarget {
  unitId: string;
  slug: string;
  label: string;
  shortCode: string;
  spriteKind: "vehicle" | "walker" | "drone";
  recommendedDollView: DollViewKind;
}

export interface CatalogLookCoverageReport {
  groundUnitCount: number;
  coveredGroundUnitCount: number;
  uncoveredGroundUnitCount: number;
  coveragePct: number;
  totalLookCount: number;
  spritesLookCount: number;
  modelLookCount: number;
  dollReadyLookCount: number;
  conflictUnitCount: number;
  errorCount: number;
  warnCount: number;
  readinessScore: number;
  readyForRelease: boolean;
  scaffoldTargets: LookScaffoldTarget[];
  findings: CatalogLookCoverageFinding[];
  summary: string;
  markdownMatrix: string;
}

function cmpOrdLook(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function roundAwayLook(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

function lookSlugFromUnitId(unitId: string): string {
  const stripped = unitId.replace(/^tacsim\.unit\./, "");
  const cleaned = stripped
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return cleaned || "unit_look";
}

function lookShortCodeFromSlug(slug: string): string {
  const alnum = slug.replace(/[^a-z0-9]/g, "").slice(0, 3).toUpperCase();
  return alnum || "UNT";
}

/**
 * Audit catalog-wide Unit Look & Sprite-Sheet coverage across all ground units,
 * looks, and baked 3D models: detects uncovered ground units, multi-look binding
 * conflicts, orphan look bindings, missing visual assets/models/dolls, doll view
 * mismatches, and duplicate short map badges, and builds deterministic Look
 * Wizard scaffold targets + PR Markdown coverage matrix (PR 248 / Engine #130).
 */
export function auditCatalogLookCoverage(
  catalog: CatalogData | null,
): CatalogLookCoverageReport {
  const units = [...(catalog?.units ?? [])].sort((a, b) => cmpOrdLook(a.unit_id, b.unit_id));
  const looks = [...(catalog?.looks ?? [])].sort((a, b) => cmpOrdLook(a.id, b.id));
  const models = catalog?.models ?? [];

  const unitById = new Map(units.map((u) => [u.unit_id, u]));
  const knownModels = new Set(models.map((m) => m.id));
  const looksByUnit = new Map<string, string[]>();
  const looksByShort = new Map<string, string[]>();
  const findings: CatalogLookCoverageFinding[] = [];

  let spritesLookCount = 0;
  let modelLookCount = 0;
  let dollReadyLookCount = 0;

  for (const lk of looks) {
    const modelId = (lk.model ?? "").trim();
    if (lk.has_sprites) spritesLookCount += 1;
    if (modelId.length > 0) modelLookCount += 1;
    if (lk.has_doll) dollReadyLookCount += 1;

    if (!lk.has_sprites && modelId.length === 0) {
      findings.push({
        severity: "error",
        code: "LOOK_MISSING_VISUAL_ASSET",
        targetId: lk.id,
        message: `Look '${lk.id}' has neither hand-drawn sprites nor a baked 3D model.`,
      });
    }
    if (modelId.length > 0 && knownModels.size > 0 && !knownModels.has(modelId)) {
      findings.push({
        severity: "error",
        code: "LOOK_UNKNOWN_MODEL",
        targetId: lk.id,
        message: `Look '${lk.id}' references unknown baked model '${modelId}'.`,
      });
    }
    if (!lk.has_doll) {
      findings.push({
        severity: "warn",
        code: "LOOK_MISSING_DOLL",
        targetId: lk.id,
        message: `Look '${lk.id}' is missing a damage paper-doll grid.`,
      });
    }

    const shortKey = (lk.short ?? "").trim().toUpperCase();
    if (shortKey.length > 0) {
      const list = looksByShort.get(shortKey) ?? [];
      list.push(lk.id);
      looksByShort.set(shortKey, list);
    }

    let boundWalkerCount = 0;
    let boundNonWalkerGroundCount = 0;
    const seenOnThisLook = new Set<string>();
    for (const rawUid of lk.units ?? []) {
      const uid = rawUid.trim();
      if (!uid || uid === "*" || seenOnThisLook.has(uid)) continue;
      seenOnThisLook.add(uid);

      const boundList = looksByUnit.get(uid) ?? [];
      boundList.push(lk.id);
      looksByUnit.set(uid, boundList);

      const u = unitById.get(uid);
      if (!u) {
        if (units.length > 0) {
          findings.push({
            severity: "error",
            code: "ORPHAN_LOOK_BINDING",
            targetId: `${lk.id}:${uid}`,
            message: `Look '${lk.id}' binds unknown unit '${uid}'.`,
          });
        }
      } else if (!u.is_ship) {
        if (u.class.toLowerCase() === "walker") boundWalkerCount += 1;
        else boundNonWalkerGroundCount += 1;
      }
    }

    const dollView = (lk.doll_view ?? "").trim().toLowerCase();
    if (lk.has_doll && dollView.length > 0) {
      if (boundWalkerCount > 0 && dollView === "top") {
        findings.push({
          severity: "warn",
          code: "LOOK_VIEW_MISMATCH",
          targetId: lk.id,
          message: `Look '${lk.id}' binds walker unit(s) with 'top' doll view (expected 'upright').`,
        });
      } else if (boundWalkerCount === 0 && boundNonWalkerGroundCount > 0 && dollView === "upright") {
        findings.push({
          severity: "warn",
          code: "LOOK_VIEW_MISMATCH",
          targetId: lk.id,
          message: `Look '${lk.id}' binds non-walker ground unit(s) with 'upright' doll view (expected 'top').`,
        });
      }
    }
  }

  // Multi-look binding conflicts
  let conflictUnitCount = 0;
  const conflictUnits = [...looksByUnit.entries()]
    .filter(([, lks]) => lks.length > 1)
    .sort((a, b) => cmpOrdLook(a[0], b[0]));
  for (const [uid, lks] of conflictUnits) {
    conflictUnitCount += 1;
    findings.push({
      severity: "error",
      code: "DUPLICATE_LOOK_BINDING",
      targetId: uid,
      message: `Unit '${uid}' is claimed by ${lks.length} looks (${lks.join(", ")}).`,
    });
  }

  // Duplicate short tactical map badges
  const dupShorts = [...looksByShort.entries()]
    .filter(([, lks]) => lks.length > 1)
    .sort((a, b) => cmpOrdLook(a[0], b[0]));
  for (const [shortCode, lks] of dupShorts) {
    findings.push({
      severity: "warn",
      code: "LOOK_DUPLICATE_SHORT_CODE",
      targetId: shortCode,
      message: `Short map badge '${shortCode}' is shared by ${lks.length} looks (${lks.join(", ")}).`,
    });
  }

  // Ground unit coverage & Look Wizard scaffold targets
  let groundUnitCount = 0;
  let coveredGroundUnitCount = 0;
  const scaffoldTargets: LookScaffoldTarget[] = [];

  for (const u of units) {
    if (u.is_ship) continue;
    groundUnitCount += 1;
    const bound = looksByUnit.get(u.unit_id);
    if (bound && bound.length > 0) {
      coveredGroundUnitCount += 1;
    } else {
      const slug = lookSlugFromUnitId(u.unit_id);
      const cls = u.class.toLowerCase();
      const spriteKind: "vehicle" | "walker" | "drone" =
        cls === "walker" ? "walker" : cls === "drone" ? "drone" : "vehicle";
      scaffoldTargets.push({
        unitId: u.unit_id,
        slug,
        label: u.label.trim() || slug,
        shortCode: lookShortCodeFromSlug(slug),
        spriteKind,
        recommendedDollView: spriteKind === "walker" ? "upright" : "top",
      });
      findings.push({
        severity: "warn",
        code: "UNCOVERED_GROUND_UNIT",
        targetId: u.unit_id,
        message: `Ground unit '${u.unit_id}' has no bound Look file.`,
      });
    }
  }

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      cmpOrdLook(a.code, b.code) ||
      cmpOrdLook(a.targetId, b.targetId),
  );

  const uncoveredGroundUnitCount = groundUnitCount - coveredGroundUnitCount;
  const coveragePct =
    groundUnitCount === 0
      ? 100
      : roundAwayLook((coveredGroundUnitCount * 100) / groundUnitCount);
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.length - errorCount;
  const readinessScore = Math.max(0, Math.min(100, 100 - errorCount * 16 - warnCount * 6));
  const readyForRelease =
    errorCount === 0 && uncoveredGroundUnitCount === 0 && readinessScore >= 85;

  const summary = `Look Coverage: advice score ${readinessScore}% · ${coveredGroundUnitCount}/${groundUnitCount} ground (${coveragePct}%) · ${looks.length} look(s) (${spritesLookCount} sprites, ${modelLookCount} models) · ${errorCount}e/${warnCount}w`;

  const mdLines: string[] = [
    `### Catalog Look & Sprite Coverage Matrix (advice score ${readinessScore}%)`,
    `- **Ground Unit Coverage**: ${coveredGroundUnitCount}/${groundUnitCount} (${coveragePct}%) · **Conflicts**: ${conflictUnitCount}`,
    `- **Looks**: ${looks.length} total (${dollReadyLookCount} dolls · ${spritesLookCount} sprites · ${modelLookCount} baked models)`,
  ];
  if (scaffoldTargets.length > 0) {
    mdLines.push(
      "",
      "| Uncovered Unit | Suggested Slug | Short | Archetype | Doll View |",
      "| :--- | :--- | :---: | :---: | :---: |",
    );
    for (const s of scaffoldTargets) {
      mdLines.push(
        `| \`${s.unitId}\` | \`${s.slug}\` | \`${s.shortCode}\` | ${s.spriteKind} | ${s.recommendedDollView} |`,
      );
    }
  }

  return {
    groundUnitCount,
    coveredGroundUnitCount,
    uncoveredGroundUnitCount,
    coveragePct,
    totalLookCount: looks.length,
    spritesLookCount,
    modelLookCount,
    dollReadyLookCount,
    conflictUnitCount,
    errorCount,
    warnCount,
    readinessScore,
    readyForRelease,
    scaffoldTargets,
    findings,
    summary,
    markdownMatrix: mdLines.join("\n"),
  };
}
