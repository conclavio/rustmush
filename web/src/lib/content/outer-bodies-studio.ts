// Pure DOM-free Outer Bodies Orbital Ephemeris Analyzer, Parent-Relative Moon/Ring
// Orrery Layout, Brachistochrone Flip-Burn & Tsiolkovsky Propellant Calculator,
// Optimal Launch Window Finder, the server's orbit rules, and a heal for what they refuse.
import type { JsonValue } from "../proto";

export const KNOWN_ORE_FAMILIES = [
  "ice_ore",
  "carbon_ore",
  "metal_ore",
  "strategic_ore",
] as const;

export const KNOWN_SPECTRAL_CLASSES = ["c_type", "s_type", "m_type"] as const;
export const KNOWN_OUTER_KINDS = ["planet", "moon", "asteroid_cluster"] as const;
export const KNOWN_CLUSTER_ZONES = ["core", "frontier"] as const;

export const AU_METERS = 149_597_870_700;
export const STANDARD_G_MS2 = 9.80665;
export const MAX_OUTER_RADIUS_KM = 100_000;
export const MAX_SURFACE_MG = 10_000;

// Shipped drive physics from crates/tacsim/content/units/{dray,dray_p,corvette}.json
export const DRAY_LOADED_FINAL_MASS_T = 340; // 240t dry + 100t cargo
export const DRAY_TANKAGE_T = 80;
export const DRAY_EXHAUST_KMS = 26_833;
export const CORVETTE_EXHAUST_KMS = 29_394;

export interface ParentOrbitSpec {
  au: number;
  periodDays: number;
  phaseDegAtEpoch: number;
}

export const PARENT_ORBIT_AU: Record<string, number> = {
  mercury: 0.387,
  venus: 0.723,
  earth: 1.0,
  mars: 1.524,
  ceres: 2.767,
  jupiter: 5.204,
  saturn: 9.582,
  uranus: 19.201,
  neptune: 30.047,
};

// Campaign epoch (74152540800 IC s) orbital periods & longitudes from
// crates/tacsim/content/lane/ceres_phobos.json & sky/outer_bodies.json.
export const PARENT_ORBIT_SPECS: Record<string, ParentOrbitSpec> = {
  mercury: { au: 0.387, periodDays: 87.97, phaseDegAtEpoch: 208.271 },
  venus: { au: 0.723, periodDays: 224.707, phaseDegAtEpoch: 226.585 },
  earth: { au: 1.0, periodDays: 364.783, phaseDegAtEpoch: 226.77 },
  mars: { au: 1.524, periodDays: 687.034, phaseDegAtEpoch: 276.24 },
  ceres: { au: 2.767, periodDays: 1681.861, phaseDegAtEpoch: 281.654 },
  jupiter: { au: 5.204, periodDays: 4332.406, phaseDegAtEpoch: 252.562 },
  saturn: { au: 9.582, periodDays: 10751.362, phaseDegAtEpoch: 18.512 },
  uranus: { au: 19.201, periodDays: 30705.915, phaseDegAtEpoch: 16.584 },
  neptune: { au: 30.047, periodDays: 60418.865, phaseDegAtEpoch: 351.512 },
};

export interface EphemerisBodySummary {
  id: string;
  outerKind: string;
  parent: string | null;
  orbitAu: number;
  heliocentricAu: number;
  periodDays: number;
  phaseDegAtEpoch: number;
  epochIc: number | null;
  radiusKm: number;
  surfaceMg: number;
  zone: string | null;
  oreFamilies: string[];
  spectralClasses: string[];
  elementCount: number;
  maxEccentricity: number;
  maxInclinationDeg: number;
  isStaticElement: boolean;
}

export interface OuterBodiesReport {
  bodies: EphemerisBodySummary[];
  planetCount: number;
  moonCount: number;
  clusterCount: number;
  frontierClusterCount: number;
  warnings: string[];
}

export interface BodyPositionAu {
  xAu: number;
  yAu: number;
  angleDeg: number;
  parentXAu: number | null;
  parentYAu: number | null;
  parentAngleDeg: number | null;
  localAngleDeg: number | null;
}

export interface TransitEstimate {
  fromId: string;
  toId: string;
  distanceAu: number;
  distanceMkm: number;
  accelMg: number;
  durationDays: number;
  peakVelocityKms: number;
  totalDeltaVKms: number;
  synodicPeriodDays: number | null;
  exhaustKms: number;
  propellantMassFractionPct: number;
  drayPropellantNeedT: number;
  exceedsDrayTankage: boolean;
  sameParentSystem: boolean;
}

export interface OptimalTransitWindow {
  fromId: string;
  toId: string;
  bestDayOffset: number;
  minDistanceAu: number;
  minDurationDays: number;
  worstDistanceAu: number;
  worstDurationDays: number;
  savingsDays: number;
  searchedHorizonDays: number;
}

export interface OuterBodyAuditFinding {
  code: string;
  severity: "error" | "warning";
  bodyId: string;
  message: string;
}

export interface OuterBodiesAuditReport {
  bodyCount: number;
  errorCount: number;
  warningCount: number;
  healthScore: number;
  findings: OuterBodyAuditFinding[];
}

type JsonObject = { [key: string]: JsonValue };

function asObject(val: JsonValue | undefined): JsonObject | null {
  if (val && typeof val === "object" && !Array.isArray(val)) {
    return val as JsonObject;
  }
  return null;
}

function asArray(val: JsonValue | undefined): JsonValue[] {
  return Array.isArray(val) ? val : [];
}

function asString(val: JsonValue | undefined, fallback = ""): string {
  return typeof val === "string" ? val : fallback;
}

function asNumber(val: JsonValue | undefined, fallback = 0): number {
  return typeof val === "number" && Number.isFinite(val) ? val : fallback;
}

function cloneJson<T extends JsonValue>(doc: T): T {
  return JSON.parse(JSON.stringify(doc)) as T;
}

function normalizeAngleDeg(deg: number): number {
  return ((deg % 360) + 360) % 360;
}

export function indexBodiesById(
  bodies: readonly EphemerisBodySummary[],
): Record<string, EphemerisBodySummary> {
  const map: Record<string, EphemerisBodySummary> = {};
  for (const b of bodies) {
    map[b.id] = b;
  }
  return map;
}

export function resolveParentOrbitSpec(
  parentId: string,
  bodiesById?: Readonly<Record<string, EphemerisBodySummary>>,
): ParentOrbitSpec | null {
  const fromDoc = bodiesById?.[parentId];
  if (fromDoc && !fromDoc.parent && fromDoc.orbitAu > 0) {
    return {
      au: fromDoc.orbitAu,
      periodDays: fromDoc.periodDays,
      phaseDegAtEpoch: fromDoc.phaseDegAtEpoch,
    };
  }
  return PARENT_ORBIT_SPECS[parentId] ?? null;
}

export function analyzeOuterBodiesPack(doc: JsonValue): OuterBodiesReport {
  const root = asObject(doc);
  const entries = asObject(root?.entries);
  const bodies: EphemerisBodySummary[] = [];
  const warnings: string[] = [];

  if (!entries) {
    return {
      bodies,
      planetCount: 0,
      moonCount: 0,
      clusterCount: 0,
      frontierClusterCount: 0,
      warnings,
    };
  }

  // First pass: collect top-level heliocentric orbit radii for parent lookups in the same doc.
  const docParentAu: Record<string, number> = {};
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObject(raw);
    if (!entry || asString(entry.kind) !== "body") continue;
    const def = asObject(entry.def);
    if (!def) continue;
    if (!asString(def.parent)) {
      const orbitAu = Math.max(0, asNumber(def.orbit_au, 0));
      if (orbitAu > 0) docParentAu[id] = orbitAu;
    }
  }

  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObject(raw);
    if (!entry || asString(entry.kind) !== "body") continue;
    const def = asObject(entry.def);
    if (!def) continue;

    const parent = asString(def.parent) || null;
    const outerKind = asString(def.outer_kind, parent ? "moon" : "planet");
    const orbitAu = Math.max(0, asNumber(def.orbit_au, 0));
    const periodDays = Math.max(0, asNumber(def.period_days, 0));
    const phaseDegAtEpoch = asNumber(def.phase_deg_at_epoch, 0);
    const epochIc =
      typeof def.epoch_ic === "number" && Number.isFinite(def.epoch_ic)
        ? Math.trunc(def.epoch_ic)
        : null;
    const radiusKm = Math.max(0, asNumber(def.radius_km, 0));
    const surfaceMg = Math.max(0, asNumber(def.surface_mg, 0));
    const zone = asString(def.zone) || null;
    const oreFamilies = asArray(def.ore_families)
      .map((v) => asString(v))
      .filter((v) => v.length > 0);
    const spectralClasses = asArray(def.spectral_classes)
      .map((v) => asString(v))
      .filter((v) => v.length > 0);

    const elements = asArray(def.elements);
    let maxEcc = 0;
    let maxInc = 0;
    for (const row of elements) {
      const tuple = asArray(row);
      if (tuple.length >= 4) {
        maxEcc = Math.max(maxEcc, asNumber(tuple[2], 0));
        maxInc = Math.max(maxInc, asNumber(tuple[3], 0));
      }
    }

    const parentAu = parent
      ? (docParentAu[parent] ?? PARENT_ORBIT_AU[parent] ?? 0)
      : 0;
    const heliocentricAu = parent ? parentAu + orbitAu : orbitAu;
    const isStaticElement = elements.length <= 1;

    if (periodDays <= 0) {
      warnings.push(`Body '${id}' has non-positive orbital period (${periodDays}d).`);
    }
    if (outerKind === "asteroid_cluster" && oreFamilies.length === 0) {
      warnings.push(`Asteroid cluster '${id}' has no ore_families authored.`);
    }

    bodies.push({
      id,
      outerKind,
      parent,
      orbitAu,
      heliocentricAu: Number(heliocentricAu.toFixed(4)),
      periodDays,
      phaseDegAtEpoch,
      epochIc,
      radiusKm,
      surfaceMg,
      zone,
      oreFamilies,
      spectralClasses,
      elementCount: elements.length,
      maxEccentricity: Number(maxEcc.toFixed(4)),
      maxInclinationDeg: Number(maxInc.toFixed(2)),
      isStaticElement,
    });
  }

  bodies.sort((a, b) => a.heliocentricAu - b.heliocentricAu || a.id.localeCompare(b.id));

  return {
    bodies,
    planetCount: bodies.filter((b) => b.outerKind === "planet").length,
    moonCount: bodies.filter((b) => b.outerKind === "moon").length,
    clusterCount: bodies.filter((b) => b.outerKind === "asteroid_cluster").length,
    frontierClusterCount: bodies.filter(
      (b) => b.outerKind === "asteroid_cluster" && b.zone === "frontier",
    ).length,
    warnings,
  };
}

export function bodyPositionAuAtDay(
  body: EphemerisBodySummary,
  dayOffset: number,
  bodiesById?: Readonly<Record<string, EphemerisBodySummary>>,
): BodyPositionAu {
  if (body.parent) {
    const pSpec = resolveParentOrbitSpec(body.parent, bodiesById);
    const parentAu = pSpec ? pSpec.au : Math.max(0, body.heliocentricAu - body.orbitAu);
    const parentMotion = pSpec && pSpec.periodDays > 0 ? 360 / pSpec.periodDays : 0;
    const parentPhase = pSpec ? pSpec.phaseDegAtEpoch : 0;
    const parentAngleDeg = normalizeAngleDeg(parentPhase + parentMotion * dayOffset);
    const pRad = (parentAngleDeg * Math.PI) / 180;
    const px = parentAu * Math.cos(pRad);
    const py = parentAu * Math.sin(pRad);

    const localMotion = body.periodDays > 0 ? 360 / body.periodDays : 0;
    const localAngleDeg = normalizeAngleDeg(body.phaseDegAtEpoch + localMotion * dayOffset);
    const mRad = (localAngleDeg * Math.PI) / 180;
    const xAu = px + body.orbitAu * Math.cos(mRad);
    const yAu = py + body.orbitAu * Math.sin(mRad);
    const angleDeg = normalizeAngleDeg((Math.atan2(yAu, xAu) * 180) / Math.PI);

    return {
      xAu,
      yAu,
      angleDeg: Number(angleDeg.toFixed(1)),
      parentXAu: px,
      parentYAu: py,
      parentAngleDeg: Number(parentAngleDeg.toFixed(1)),
      localAngleDeg: Number(localAngleDeg.toFixed(1)),
    };
  }

  const meanMotionDegDay = body.periodDays > 0 ? 360 / body.periodDays : 0;
  const angleDeg = normalizeAngleDeg(body.phaseDegAtEpoch + meanMotionDegDay * dayOffset);
  const rad = (angleDeg * Math.PI) / 180;
  const r = body.orbitAu > 0 ? body.orbitAu : body.heliocentricAu;
  return {
    xAu: r * Math.cos(rad),
    yAu: r * Math.sin(rad),
    angleDeg: Number(angleDeg.toFixed(1)),
    parentXAu: null,
    parentYAu: null,
    parentAngleDeg: null,
    localAngleDeg: null,
  };
}

export function computeFlipBurnTransit(
  from: EphemerisBodySummary,
  to: EphemerisBodySummary,
  dayOffset: number,
  accelMg: number,
  bodiesById?: Readonly<Record<string, EphemerisBodySummary>>,
): TransitEstimate {
  const p1 = bodyPositionAuAtDay(from, dayOffset, bodiesById);
  const p2 = bodyPositionAuAtDay(to, dayOffset, bodiesById);
  const distanceAu = Math.max(
    0.0001,
    Math.hypot(p2.xAu - p1.xAu, p2.yAu - p1.yAu),
  );
  const distanceM = distanceAu * AU_METERS;
  const safeAccelMg = Math.max(1, accelMg);
  const accelMs2 = (safeAccelMg / 1000) * STANDARD_G_MS2;

  // Flip-and-burn brachistochrone: t = 2 * sqrt(d / a), v_peak = a * (t / 2), dv = 2 * v_peak
  const durationS = 2 * Math.sqrt(distanceM / accelMs2);
  const durationDays = durationS / 86400;
  const peakVelocityKms = (accelMs2 * (durationS / 2)) / 1000;
  const totalDeltaVKms = peakVelocityKms * 2;

  // Tsiolkovsky propellant burn against shipped fusion-torch exhaust velocities
  const exhaustKms = safeAccelMg >= 2000 ? CORVETTE_EXHAUST_KMS : DRAY_EXHAUST_KMS;
  const massRatio = Math.exp(totalDeltaVKms / exhaustKms);
  const propellantMassFractionPct = ((massRatio - 1) / massRatio) * 100;
  const drayPropellantNeedT = DRAY_LOADED_FINAL_MASS_T * (massRatio - 1);
  const exceedsDrayTankage = drayPropellantNeedT > DRAY_TANKAGE_T;

  const sameParentSystem =
    (from.parent !== null && from.parent === to.parent) ||
    from.parent === to.id ||
    to.parent === from.id;

  let synodicPeriodDays: number | null = null;
  if (from.parent === to.id || to.parent === from.id) {
    // Parent <-> moon distance stays fixed at the moon's semi-major axis.
    synodicPeriodDays = null;
  } else if (from.parent !== null && from.parent === to.parent) {
    // Two moons or ring clusters around the same parent planet.
    if (
      from.periodDays > 0 &&
      to.periodDays > 0 &&
      Math.abs(from.periodDays - to.periodDays) > 0.01
    ) {
      synodicPeriodDays = Number(
        Math.abs(1 / (1 / from.periodDays - 1 / to.periodDays)).toFixed(1),
      );
    }
  } else {
    // Heliocentric transfer (using each body's parent heliocentric period when orbiting a planet).
    const t1 = from.parent
      ? (resolveParentOrbitSpec(from.parent, bodiesById)?.periodDays ?? 0)
      : from.periodDays;
    const t2 = to.parent
      ? (resolveParentOrbitSpec(to.parent, bodiesById)?.periodDays ?? 0)
      : to.periodDays;
    if (t1 > 0 && t2 > 0 && Math.abs(t1 - t2) > 0.01) {
      synodicPeriodDays = Number(Math.abs(1 / (1 / t1 - 1 / t2)).toFixed(1));
    }
  }

  return {
    fromId: from.id,
    toId: to.id,
    distanceAu: Number(distanceAu.toFixed(3)),
    distanceMkm: Number((distanceM / 1e9).toFixed(1)),
    accelMg: safeAccelMg,
    durationDays: Number(durationDays.toFixed(2)),
    peakVelocityKms: Number(peakVelocityKms.toFixed(1)),
    totalDeltaVKms: Number(totalDeltaVKms.toFixed(1)),
    synodicPeriodDays,
    exhaustKms,
    propellantMassFractionPct: Number(propellantMassFractionPct.toFixed(1)),
    drayPropellantNeedT: Number(drayPropellantNeedT.toFixed(1)),
    exceedsDrayTankage,
    sameParentSystem,
  };
}

export function findOptimalTransitWindow(
  from: EphemerisBodySummary,
  to: EphemerisBodySummary,
  startDay: number,
  horizonDays: number,
  accelMg: number,
  bodiesById?: Readonly<Record<string, EphemerisBodySummary>>,
): OptimalTransitWindow {
  const base = computeFlipBurnTransit(from, to, startDay, accelMg, bodiesById);
  const effectiveHorizon =
    horizonDays > 0
      ? horizonDays
      : base.synodicPeriodDays !== null
        ? Math.min(3650, Math.max(7, Math.ceil(base.synodicPeriodDays)))
        : 365;

  const samples = 120;
  const step = effectiveHorizon / samples;
  let bestDay = startDay;
  let bestEst = base;
  let worstEst = base;

  for (let i = 0; i <= samples; i++) {
    const day = startDay + step * i;
    const est = computeFlipBurnTransit(from, to, day, accelMg, bodiesById);
    if (est.distanceAu < bestEst.distanceAu) {
      bestEst = est;
      bestDay = day;
    }
    if (est.distanceAu > worstEst.distanceAu) {
      worstEst = est;
    }
  }

  // Fine local pass around the coarse minimum
  const lo = Math.max(startDay, bestDay - step);
  const hi = Math.min(startDay + effectiveHorizon, bestDay + step);
  const fineSteps = 12;
  for (let i = 0; i <= fineSteps; i++) {
    const day = lo + ((hi - lo) * i) / fineSteps;
    const est = computeFlipBurnTransit(from, to, day, accelMg, bodiesById);
    if (est.distanceAu < bestEst.distanceAu) {
      bestEst = est;
      bestDay = day;
    }
  }

  const savingsDays = Math.max(
    0,
    Number((base.durationDays - bestEst.durationDays).toFixed(2)),
  );

  return {
    fromId: from.id,
    toId: to.id,
    bestDayOffset: Number(bestDay.toFixed(1)),
    minDistanceAu: bestEst.distanceAu,
    minDurationDays: bestEst.durationDays,
    worstDistanceAu: worstEst.distanceAu,
    worstDurationDays: worstEst.durationDays,
    savingsDays,
    searchedHorizonDays: Number(effectiveHorizon.toFixed(1)),
  };
}

/** The parents that a body may name without a body of that name in the pack (`pack.rs`). */
export const PARENTS_OUTSIDE_THE_PACK: readonly string[] = ["jupiter", "saturn"];

const AU_KM = 149_597_871;
const MONTH_LENGTHS = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
const SLOWEST_MOTION_NDEG_DAY = 985_626;

/** The Julian Day of an instant's label on the 365-day game calendar (`kepler.rs::julian_day`). */
function julianDay(ic: number): number {
  const totalDays = Math.floor(ic / 86_400);
  const y = Math.floor(totalDays / 365);
  let d = totalDays - y * 365;
  let m = 0;
  while (d >= MONTH_LENGTHS[m]!) d -= MONTH_LENGTHS[m++]!;
  const a = m < 2 ? 1 : 0;
  const yy = y + 4800 - a;
  const mm = m + 12 * a - 2;
  const jdn =
    d + 1 + Math.floor((153 * mm + 2) / 5) + 365 * yy +
    Math.floor(yy / 4) - Math.floor(yy / 100) + Math.floor(yy / 400) - 32_045;
  return jdn - 0.5 + (ic - totalDays * 86_400) / 86_400;
}

/** One row's two-body position in AU (`kepler.rs::propagate`). */
function propagateRow(row: number[], jd: number): [number, number, number] {
  const rad = Math.PI / 180;
  const [epoch, a, e, i, node, peri, ma, n] = row as [number, number, number, number, number, number, number, number];
  const m = normalizeAngleDeg(ma + n * (jd - julianDay(epoch))) * rad;
  let bigE = e < 0.8 ? m : Math.PI;
  for (let step = 0; step < 16; step++) {
    bigE -= (bigE - e * Math.sin(bigE) - m) / (1 - e * Math.cos(bigE));
  }
  const xp = a * (Math.cos(bigE) - e);
  const yp = a * Math.sqrt(1 - e * e) * Math.sin(bigE);
  const [cw, sw] = [Math.cos(peri * rad), Math.sin(peri * rad)];
  const [co, so] = [Math.cos(node * rad), Math.sin(node * rad)];
  const [ci, si] = [Math.cos(i * rad), Math.sin(i * rad)];
  return [
    (co * cw - so * sw * ci) * xp + (-co * sw - so * cw * ci) * yp,
    (so * cw + co * sw * ci) * xp + (-so * sw + co * cw * ci) * yp,
    sw * si * xp + cw * si * yp,
  ];
}

/** What an elements table says about the orbit at `epochIc`. The rows are valid and ascend. */
function orbitFromElements(
  rows: number[][],
  epochIc: number,
): { orbitAu: number; phaseDeg: number; periodDays: number } {
  const jd = julianDay(epochIc);
  const at = rows.filter((row) => julianDay(row[0]!) <= jd).length - 1;
  const lower = rows[Math.max(at, 0)]!;
  const upper = rows[at + 1];
  let [x, y, z] = propagateRow(lower, jd);
  if (at >= 0 && upper) {
    const from = julianDay(lower[0]!);
    const u = (jd - from) / (julianDay(upper[0]!) - from);
    const p = propagateRow(upper, jd);
    [x, y, z] = [(1 - u) * x + u * p[0], (1 - u) * y + u * p[1], (1 - u) * z + u * p[2]];
  }
  const nearest = rows.reduce((best, row) =>
    Math.abs(row[0]! - epochIc) < Math.abs(best[0]! - epochIc) ? row : best,
  );
  return {
    orbitAu: Math.hypot(x, y, z),
    phaseDeg: normalizeAngleDeg((Math.atan2(y, x) * 180) / Math.PI),
    periodDays: 360 / nearest[7]!,
  };
}

/** Whether the server takes a row: `ElementRow::from_authored`. */
function isElementRow(raw: JsonValue): boolean {
  const row = asArray(raw);
  if (row.length !== 8 || !row.every((v) => typeof v === "number" && Number.isFinite(v))) return false;
  const [epoch, a, e, i, , , , n] = row as number[];
  return (
    Number.isInteger(epoch) && Math.abs(epoch!) <= 1e12 &&
    Math.round(a! * 1e9) >= 1 && a! <= 1000 &&
    e! >= 0 && e! <= 0.99 &&
    i! >= 0 && i! <= 180 &&
    Math.round(n! * 1e9) >= SLOWEST_MOTION_NDEG_DAY
  );
}

/** The table's orbit, or null when the table is empty or the server refuses one of its rows. */
function tableOrbit(def: JsonObject): ReturnType<typeof orbitFromElements> | null {
  const rows = asArray(def.elements);
  if (typeof def.epoch_ic !== "number" || rows.length === 0 || rows.length > 512) return null;
  if (!rows.every(isElementRow)) return null;
  const table = rows as number[][];
  if (table.some((row, i) => i > 0 && row[0]! <= table[i - 1]![0]!)) return null;
  return orbitFromElements(table, def.epoch_ic);
}

/** The summary fields that the server refuses, because the table says something else (`with_elements`). */
function orbitDisagreements(
  def: JsonObject,
): { field: "orbit_au" | "phase_deg_at_epoch" | "period_days"; table: number }[] {
  const table = tableOrbit(def);
  if (!table) return [];
  const orbitAu = asNumber(def.orbit_au, 0);
  const periodDays = asNumber(def.period_days, 0);
  const out: ReturnType<typeof orbitDisagreements> = [];
  if (Math.abs(table.orbitAu - orbitAu) * AU_KM > Math.max(orbitAu * AU_KM * 0.005, 150)) {
    out.push({ field: "orbit_au", table: Number(table.orbitAu.toFixed(6)) });
  }
  const gap = normalizeAngleDeg(table.phaseDeg - asNumber(def.phase_deg_at_epoch, 0));
  if (Math.min(gap, 360 - gap) > 0.5) {
    out.push({ field: "phase_deg_at_epoch", table: Number(table.phaseDeg.toFixed(3)) });
  }
  if (Math.abs(table.periodDays - periodDays) > periodDays * 0.01) {
    out.push({ field: "period_days", table: Number(table.periodDays.toFixed(3)) });
  }
  return out;
}

/** Makes the elements table one circular orbit that says what the summary says. */
function setCircularOrbit(def: JsonObject): void {
  if (typeof def.epoch_ic !== "number") def.epoch_ic = DEFAULT_EPOCH_IC;
  const motion = Number((360 / asNumber(def.period_days, 0)).toFixed(9));
  def.elements = [
    [def.epoch_ic, asNumber(def.orbit_au, 0), 0, 0, 0, 0, asNumber(def.phase_deg_at_epoch, 0), motion],
  ];
}

export function auditOuterBodiesPack(doc: JsonValue): OuterBodiesAuditReport {
  const root = asObject(doc);
  const entries = asObject(root?.entries);
  const findings: OuterBodyAuditFinding[] = [];
  if (!entries) {
    return { bodyCount: 0, errorCount: 0, warningCount: 0, healthScore: 100, findings };
  }

  const knownKinds = new Set<string>(KNOWN_OUTER_KINDS);
  const knownZones = new Set<string>(KNOWN_CLUSTER_ZONES);
  const knownOres = new Set<string>(KNOWN_ORE_FAMILIES);
  const knownSpectrals = new Set<string>(KNOWN_SPECTRAL_CLASSES);

  const entryParents: Record<string, string | null> = {};
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObject(raw);
    if (!entry || asString(entry.kind) !== "body") continue;
    const def = asObject(entry.def);
    if (!def) continue;
    entryParents[id] = asString(def.parent) || null;
  }

  let bodyCount = 0;
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObject(raw);
    if (!entry || asString(entry.kind) !== "body") continue;
    const def = asObject(entry.def);
    if (!def) continue;
    bodyCount++;

    const outerKind = asString(def.outer_kind);
    const parent = asString(def.parent) || null;
    const orbitAu = asNumber(def.orbit_au, 0);
    const periodDays = asNumber(def.period_days, 0);
    const radiusKm = asNumber(def.radius_km, 0);
    const surfaceMg = asNumber(def.surface_mg, 0);
    const zone = asString(def.zone);
    const elements = asArray(def.elements);

    if (!knownKinds.has(outerKind)) {
      findings.push({
        code: "INVALID_OUTER_KIND",
        severity: "error",
        bodyId: id,
        message: `Body '${id}' has invalid outer_kind '${outerKind || "(missing)"}' (expected planet, moon, or asteroid_cluster).`,
      });
    }
    if (orbitAu <= 0 || orbitAu > 100_000) {
      findings.push({
        code: "NON_POSITIVE_ORBIT",
        severity: "error",
        bodyId: id,
        message: `Body '${id}' has out-of-range orbit_au (${orbitAu}).`,
      });
    }
    if (periodDays <= 0 || periodDays > 1_000_000_000) {
      findings.push({
        code: "NON_POSITIVE_PERIOD",
        severity: "error",
        bodyId: id,
        message: `Body '${id}' has out-of-range period_days (${periodDays}).`,
      });
    }
    if (parent) {
      const inDoc = Object.prototype.hasOwnProperty.call(entryParents, parent);
      if (parent === id || (!inDoc && !PARENTS_OUTSIDE_THE_PACK.includes(parent))) {
        findings.push({
          code: "UNKNOWN_PARENT",
          severity: "error",
          bodyId: id,
          message: `Body '${id}' references unknown parent body '${parent}'.`,
        });
      } else if (inDoc && entryParents[parent]) {
        findings.push({
          code: "NESTED_MOON_PARENT",
          severity: "error",
          bodyId: id,
          message: `Body '${id}' orbits '${parent}', which is itself a moon (engine rejects nested moons).`,
        });
      }
    } else if (outerKind === "moon") {
      findings.push({
        code: "MOON_MISSING_PARENT",
        severity: "warning",
        bodyId: id,
        message: `Moon '${id}' has no parent planet specified.`,
      });
    }

    if (radiusKm < 1 || radiusKm > MAX_OUTER_RADIUS_KM) {
      findings.push({
        code: "RADIUS_OUT_OF_BOUNDS",
        severity: "error",
        bodyId: id,
        message: `Body '${id}' radius_km (${radiusKm}) must be 1..${MAX_OUTER_RADIUS_KM}.`,
      });
    }
    if (surfaceMg < 1 || surfaceMg > MAX_SURFACE_MG) {
      findings.push({
        code: "GRAVITY_OUT_OF_BOUNDS",
        severity: "error",
        bodyId: id,
        message: `Body '${id}' surface_mg (${surfaceMg}) must be 1..${MAX_SURFACE_MG}.`,
      });
    }

    if (elements.length === 0) {
      findings.push({
        code: "EMPTY_ELEMENTS_TABLE",
        severity: "error",
        bodyId: id,
        message: `Body '${id}' has an empty Keplerian elements table (outer_bodies requires at least 1 row).`,
      });
    } else {
      if (typeof def.epoch_ic !== "number" || !Number.isFinite(def.epoch_ic)) {
        findings.push({
          code: "MISSING_EPOCH_IC",
          severity: "error",
          bodyId: id,
          message: `Body '${id}' carries ${elements.length} element row(s) without epoch_ic.`,
        });
      }
      let prevEpoch = -Infinity;
      for (let i = 0; i < elements.length; i++) {
        const row = asArray(elements[i]);
        const ep = asNumber(row[0], NaN);
        if (!Number.isFinite(ep) || ep <= prevEpoch) {
          findings.push({
            code: "NON_MONOTONIC_ELEMENTS",
            severity: "error",
            bodyId: id,
            message: `Body '${id}' elements table is not strictly ascending at row ${i}.`,
          });
          break;
        }
        prevEpoch = ep;
      }
      const badRow = elements.findIndex((row) => !isElementRow(row));
      if (badRow >= 0) {
        findings.push({
          code: "INVALID_ELEMENT_ROW",
          severity: "error",
          bodyId: id,
          message: `Body '${id}' has an element at row ${badRow} that is not eight numbers in range.`,
        });
      }
      for (const d of orbitDisagreements(def)) {
        findings.push({
          code: "ELEMENTS_DISAGREE",
          severity: "error",
          bodyId: id,
          message: `Body '${id}' has ${d.field} ${asNumber(def[d.field], 0)}, but its elements table gives ${d.table}.`,
        });
      }
    }

    const oreFamilies = asArray(def.ore_families).map((v) => asString(v));
    const spectralClasses = asArray(def.spectral_classes).map((v) => asString(v));
    for (const ore of oreFamilies) {
      if (ore && !knownOres.has(ore)) {
        findings.push({
          code: "UNKNOWN_ORE_FAMILY",
          severity: "warning",
          bodyId: id,
          message: `Body '${id}' uses unknown ore family '${ore}'.`,
        });
      }
    }
    for (const sp of spectralClasses) {
      if (sp && !knownSpectrals.has(sp)) {
        findings.push({
          code: "UNKNOWN_SPECTRAL_CLASS",
          severity: "warning",
          bodyId: id,
          message: `Body '${id}' uses unknown spectral class '${sp}'.`,
        });
      }
    }

    if (outerKind === "asteroid_cluster") {
      if (!knownZones.has(zone)) {
        findings.push({
          code: "INVALID_CLUSTER_ZONE",
          severity: "warning",
          bodyId: id,
          message: `Asteroid cluster '${id}' has invalid zone '${zone || "(unset)"}' (expected core or frontier).`,
        });
      }
      if (oreFamilies.filter((o) => knownOres.has(o)).length === 0) {
        findings.push({
          code: "EMPTY_CLUSTER_ORES",
          severity: "warning",
          bodyId: id,
          message: `Asteroid cluster '${id}' has no valid ore_families authored.`,
        });
      }
      if (spectralClasses.filter((s) => knownSpectrals.has(s)).length === 0) {
        findings.push({
          code: "EMPTY_CLUSTER_SPECTRAL",
          severity: "warning",
          bodyId: id,
          message: `Asteroid cluster '${id}' has no valid spectral_classes authored.`,
        });
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const healthScore = Math.max(0, 100 - errorCount * 20 - warningCount * 7);

  return {
    bodyCount,
    errorCount,
    warningCount,
    healthScore,
    findings,
  };
}

const DEFAULT_EPOCH_IC = 74_152_540_800;

function sanitizeOuterBodyId(raw: string, fallback = "custom_body"): string {
  const cleaned = raw
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return cleaned || fallback;
}

export function nextUniqueOuterBodyId(doc: JsonValue, preferredRaw: string): string {
  const root = asObject(doc);
  const entries = asObject(root?.entries) ?? {};
  const base = sanitizeOuterBodyId(preferredRaw, "custom_body");
  if (!(base in entries)) return base;
  let suffix = 2;
  while (`${base}_${suffix}` in entries) suffix++;
  return `${base}_${suffix}`;
}

export function addOuterBody(
  doc: JsonValue,
  opts: {
    id?: string;
    outerKind?: "planet" | "moon" | "asteroid_cluster" | string;
    parent?: string | null;
    orbitAu?: number;
    periodDays?: number;
    phaseDegAtEpoch?: number;
    radiusKm?: number;
    surfaceMg?: number;
    zone?: string;
  } = {},
): { doc: JsonValue; bodyId: string } {
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return { doc, bodyId: "" };
  const entries = (asObject(root.entries) ?? {}) as JsonObject;
  root.entries = entries;

  const outerKind =
    opts.outerKind === "planet" || opts.outerKind === "moon" || opts.outerKind === "asteroid_cluster"
      ? opts.outerKind
      : "asteroid_cluster";
  const parent =
    opts.parent !== undefined
      ? (opts.parent?.trim() || null)
      : outerKind === "moon"
        ? "jupiter"
        : null;
  const defaultOrbitAu = outerKind === "moon" ? 0.008 : outerKind === "planet" ? 14.0 : 3.2;
  const orbitAu =
    typeof opts.orbitAu === "number" && Number.isFinite(opts.orbitAu) && opts.orbitAu > 0
      ? Number(opts.orbitAu.toFixed(5))
      : defaultOrbitAu;
  const periodDays =
    typeof opts.periodDays === "number" && Number.isFinite(opts.periodDays) && opts.periodDays > 0
      ? Number(opts.periodDays.toFixed(3))
      : parent
        ? 7.2
        : Number((365.256 * Math.pow(orbitAu, 1.5)).toFixed(3));
  const phaseDeg = normalizeAngleDeg(
    typeof opts.phaseDegAtEpoch === "number" && Number.isFinite(opts.phaseDegAtEpoch)
      ? opts.phaseDegAtEpoch
      : 45,
  );
  const radiusKm = Math.max(
    1,
    Math.min(
      MAX_OUTER_RADIUS_KM,
      Math.round(
        typeof opts.radiusKm === "number" && Number.isFinite(opts.radiusKm) && opts.radiusKm > 0
          ? opts.radiusKm
          : outerKind === "planet"
            ? 22000
            : outerKind === "moon"
              ? 1400
              : 500,
      ),
    ),
  );
  const surfaceMg = Math.max(
    1,
    Math.min(
      MAX_SURFACE_MG,
      Math.round(
        typeof opts.surfaceMg === "number" && Number.isFinite(opts.surfaceMg) && opts.surfaceMg > 0
          ? opts.surfaceMg
          : outerKind === "planet"
            ? 850
            : outerKind === "moon"
              ? 120
              : 1,
      ),
    ),
  );

  const fallbackStem =
    outerKind === "planet" ? "outer_planet" : outerKind === "moon" ? "outer_moon" : "belt_cluster";
  const bodyId = nextUniqueOuterBodyId(next, opts.id || fallbackStem);

  const def: JsonObject = {
    outer_kind: outerKind,
    orbit_au: orbitAu,
    period_days: periodDays,
    phase_deg_at_epoch: Number(phaseDeg.toFixed(3)),
    epoch_ic: DEFAULT_EPOCH_IC,
    radius_km: radiusKm,
    surface_mg: surfaceMg,
  };
  setCircularOrbit(def);
  if (parent) {
    def.parent = parent;
  }
  if (outerKind === "asteroid_cluster") {
    const parentAu = parent ? (PARENT_ORBIT_AU[parent] ?? 0) : 0;
    const helioAu = parent ? parentAu + orbitAu : orbitAu;
    def.zone = opts.zone === "core" || opts.zone === "frontier" ? opts.zone : helioAu < 3.0 ? "core" : "frontier";
    def.ore_families = ["ice_ore", "metal_ore"];
    def.spectral_classes = ["c_type", "s_type"];
  }

  entries[bodyId] = { kind: "body", def };
  return { doc: next, bodyId };
}

/** Copies a body 15 degrees on. The copy gets one circular orbit, because the table is the first body's own. */
export function duplicateOuterBody(
  doc: JsonValue,
  sourceId: string,
): { doc: JsonValue; bodyId: string } {
  const next = cloneJson(doc);
  const root = asObject(next);
  const entries = asObject(root?.entries);
  const srcEntry = asObject(entries?.[sourceId]);
  if (!entries || !srcEntry || asString(srcEntry.kind) !== "body") {
    return { doc, bodyId: "" };
  }
  const newId = nextUniqueOuterBodyId(next, `${sourceId}_copy`);
  const cloned = cloneJson(srcEntry);
  const def = asObject(cloned.def);
  if (def) {
    const curPhase = asNumber(def.phase_deg_at_epoch, 0);
    def.phase_deg_at_epoch = Number(normalizeAngleDeg(curPhase + 15).toFixed(3));
    setCircularOrbit(def);
  }
  entries[newId] = cloned;
  return { doc: next, bodyId: newId };
}

export function removeOuterBody(
  doc: JsonValue,
  bodyId: string,
): { doc: JsonValue; removed: boolean; error?: string } {
  const root = asObject(doc);
  const entries = asObject(root?.entries);
  if (!entries || !(bodyId in entries)) {
    return { doc, removed: false, error: `Body "${bodyId}" was not found.` };
  }
  const bodyIds: string[] = [];
  const dependents: string[] = [];
  for (const [id, raw] of Object.entries(entries)) {
    const e = asObject(raw);
    if (!e || asString(e.kind) !== "body") continue;
    bodyIds.push(id);
    const d = asObject(e.def);
    if (id !== bodyId && asString(d?.parent) === bodyId) {
      dependents.push(id);
    }
  }
  if (bodyIds.length <= 1) {
    return { doc, removed: false, error: "At least one outer body must remain in the pack." };
  }
  if (dependents.length > 0) {
    return {
      doc,
      removed: false,
      error: `Cannot remove "${bodyId}" while ${dependents.join(", ")} orbit(s) it as parent.`,
    };
  }
  const next = cloneJson(doc);
  const nextEntries = asObject(asObject(next)?.entries);
  if (!nextEntries) return { doc, removed: false };
  delete nextEntries[bodyId];
  return { doc: next, removed: true };
}

export function updateOuterBodyMetadata(
  doc: JsonValue,
  bodyId: string,
  patch: {
    outerKind?: string;
    parent?: string | null;
    orbitAu?: number;
    periodDays?: number;
    phaseDegAtEpoch?: number;
    radiusKm?: number;
    surfaceMg?: number;
    recalcKeplerPeriod?: boolean;
    zone?: string;
    oreFamilies?: string[];
    spectralClasses?: string[];
  },
): JsonValue {
  const next = cloneJson(doc);
  const root = asObject(next);
  const entries = asObject(root?.entries);
  const entry = asObject(entries?.[bodyId]);
  const def = asObject(entry?.def);
  if (!def) return next;

  if (patch.outerKind !== undefined && patch.outerKind.trim()) {
    def.outer_kind = patch.outerKind.trim();
    if (def.outer_kind === "asteroid_cluster") {
      if (!asString(def.zone)) {
        const oa = asNumber(def.orbit_au, 3.2);
        def.zone = oa < 3.0 ? "core" : "frontier";
      }
      if (!Array.isArray(def.ore_families) || def.ore_families.length === 0) {
        def.ore_families = ["ice_ore", "metal_ore"];
      }
      if (!Array.isArray(def.spectral_classes) || def.spectral_classes.length === 0) {
        def.spectral_classes = ["c_type", "s_type"];
      }
    }
  }
  if (patch.parent !== undefined) {
    const trimmed = patch.parent?.trim() ?? "";
    if (trimmed && trimmed !== bodyId) def.parent = trimmed;
    else delete def.parent;
  }
  // The orbit of a body with many rows is what its table says, so these fields only follow it.
  if (asArray(def.elements).length <= 1) {
    const before = [def.orbit_au, def.period_days, def.phase_deg_at_epoch];
    if (patch.orbitAu !== undefined && Number.isFinite(patch.orbitAu) && patch.orbitAu > 0) {
      def.orbit_au = Number(patch.orbitAu.toFixed(5));
    }
    if (patch.recalcKeplerPeriod && !asString(def.parent)) {
      const oa = asNumber(def.orbit_au, 0);
      if (oa > 0) {
        def.period_days = Number((365.256 * Math.pow(oa, 1.5)).toFixed(3));
      }
    }
    if (patch.periodDays !== undefined && Number.isFinite(patch.periodDays) && patch.periodDays > 0) {
      def.period_days = Number(patch.periodDays.toFixed(3));
    }
    if (patch.phaseDegAtEpoch !== undefined && Number.isFinite(patch.phaseDegAtEpoch)) {
      def.phase_deg_at_epoch = Number(normalizeAngleDeg(patch.phaseDegAtEpoch).toFixed(3));
    }
    if (before.some((v, i) => v !== [def.orbit_au, def.period_days, def.phase_deg_at_epoch][i])) {
      setCircularOrbit(def);
    }
  }
  if (patch.radiusKm !== undefined && Number.isFinite(patch.radiusKm)) {
    def.radius_km = Math.max(1, Math.min(MAX_OUTER_RADIUS_KM, Math.round(patch.radiusKm)));
  }
  if (patch.surfaceMg !== undefined && Number.isFinite(patch.surfaceMg)) {
    def.surface_mg = Math.max(1, Math.min(MAX_SURFACE_MG, Math.round(patch.surfaceMg)));
  }
  if (patch.zone !== undefined) {
    def.zone = patch.zone;
  }
  if (patch.oreFamilies !== undefined) {
    def.ore_families = [...patch.oreFamilies];
  }
  if (patch.spectralClasses !== undefined) {
    def.spectral_classes = [...patch.spectralClasses];
  }
  return next;
}

export type OuterBodyPresetId =
  | "main_belt_metallic"
  | "trojan_ice_cluster"
  | "jovian_ice_moon"
  | "kuiper_dwarf_world";

export interface OuterBodyPresetInfo {
  id: OuterBodyPresetId;
  label: string;
  outerKind: "planet" | "moon" | "asteroid_cluster";
  description: string;
}

export const OUTER_BODY_PRESETS: readonly OuterBodyPresetInfo[] = [
  {
    id: "main_belt_metallic",
    label: "Main Belt Metallic Cluster (2.65 AU)",
    outerKind: "asteroid_cluster",
    description: "Core-zone M/S-type metallic & strategic ore belt cluster.",
  },
  {
    id: "trojan_ice_cluster",
    label: "Jupiter Trojan Ice Cluster (5.20 AU)",
    outerKind: "asteroid_cluster",
    description: "Frontier L4 Trojan volatile-rich C-type cluster ahead of Jupiter.",
  },
  {
    id: "jovian_ice_moon",
    label: "Jovian Ice Moon (Jupiter Orbit)",
    outerKind: "moon",
    description: "Galilean-scale icy moon orbiting Jupiter at 3.55d period.",
  },
  {
    id: "kuiper_dwarf_world",
    label: "Kuiper Dwarf World (39.48 AU)",
    outerKind: "planet",
    description: "Deep outer system dwarf world with Keplerian period.",
  },
];

/** Stamp an outer body archetype into `sky/outer_bodies.json`. */
export function stampOuterBodyPreset(
  doc: JsonValue,
  presetId: OuterBodyPresetId,
): { doc: JsonValue; bodyId: string } {
  const presets: Record<
    OuterBodyPresetId,
    {
      id: string;
      outerKind: "planet" | "moon" | "asteroid_cluster";
      parent: string | null;
      orbitAu: number;
      periodDays?: number;
      phaseDegAtEpoch: number;
      radiusKm: number;
      surfaceMg: number;
      zone?: string;
      oreFamilies?: string[];
      spectralClasses?: string[];
    }
  > = {
    main_belt_metallic: {
      id: "main_belt_metallic",
      outerKind: "asteroid_cluster",
      parent: null,
      orbitAu: 2.65,
      phaseDegAtEpoch: 35,
      radiusKm: 320,
      surfaceMg: 1,
      zone: "core",
      oreFamilies: ["metal_ore", "strategic_ore"],
      spectralClasses: ["m_type", "s_type"],
    },
    trojan_ice_cluster: {
      id: "trojan_ice_cluster",
      outerKind: "asteroid_cluster",
      parent: null,
      orbitAu: 5.204,
      periodDays: 4332.406,
      phaseDegAtEpoch: 312.562,
      radiusKm: 600,
      surfaceMg: 1,
      zone: "frontier",
      oreFamilies: ["ice_ore", "carbon_ore"],
      spectralClasses: ["c_type"],
    },
    jovian_ice_moon: {
      id: "jovian_ice_moon",
      outerKind: "moon",
      parent: "jupiter",
      orbitAu: 0.00449,
      periodDays: 3.551,
      phaseDegAtEpoch: 110,
      radiusKm: 1561,
      surfaceMg: 134,
    },
    kuiper_dwarf_world: {
      id: "kuiper_dwarf_world",
      outerKind: "planet",
      parent: null,
      orbitAu: 39.48,
      phaseDegAtEpoch: 240,
      radiusKm: 1188,
      surfaceMg: 63,
    },
  };

  const p = presets[presetId] ?? presets.main_belt_metallic;
  const added = addOuterBody(doc, {
    id: p.id,
    outerKind: p.outerKind,
    parent: p.parent,
    orbitAu: p.orbitAu,
    periodDays: p.periodDays,
    phaseDegAtEpoch: p.phaseDegAtEpoch,
    radiusKm: p.radiusKm,
    surfaceMg: p.surfaceMg,
    zone: p.zone,
  });
  if (!added.bodyId) return added;
  if (p.oreFamilies || p.spectralClasses) {
    return {
      doc: updateOuterBodyMetadata(added.doc, added.bodyId, {
        oreFamilies: p.oreFamilies,
        spectralClasses: p.spectralClasses,
      }),
      bodyId: added.bodyId,
    };
  }
  return added;
}

export interface OuterTransferMatrixRow {
  toId: string;
  outerKind: string;
  zone: string | null;
  distanceAu: number;
  durationDays: number;
  totalDeltaVKms: number;
  drayPropellantNeedT: number;
  exceedsDrayTankage: boolean;
  sameParentSystem: boolean;
}

export interface OuterTransferMatrixReport {
  originId: string;
  dayOffset: number;
  accelMg: number;
  totalDestinations: number;
  withinDrayTankCount: number;
  exceedsDrayTankCount: number;
  nearestBodyId: string | null;
  nearestDurationDays: number;
  farthestBodyId: string | null;
  farthestDurationDays: number;
  rows: OuterTransferMatrixRow[];
}

/** Compute an all-destinations flip-burn transit & Dray 80t propellant reachability matrix from `originId`. */
export function computeOuterTransferMatrix(
  doc: JsonValue,
  originId: string,
  dayOffset: number,
  accelMg: number,
): OuterTransferMatrixReport {
  const report = analyzeOuterBodiesPack(doc);
  const byId = indexBodiesById(report.bodies);
  const origin = byId[originId] ?? report.bodies[0] ?? null;
  if (!origin) {
    return {
      originId,
      dayOffset,
      accelMg,
      totalDestinations: 0,
      withinDrayTankCount: 0,
      exceedsDrayTankCount: 0,
      nearestBodyId: null,
      nearestDurationDays: 0,
      farthestBodyId: null,
      farthestDurationDays: 0,
      rows: [],
    };
  }

  const rows: OuterTransferMatrixRow[] = [];
  for (const dest of report.bodies) {
    if (dest.id === origin.id) continue;
    const est = computeFlipBurnTransit(origin, dest, dayOffset, accelMg, byId);
    rows.push({
      toId: dest.id,
      outerKind: dest.outerKind,
      zone: dest.zone,
      distanceAu: est.distanceAu,
      durationDays: est.durationDays,
      totalDeltaVKms: est.totalDeltaVKms,
      drayPropellantNeedT: est.drayPropellantNeedT,
      exceedsDrayTankage: est.exceedsDrayTankage,
      sameParentSystem: est.sameParentSystem,
    });
  }

  rows.sort((a, b) => a.durationDays - b.durationDays || a.toId.localeCompare(b.toId));
  const withinDrayTankCount = rows.filter((r) => !r.exceedsDrayTankage).length;
  const exceedsDrayTankCount = rows.length - withinDrayTankCount;
  const nearest = rows[0] ?? null;
  const farthest = rows[rows.length - 1] ?? null;

  return {
    originId: origin.id,
    dayOffset,
    accelMg,
    totalDestinations: rows.length,
    withinDrayTankCount,
    exceedsDrayTankCount,
    nearestBodyId: nearest ? nearest.toId : null,
    nearestDurationDays: nearest ? nearest.durationDays : 0,
    farthestBodyId: farthest ? farthest.toId : null,
    farthestDurationDays: farthest ? farthest.durationDays : 0,
    rows,
  };
}

export type ExpeditionFeasibilityVerdict = "single_tank" | "refuel_viable" | "infeasible";

export interface OuterExpeditionLeg {
  legIndex: number;
  fromId: string;
  toId: string;
  departDay: number;
  arrivalDay: number;
  distanceAu: number;
  durationDays: number;
  totalDeltaVKms: number;
  propellantNeedT: number;
  refueledAtDeparture: boolean;
  refueledMassT: number;
  fuelRemainingAfterT: number;
  exceedsSingleTank: boolean;
  strandedBeforeRefuel: boolean;
}

export interface OuterExpeditionPlan {
  waypoints: string[];
  startDayOffset: number;
  accelMg: number;
  dwellDaysPerStop: number;
  tankageT: number;
  legs: OuterExpeditionLeg[];
  totalDistanceAu: number;
  totalFlightDays: number;
  totalDwellDays: number;
  totalMissionDays: number;
  totalDeltaVKms: number;
  totalPropellantT: number;
  refuelStopCount: number;
  refuelStopIds: string[];
  strandedLegCount: number;
  exceedsTankLegCount: number;
  oresSampled: string[];
  feasibilityVerdict: ExpeditionFeasibilityVerdict;
  expeditionScore: number;
}

function round1AwayOuter(v: number): number {
  return v >= 0 ? Math.floor(v * 10 + 0.5) / 10 : -Math.floor(-v * 10 + 0.5) / 10;
}

function round2AwayOuter(v: number): number {
  return v >= 0 ? Math.floor(v * 100 + 0.5) / 100 : -Math.floor(-v * 100 + 0.5) / 100;
}

function canBodyRefuelExpedition(body: EphemerisBodySummary, isOriginDepot: boolean): boolean {
  return (
    isOriginDepot ||
    body.outerKind === "planet" ||
    body.oreFamilies.includes("ice_ore")
  );
}

/**
 * Simulate a multi-stop outer-system expedition across moving-epoch ephemeris positions,
 * tracking Dray propellant burn, ISRU/depot refueling stops, dwell days, and feasibility.
 */
export function planOuterExpedition(
  doc: JsonValue,
  waypoints: readonly string[],
  startDayOffset = 0,
  accelMg = 500,
  dwellDaysPerStop = 1.0,
  tankageT = DRAY_TANKAGE_T,
): OuterExpeditionPlan {
  const report = analyzeOuterBodiesPack(doc);
  const byId = indexBodiesById(report.bodies);
  const safeTank = Math.max(1, tankageT);
  const safeDwell = Math.max(0, dwellDaysPerStop);

  const validIds: string[] = [];
  for (const rawId of waypoints) {
    const id = rawId.trim();
    if (!id || !byId[id]) continue;
    if (validIds.length > 0 && validIds[validIds.length - 1] === id) continue;
    validIds.push(id);
  }

  const oreSet = new Set<string>();
  for (const id of validIds) {
    for (const ore of byId[id]!.oreFamilies) oreSet.add(ore);
  }
  const oresSampled = [...oreSet].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));

  if (validIds.length < 2) {
    return {
      waypoints: validIds,
      startDayOffset,
      accelMg,
      dwellDaysPerStop: safeDwell,
      tankageT: safeTank,
      legs: [],
      totalDistanceAu: 0,
      totalFlightDays: 0,
      totalDwellDays: 0,
      totalMissionDays: 0,
      totalDeltaVKms: 0,
      totalPropellantT: 0,
      refuelStopCount: 0,
      refuelStopIds: [],
      strandedLegCount: 0,
      exceedsTankLegCount: 0,
      oresSampled,
      feasibilityVerdict: "single_tank",
      expeditionScore: 100,
    };
  }

  const legs: OuterExpeditionLeg[] = [];
  const refuelStopIds: string[] = [];
  let currentDay = startDayOffset;
  let fuelRemainingT = safeTank;
  let totalDistanceAu = 0;
  let totalFlightDays = 0;
  let totalDeltaVKms = 0;
  let totalPropellantT = 0;
  let refuelStopCount = 0;
  let strandedLegCount = 0;
  let exceedsTankLegCount = 0;

  for (let i = 0; i < validIds.length - 1; i++) {
    const fromBody = byId[validIds[i]!]!;
    const toBody = byId[validIds[i + 1]!]!;
    const est = computeFlipBurnTransit(fromBody, toBody, currentDay, accelMg, byId);
    const needT = est.drayPropellantNeedT;
    const exceedsSingleTank = needT > safeTank;
    let refueledAtDeparture = false;
    let refueledMassT = 0;
    let strandedBeforeRefuel = false;

    if (exceedsSingleTank) {
      exceedsTankLegCount++;
      fuelRemainingT = 0;
    } else if (fuelRemainingT + 1e-9 < needT) {
      if (canBodyRefuelExpedition(fromBody, i === 0)) {
        refueledAtDeparture = true;
        refueledMassT = round1AwayOuter(safeTank - fuelRemainingT);
        fuelRemainingT = round1AwayOuter(Math.max(0, safeTank - needT));
        refuelStopCount++;
        refuelStopIds.push(fromBody.id);
      } else {
        strandedBeforeRefuel = true;
        strandedLegCount++;
        fuelRemainingT = 0;
      }
    } else {
      fuelRemainingT = round1AwayOuter(Math.max(0, fuelRemainingT - needT));
    }

    const departDay = round1AwayOuter(currentDay);
    const arrivalDay = round1AwayOuter(currentDay + est.durationDays);
    legs.push({
      legIndex: i,
      fromId: fromBody.id,
      toId: toBody.id,
      departDay,
      arrivalDay,
      distanceAu: est.distanceAu,
      durationDays: est.durationDays,
      totalDeltaVKms: est.totalDeltaVKms,
      propellantNeedT: needT,
      refueledAtDeparture,
      refueledMassT,
      fuelRemainingAfterT: fuelRemainingT,
      exceedsSingleTank,
      strandedBeforeRefuel,
    });

    totalDistanceAu += est.distanceAu;
    totalFlightDays += est.durationDays;
    totalDeltaVKms += est.totalDeltaVKms;
    totalPropellantT += needT;
    currentDay += est.durationDays + (i < validIds.length - 2 ? safeDwell : 0);
  }

  const totalDwellDays = round1AwayOuter(Math.max(0, validIds.length - 2) * safeDwell);
  const roundedFlight = round1AwayOuter(totalFlightDays);
  const totalMissionDays = round1AwayOuter(roundedFlight + totalDwellDays);
  const feasibilityVerdict: ExpeditionFeasibilityVerdict =
    exceedsTankLegCount > 0 || strandedLegCount > 0
      ? "infeasible"
      : refuelStopCount > 0
        ? "refuel_viable"
        : "single_tank";

  const expeditionScore = Math.max(
    0,
    Math.min(
      100,
      100 -
        exceedsTankLegCount * 40 -
        strandedLegCount * 35 -
        refuelStopCount * 8 -
        (totalMissionDays > 120 ? 10 : 0),
    ),
  );

  return {
    waypoints: validIds,
    startDayOffset,
    accelMg,
    dwellDaysPerStop: safeDwell,
    tankageT: safeTank,
    legs,
    totalDistanceAu: round2AwayOuter(totalDistanceAu),
    totalFlightDays: roundedFlight,
    totalDwellDays,
    totalMissionDays,
    totalDeltaVKms: round1AwayOuter(totalDeltaVKms),
    totalPropellantT: round1AwayOuter(totalPropellantT),
    refuelStopCount,
    refuelStopIds,
    strandedLegCount,
    exceedsTankLegCount,
    oresSampled,
    feasibilityVerdict,
    expeditionScore,
  };
}

/**
 * Automatically plan a greedy nearest-neighbor round-trip mining survey circuit
 * visiting up to `maxStops` ore-bearing outer bodies starting and returning to `originId`.
 */
export function planFrontierMiningCircuit(
  doc: JsonValue,
  originId: string,
  startDayOffset = 0,
  accelMg = 500,
  maxStops = 3,
  dwellDaysPerStop = 1.0,
  tankageT = DRAY_TANKAGE_T,
): OuterExpeditionPlan {
  const report = analyzeOuterBodiesPack(doc);
  const byId = indexBodiesById(report.bodies);
  const origin = byId[originId] ?? report.bodies[0] ?? null;
  if (!origin) {
    return planOuterExpedition(doc, [], startDayOffset, accelMg, dwellDaysPerStop, tankageT);
  }

  const candidates = report.bodies.filter((b) => b.id !== origin.id && b.oreFamilies.length > 0);
  const visited = new Set<string>([origin.id]);
  const route: string[] = [origin.id];
  const stopLimit = Math.max(1, Math.floor(maxStops));
  let cur = origin;
  let curDay = startDayOffset;

  while (route.length - 1 < stopLimit) {
    let bestCand: EphemerisBodySummary | null = null;
    let bestDur = Infinity;
    for (const cand of candidates) {
      if (visited.has(cand.id)) continue;
      const est = computeFlipBurnTransit(cur, cand, curDay, accelMg, byId);
      if (
        est.durationDays < bestDur - 1e-9 ||
        (Math.abs(est.durationDays - bestDur) <= 1e-9 && bestCand && cand.id < bestCand.id)
      ) {
        bestDur = est.durationDays;
        bestCand = cand;
      }
    }
    if (!bestCand) break;
    route.push(bestCand.id);
    visited.add(bestCand.id);
    curDay += bestDur + Math.max(0, dwellDaysPerStop);
    cur = bestCand;
  }

  if (route.length > 1) {
    route.push(origin.id);
  }
  return planOuterExpedition(doc, route, startDayOffset, accelMg, dwellDaysPerStop, tankageT);
}

export type OuterBodiesReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface OuterBodiesReadinessReport {
  bodyCount: number;
  planetCount: number;
  moonCount: number;
  clusterCount: number;
  coreClusterCount: number;
  frontierClusterCount: number;
  coveredOreFamilies: string[];
  missingOreFamilies: string[];
  coveredSpectralClasses: string[];
  missingSpectralClasses: string[];
  schemaErrorCount: number;
  schemaWarningCount: number;
  coverageGapCount: number;
  totalErrorCount: number;
  totalWarningCount: number;
  autoFixableCount: number;
  anchorBodyId: string | null;
  reachableEconomyCount: number;
  totalTransferDestinations: number;
  miningCircuitFeasibility: ExpeditionFeasibilityVerdict;
  miningCircuitScore: number;
  readinessScore: number;
  readinessGrade: OuterBodiesReadinessGrade;
  readyForRelease: boolean;
  findings: OuterBodyAuditFinding[];
}

export interface OuterBodiesHealResult {
  doc: JsonValue;
  repairedParents: number;
  repairedOrbitsAndPeriods: number;
  repairedElements: number;
  repairedMetadata: number;
  totalChanges: number;
  beforeReadiness: OuterBodiesReadinessReport;
  afterReadiness: OuterBodiesReadinessReport;
}

function round3AwayOuter(v: number): number {
  return v >= 0 ? Math.floor(v * 1000 + 0.5) / 1000 : -Math.floor(-v * 1000 + 0.5) / 1000;
}

function outerBodiesGrade(score: number): OuterBodiesReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function compareOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * Advice on an outer bodies pack: what the server's loader refuses, belt ore and spectral class
 * coverage, and what a Dray can reach. Only the server says that a pack is ready.
 */
export function analyzeOuterBodiesReadiness(doc: JsonValue): OuterBodiesReadinessReport {
  const report = analyzeOuterBodiesPack(doc);
  const audit = auditOuterBodiesPack(doc);

  let coreClusterCount = 0;
  let frontierClusterCount = 0;
  const oreSeen = new Set<string>();
  const specSeen = new Set<string>();
  const knownOres = new Set<string>(KNOWN_ORE_FAMILIES);
  const knownSpectrals = new Set<string>(KNOWN_SPECTRAL_CLASSES);

  for (const b of report.bodies) {
    if (b.outerKind === "asteroid_cluster") {
      if (b.zone === "core") coreClusterCount++;
      else if (b.zone === "frontier") frontierClusterCount++;
      for (const ore of b.oreFamilies) {
        if (knownOres.has(ore)) oreSeen.add(ore);
      }
      for (const sp of b.spectralClasses) {
        if (knownSpectrals.has(sp)) specSeen.add(sp);
      }
    }
  }

  const coveredOreFamilies = KNOWN_ORE_FAMILIES.filter((o) => oreSeen.has(o));
  const missingOreFamilies = KNOWN_ORE_FAMILIES.filter((o) => !oreSeen.has(o));
  const coveredSpectralClasses = KNOWN_SPECTRAL_CLASSES.filter((s) => specSeen.has(s));
  const missingSpectralClasses = KNOWN_SPECTRAL_CLASSES.filter((s) => !specSeen.has(s));

  const findings: OuterBodyAuditFinding[] = [...audit.findings];
  let penalty = audit.errorCount * 18 + audit.warningCount * 7;
  let coverageGapCount = 0;

  if (report.bodies.length === 0) {
    findings.push({
      code: "EMPTY_OUTER_BODIES_PACK",
      severity: "error",
      bodyId: "(pack)",
      message: "Outer bodies pack has no authored bodies.",
    });
    penalty += 60;
    coverageGapCount++;
  } else {
    if (report.planetCount === 0) {
      findings.push({
        code: "MISSING_PLANET_ANCHOR",
        severity: "warning",
        bodyId: "(pack)",
        message: "Pack has no outer planet anchor authored.",
      });
      penalty += 8;
      coverageGapCount++;
    }
    if (report.moonCount === 0) {
      findings.push({
        code: "MISSING_MOON_ANCHOR",
        severity: "warning",
        bodyId: "(pack)",
        message: "Pack has no outer moon authored.",
      });
      penalty += 8;
      coverageGapCount++;
    }
    if (coreClusterCount === 0) {
      findings.push({
        code: "MISSING_CORE_CLUSTER",
        severity: "warning",
        bodyId: "(pack)",
        message: "Pack has no core-zone asteroid cluster authored.",
      });
      penalty += 10;
      coverageGapCount++;
    }
    if (frontierClusterCount === 0) {
      findings.push({
        code: "MISSING_FRONTIER_CLUSTER",
        severity: "warning",
        bodyId: "(pack)",
        message: "Pack has no frontier-zone asteroid cluster authored.",
      });
      penalty += 10;
      coverageGapCount++;
    }
    for (const ore of missingOreFamilies) {
      findings.push({
        code: "MISSING_ORE_FAMILY_COVERAGE",
        severity: "warning",
        bodyId: "(pack)",
        message: `No asteroid cluster in the pack yields canonical ore family '${ore}'.`,
      });
      penalty += 7;
      coverageGapCount++;
    }
    for (const sp of missingSpectralClasses) {
      findings.push({
        code: "MISSING_SPECTRAL_CLASS_COVERAGE",
        severity: "warning",
        bodyId: "(pack)",
        message: `No asteroid cluster in the pack carries spectral class '${sp}'.`,
      });
      penalty += 5;
      coverageGapCount++;
    }
  }

  const totalErrorCount = findings.filter((f) => f.severity === "error").length;
  const totalWarningCount = findings.filter((f) => f.severity === "warning").length;
  const defs = bodyDefs(doc);
  const autoFixableCount = audit.findings.filter(
    (f) =>
      HEALED_CODES.includes(f.code) &&
      hasKnownKind(defs.get(f.bodyId)) &&
      (f.code !== "NESTED_MOON_PARENT" || planetAbove(defs, f.bodyId) !== ""),
  ).length;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const readinessGrade = outerBodiesGrade(readinessScore);
  const readyForRelease = totalErrorCount === 0 && readinessScore >= 85;

  const anchorBody =
    report.bodies.find((b) => b.outerKind === "asteroid_cluster" && b.zone === "core") ??
    report.bodies.find((b) => b.outerKind === "asteroid_cluster") ??
    report.bodies[0] ??
    null;
  const anchorBodyId = anchorBody ? anchorBody.id : null;

  let reachableEconomyCount = 0;
  let totalTransferDestinations = 0;
  let miningCircuitFeasibility: ExpeditionFeasibilityVerdict = "single_tank";
  let miningCircuitScore = 100;

  if (anchorBody && report.bodies.length >= 2) {
    const matrix = computeOuterTransferMatrix(doc, anchorBody.id, 0, 100);
    reachableEconomyCount = matrix.withinDrayTankCount;
    totalTransferDestinations = matrix.totalDestinations;
    const circuit = planFrontierMiningCircuit(doc, anchorBody.id, 0, 100, 3);
    miningCircuitFeasibility = circuit.feasibilityVerdict;
    miningCircuitScore = circuit.expeditionScore;
  }

  return {
    bodyCount: report.bodies.length,
    planetCount: report.planetCount,
    moonCount: report.moonCount,
    clusterCount: report.clusterCount,
    coreClusterCount,
    frontierClusterCount,
    coveredOreFamilies,
    missingOreFamilies,
    coveredSpectralClasses,
    missingSpectralClasses,
    schemaErrorCount: audit.errorCount,
    schemaWarningCount: audit.warningCount,
    coverageGapCount,
    totalErrorCount,
    totalWarningCount,
    autoFixableCount,
    anchorBodyId,
    reachableEconomyCount,
    totalTransferDestinations,
    miningCircuitFeasibility,
    miningCircuitScore,
    readinessScore,
    readinessGrade,
    readyForRelease,
    findings,
  };
}

/**
 * The findings that the heal mends, on a body whose kind is known. A row out of range has no value to put in
 * its place, and nor has an unknown parent.
 */
const HEALED_CODES = [
  "NON_POSITIVE_ORBIT",
  "NON_POSITIVE_PERIOD",
  "NESTED_MOON_PARENT",
  "RADIUS_OUT_OF_BOUNDS",
  "GRAVITY_OUT_OF_BOUNDS",
  "EMPTY_ELEMENTS_TABLE",
  "MISSING_EPOCH_IC",
  "NON_MONOTONIC_ELEMENTS",
  "ELEMENTS_DISAGREE",
];

function bodyDefs(doc: JsonValue): Map<string, JsonObject> {
  const entries = asObject(asObject(doc)?.entries) ?? {};
  const defs = new Map<string, JsonObject>();
  for (const id of Object.keys(entries).sort(compareOrdinal)) {
    const entry = asObject(entries[id]);
    const def = asObject(entry?.def);
    if (def && asString(entry?.kind) === "body") defs.set(id, def);
  }
  return defs;
}

function hasKnownKind(def: JsonObject | undefined): boolean {
  return (KNOWN_OUTER_KINDS as readonly string[]).includes(asString(def?.outer_kind));
}

/** The known planet that a moon's moon goes round in the end, or "" when there is none. */
function planetAbove(defs: Map<string, JsonObject>, id: string): string {
  const top = asString(defs.get(asString(defs.get(id)?.parent))?.parent);
  const known = defs.has(top) ? !asString(defs.get(top)!.parent) : PARENTS_OUTSIDE_THE_PACK.includes(top);
  return known && top !== id ? top : "";
}

/**
 * Changes only what the server's loader refuses (Q-53-21). A summary that disagrees with its
 * elements table takes the table's numbers, and an empty table becomes one circular orbit. A moon of a
 * moon goes to that moon's own planet. A parent that nobody knows stays as the author wrote it. So does a
 * whole body of an unknown kind, because the figures that fit it depend on the kind.
 */
export function healOuterBodiesPack(doc: JsonValue): OuterBodiesHealResult {
  const beforeReadiness = analyzeOuterBodiesReadiness(doc);
  const next = cloneJson(doc);
  let repairedParents = 0;
  let repairedOrbitsAndPeriods = 0;
  let repairedElements = 0;
  let repairedMetadata = 0;

  const defs = bodyDefs(next);
  for (const [id, def] of defs) {
    if (!hasKnownKind(def)) continue;
    const planet = planetAbove(defs, id);
    if (planet) {
      def.parent = planet;
      repairedParents++;
    }
  }

  for (const def of defs.values()) {
    if (!hasKnownKind(def)) continue;
    const kind = asString(def.outer_kind);
    const radiusKm = asNumber(def.radius_km, 0);
    if (radiusKm < 1 || radiusKm > MAX_OUTER_RADIUS_KM) {
      def.radius_km =
        radiusKm >= 1 ? MAX_OUTER_RADIUS_KM : kind === "asteroid_cluster" ? 500 : kind === "moon" ? 1500 : 20000;
      repairedMetadata++;
    }
    const surfaceMg = asNumber(def.surface_mg, 0);
    if (surfaceMg < 1 || surfaceMg > MAX_SURFACE_MG) {
      def.surface_mg =
        surfaceMg >= 1 ? MAX_SURFACE_MG : kind === "asteroid_cluster" ? 1 : kind === "moon" ? 100 : 900;
      repairedMetadata++;
    }

    const rows = asArray(def.elements).filter((row) => typeof asArray(row)[0] === "number") as number[][];
    const ascending = [...rows]
      .sort((a, b) => a[0]! - b[0]!)
      .filter((row, i, all) => i === 0 || row[0] !== all[i - 1]![0]);
    if (JSON.stringify(ascending) !== JSON.stringify(asArray(def.elements))) {
      def.elements = ascending;
      repairedElements++;
    }
    if (typeof def.epoch_ic !== "number") {
      def.epoch_ic = ascending[0]?.[0] ?? DEFAULT_EPOCH_IC;
      repairedElements++;
    }

    for (const d of orbitDisagreements(def)) {
      def[d.field] = d.table;
      repairedOrbitsAndPeriods++;
    }
    const orbitAu = asNumber(def.orbit_au, 0);
    if (orbitAu <= 0 || orbitAu > 100_000) {
      def.orbit_au = orbitAu > 0 ? 40 : kind === "moon" ? 0.008 : kind === "planet" ? 14 : 3.2;
      repairedOrbitsAndPeriods++;
    }
    const periodDays = asNumber(def.period_days, 0);
    if (periodDays <= 0 || periodDays > 1_000_000_000) {
      def.period_days = asString(def.parent)
        ? 7.2
        : round3AwayOuter(365.256 * Math.pow(asNumber(def.orbit_au, 0), 1.5));
      repairedOrbitsAndPeriods++;
    }
    if (ascending.length === 0) {
      setCircularOrbit(def);
      repairedElements++;
    }
  }

  return {
    doc: next,
    repairedParents,
    repairedOrbitsAndPeriods,
    repairedElements,
    repairedMetadata,
    totalChanges: repairedParents + repairedOrbitsAndPeriods + repairedElements + repairedMetadata,
    beforeReadiness,
    afterReadiness: analyzeOuterBodiesReadiness(next),
  };
}
