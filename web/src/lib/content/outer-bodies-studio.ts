// Pure DOM-free Outer Bodies Orbital Ephemeris Analyzer, Heliocentric/Moon
// Orrery Layout, Brachistochrone Flip-Burn Transit Calculator, and Asteroid
// Cluster Metadata Editor for Content Studio (PR 30).
import type { JsonValue } from "../proto";

export const KNOWN_ORE_FAMILIES = [
  "ice_ore",
  "carbon_ore",
  "metal_ore",
  "strategic_ore",
] as const;

export const KNOWN_SPECTRAL_CLASSES = ["c_type", "s_type", "m_type"] as const;

export const AU_METERS = 149_597_870_700;
export const STANDARD_G_MS2 = 9.80665;

export const PARENT_ORBIT_AU: Record<string, number> = {
  mars: 1.524,
  ceres: 2.767,
  jupiter: 5.204,
  saturn: 9.582,
  uranus: 19.201,
  neptune: 30.047,
};

export interface EphemerisBodySummary {
  id: string;
  outerKind: string;
  parent: string | null;
  orbitAu: number;
  heliocentricAu: number;
  periodDays: number;
  phaseDegAtEpoch: number;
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

    const parentAu = parent ? (PARENT_ORBIT_AU[parent] ?? 0) : 0;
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
): { xAu: number; yAu: number; angleDeg: number } {
  const meanMotionDegDay = body.periodDays > 0 ? 360 / body.periodDays : 0;
  const angleDeg =
    (((body.phaseDegAtEpoch + meanMotionDegDay * dayOffset) % 360) + 360) % 360;
  const rad = (angleDeg * Math.PI) / 180;
  const r = body.heliocentricAu;
  return {
    xAu: r * Math.cos(rad),
    yAu: r * Math.sin(rad),
    angleDeg: Number(angleDeg.toFixed(1)),
  };
}

export function computeFlipBurnTransit(
  from: EphemerisBodySummary,
  to: EphemerisBodySummary,
  dayOffset: number,
  accelMg: number,
): TransitEstimate {
  const p1 = bodyPositionAuAtDay(from, dayOffset);
  const p2 = bodyPositionAuAtDay(to, dayOffset);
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

  let synodicPeriodDays: number | null = null;
  if (
    !from.parent &&
    !to.parent &&
    from.periodDays > 0 &&
    to.periodDays > 0 &&
    Math.abs(from.periodDays - to.periodDays) > 0.01
  ) {
    synodicPeriodDays = Number(
      Math.abs(1 / (1 / from.periodDays - 1 / to.periodDays)).toFixed(1),
    );
  }

  return {
    fromId: from.id,
    toId: to.id,
    distanceAu: Number(distanceAu.toFixed(3)),
    distanceMkm: Number(((distanceM / 1e9)).toFixed(1)),
    accelMg: safeAccelMg,
    durationDays: Number(durationDays.toFixed(2)),
    peakVelocityKms: Number(peakVelocityKms.toFixed(1)),
    totalDeltaVKms: Number(totalDeltaVKms.toFixed(1)),
    synodicPeriodDays,
  };
}

export function updateOuterBodyMetadata(
  doc: JsonValue,
  bodyId: string,
  patch: {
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
