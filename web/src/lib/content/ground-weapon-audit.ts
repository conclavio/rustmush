// Ground Weapon Ballistics, Thermal Cadence & Loader-Bound Auditor (doc 16 §3.5, doc 49 CC.2/CC.3, doc 48e G13).
// Mirrors `crates/tacsim/src/definitions/weapon.rs` loader checks with 1-click deterministic repair.
import type { JsonValue } from "$lib/proto";

export const WEAPON_CYCLE_FLOOR_MS = 5_000;
export const WEAPON_MAX_CYCLE_MS = 3_600_000;
export const WEAPON_MAX_RANGE_CM = 10_000_000;
export const WEAPON_MAX_BANDS = 8;
export const WEAPON_MAX_DISPERSION_MRAD = 10_000;
export const WEAPON_MAX_BURST_ROUNDS = 1_000;
export const WEAPON_MAX_MUZZLE_SPEED_CMS = 3_000_000_000;
export const WEAPON_MAX_HEAT_PER_SHOT = 100_000;
export const STANDARD_HEAT_CEILING = 60;
export const STANDARD_DISSIPATION_PER_MIN = 120;
export const PROVING_GROUND_DIAGONAL_M = 2_560;
export const ENGAGED_PULSE_MS = 500;

const STANDARD_AMMO_LOADS: Record<string, number> = {
  "tacsim.ammunition.he_105": 24,
  "tacsim.ammunition.ap_30": 120,
  "tacsim.ammunition.ball_762": 600,
  "tacsim.ammunition.laser_charge": 500,
  "tacsim.ammunition.missile_round": 4,
};

export type GroundWeaponFindingCode =
  | "INVALID_DELIVERY_KIND"
  | "CYCLE_BELOW_CC2_FLOOR"
  | "AUTOMATIC_DEFENCE_REFUSED"
  | "BEAM_NONZERO_MUZZLE"
  | "DIRECT_INVALID_MUZZLE"
  | "INVALID_BAND_COUNT"
  | "BANDS_NOT_ASCENDING"
  | "INVALID_BAND_DISPERSION"
  | "INVALID_BURST_ROUNDS"
  | "EXCESSIVE_HEAT_PER_SHOT"
  | "MISSING_AMMUNITION_ID"
  | "SINGLE_PULL_OVERHEAT";

export interface GroundWeaponFinding {
  severity: "error" | "warning";
  code: GroundWeaponFindingCode;
  message: string;
}

export interface GroundWeaponAuditReport {
  delivery: "direct" | "beam";
  cycleMs: number;
  engagedPulsesPerCycle: number;
  burstRounds: number;
  pullsPerMinute: number;
  roundsPerMinute: number;
  muzzleSpeedMps: number;
  maxRangeM: number;
  arenaDiagonalPct: number;
  flightTime600mS: number | null;
  flightTimeMaxS: number | null;
  heatPerShot: number;
  heatPerPull: number;
  heatPerMinute: number;
  shotsToLockout: number | null;
  thermalSustainable: boolean;
  standardLoadRounds: number | null;
  sustainedFireMin: number | null;
  errorCount: number;
  warningCount: number;
  healthScore: number;
  findings: GroundWeaponFinding[];
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return value && typeof value === "object" && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

export function auditGroundWeaponDef(def: JsonValue | null): GroundWeaponAuditReport {
  const obj = asRecord(def) ?? {};
  const hasExplicitDelivery = obj.delivery !== undefined;
  const rawDelivery = typeof obj.delivery === "string" ? obj.delivery.trim() : "";
  const delivery: "direct" | "beam" = rawDelivery === "beam" ? "beam" : "direct";
  const cycleMs = Number(obj.cycle_ms ?? 0);
  const burstRounds = Number(obj.burst_rounds ?? 0);
  const muzzleSpeedCms = Number(obj.muzzle_speed_cms ?? 0);
  const heatPerShot = Number(obj.heat_per_shot ?? 0);
  const ammunition = String(obj.ammunition ?? "").trim();
  const automaticDefence = Boolean(obj.automatic_defence);
  const rawBands = Array.isArray(obj.bands) ? obj.bands : [];

  const findings: GroundWeaponFinding[] = [];

  if (hasExplicitDelivery && rawDelivery !== "direct" && rawDelivery !== "beam") {
    findings.push({
      severity: "error",
      code: "INVALID_DELIVERY_KIND",
      message: `delivery (${String(obj.delivery)}) must be "direct" or "beam".`,
    });
  }

  if (!Number.isFinite(cycleMs) || cycleMs < WEAPON_CYCLE_FLOOR_MS || cycleMs > WEAPON_MAX_CYCLE_MS) {
    findings.push({
      severity: "error",
      code: "CYCLE_BELOW_CC2_FLOOR",
      message: `cycle_ms (${cycleMs} ms) must be within ${WEAPON_CYCLE_FLOOR_MS}..${WEAPON_MAX_CYCLE_MS} ms (Doc 49 CC.2 floor).`,
    });
  }
  if (automaticDefence) {
    findings.push({
      severity: "error",
      code: "AUTOMATIC_DEFENCE_REFUSED",
      message: "automatic_defence is refused on ground mounts (Doc 48e kernel G13).",
    });
  }
  if (delivery === "beam" && muzzleSpeedCms !== 0) {
    findings.push({
      severity: "error",
      code: "BEAM_NONZERO_MUZZLE",
      message: `beam weapons arrive instantaneously and require muzzle_speed_cms = 0 (found ${muzzleSpeedCms}).`,
    });
  }
  if (
    delivery === "direct" &&
    (!Number.isFinite(muzzleSpeedCms) ||
      muzzleSpeedCms <= 0 ||
      muzzleSpeedCms > WEAPON_MAX_MUZZLE_SPEED_CMS)
  ) {
    findings.push({
      severity: "error",
      code: "DIRECT_INVALID_MUZZLE",
      message: `direct weapons require muzzle_speed_cms in 1..${WEAPON_MAX_MUZZLE_SPEED_CMS} (found ${muzzleSpeedCms}).`,
    });
  }
  if (
    !Number.isFinite(burstRounds) ||
    burstRounds < 1 ||
    burstRounds > WEAPON_MAX_BURST_ROUNDS
  ) {
    findings.push({
      severity: "error",
      code: "INVALID_BURST_ROUNDS",
      message: `burst_rounds (${burstRounds}) must be in 1..${WEAPON_MAX_BURST_ROUNDS}.`,
    });
  }
  if (!Number.isFinite(heatPerShot) || heatPerShot < 0 || heatPerShot > WEAPON_MAX_HEAT_PER_SHOT) {
    findings.push({
      severity: "error",
      code: "EXCESSIVE_HEAT_PER_SHOT",
      message: `heat_per_shot (${heatPerShot}) must be in 0..${WEAPON_MAX_HEAT_PER_SHOT}.`,
    });
  }
  if (!ammunition) {
    findings.push({
      severity: "error",
      code: "MISSING_AMMUNITION_ID",
      message: "Weapon definition must reference an ammunition entry id.",
    });
  }

  let maxRangeCm = 0;
  if (rawBands.length === 0 || rawBands.length > WEAPON_MAX_BANDS) {
    findings.push({
      severity: "error",
      code: "INVALID_BAND_COUNT",
      message: `Weapon must declare 1..${WEAPON_MAX_BANDS} range bands (found ${rawBands.length}).`,
    });
  } else {
    let prevCm = 0;
    let ascendingBroken = false;
    let dispersionBroken = false;
    for (const raw of rawBands) {
      const b = asRecord(raw);
      const rCm = Number(b?.max_range_cm ?? 0);
      const disp = Number(b?.dispersion_mrad ?? 0);
      if (Number.isFinite(rCm) && rCm > maxRangeCm) maxRangeCm = rCm;
      if (!Number.isFinite(rCm) || rCm <= prevCm || rCm > WEAPON_MAX_RANGE_CM) {
        ascendingBroken = true;
      }
      if (!Number.isFinite(disp) || disp < 1 || disp > WEAPON_MAX_DISPERSION_MRAD) {
        dispersionBroken = true;
      }
      if (Number.isFinite(rCm)) prevCm = rCm;
    }
    if (ascendingBroken) {
      findings.push({
        severity: "error",
        code: "BANDS_NOT_ASCENDING",
        message: `Range bands must strictly ascend and stay <= ${WEAPON_MAX_RANGE_CM} cm.`,
      });
    }
    if (dispersionBroken) {
      findings.push({
        severity: "error",
        code: "INVALID_BAND_DISPERSION",
        message: `Each range band dispersion_mrad must be in 1..${WEAPON_MAX_DISPERSION_MRAD}.`,
      });
    }
  }

  const safeCycle = Math.max(1, Number.isFinite(cycleMs) && cycleMs > 0 ? cycleMs : WEAPON_CYCLE_FLOOR_MS);
  const safeBurst = Math.max(1, Number.isFinite(burstRounds) && burstRounds > 0 ? burstRounds : 1);
  const safeHeat = Math.max(0, Number.isFinite(heatPerShot) ? heatPerShot : 0);
  const safeMuzzle = Number.isFinite(muzzleSpeedCms) ? Math.max(0, muzzleSpeedCms) : 0;

  const engagedPulsesPerCycle = Math.round((safeCycle / ENGAGED_PULSE_MS) * 10) / 10;
  const pullsPerMinute = Math.round((60_000 / safeCycle) * 10) / 10;
  const roundsPerMinute = Math.round(pullsPerMinute * safeBurst * 10) / 10;
  const muzzleSpeedMps = Math.round((safeMuzzle / 100) * 10) / 10;
  const maxRangeM = Math.round(maxRangeCm / 100);
  const arenaDiagonalPct = Math.min(999, Math.round((maxRangeM / PROVING_GROUND_DIAGONAL_M) * 100));
  const flightTime600mS =
    delivery === "beam"
      ? 0
      : safeMuzzle > 0
        ? Math.round((60_000 / safeMuzzle) * 100) / 100
        : null;
  const flightTimeMaxS =
    delivery === "beam"
      ? 0
      : safeMuzzle > 0 && maxRangeCm > 0
        ? Math.round((maxRangeCm / safeMuzzle) * 100) / 100
        : null;

  const heatPerPull = safeHeat * safeBurst;
  const heatPerMinute = Math.round(heatPerPull * (60_000 / safeCycle));
  const shotsToLockout = heatPerPull > 0 ? Math.floor(STANDARD_HEAT_CEILING / heatPerPull) : null;
  const thermalSustainable = heatPerMinute <= STANDARD_DISSIPATION_PER_MIN;

  if (heatPerPull > STANDARD_HEAT_CEILING) {
    findings.push({
      severity: "warning",
      code: "SINGLE_PULL_OVERHEAT",
      message: `Single pull adds ${heatPerPull} heat, exceeding the standard ${STANDARD_HEAT_CEILING}-heat ceiling.`,
    });
  }

  const standardLoadRounds = STANDARD_AMMO_LOADS[ammunition] ?? null;
  const sustainedFireMin =
    standardLoadRounds !== null
      ? Math.round(((standardLoadRounds / safeBurst) * (safeCycle / 60_000)) * 10) / 10
      : null;

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const healthScore = Math.max(0, 100 - errorCount * 18 - warningCount * 8);

  return {
    delivery,
    cycleMs,
    engagedPulsesPerCycle,
    burstRounds: safeBurst,
    pullsPerMinute,
    roundsPerMinute,
    muzzleSpeedMps,
    maxRangeM,
    arenaDiagonalPct,
    flightTime600mS,
    flightTimeMaxS,
    heatPerShot: safeHeat,
    heatPerPull,
    heatPerMinute,
    shotsToLockout,
    thermalSustainable,
    standardLoadRounds,
    sustainedFireMin,
    errorCount,
    warningCount,
    healthScore,
    findings,
  };
}

export function normalizeGroundWeaponBounds(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; fixedCount: number } {
  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(cloned.entries);
  const entry = asRecord(entries?.[entryId]);
  if (!entry || String(entry.kind ?? "") !== "weapon") return { doc, fixedCount: 0 };
  const def = asRecord(entry.def);
  if (!def) return { doc, fixedCount: 0 };

  let fixedCount = 0;

  const rawDelivery = typeof def.delivery === "string" ? def.delivery.trim() : "";
  if (def.delivery !== undefined && rawDelivery !== "direct" && rawDelivery !== "beam") {
    def.delivery = "direct";
    fixedCount++;
  }
  const delivery = rawDelivery === "beam" ? "beam" : "direct";

  if (!String(def.ammunition ?? "").trim()) {
    def.ammunition =
      delivery === "beam" ? "tacsim.ammunition.laser_charge" : "tacsim.ammunition.he_105";
    fixedCount++;
  }

  const cycleMs = Number(def.cycle_ms ?? 0);
  if (!Number.isFinite(cycleMs) || cycleMs < WEAPON_CYCLE_FLOOR_MS || cycleMs > WEAPON_MAX_CYCLE_MS) {
    def.cycle_ms = Math.min(
      WEAPON_MAX_CYCLE_MS,
      Math.max(WEAPON_CYCLE_FLOOR_MS, Math.round(Number.isFinite(cycleMs) ? cycleMs : WEAPON_CYCLE_FLOOR_MS)),
    );
    fixedCount++;
  }

  if (def.automatic_defence === true) {
    delete def.automatic_defence;
    fixedCount++;
  }

  const muzzle = Number(def.muzzle_speed_cms ?? 0);
  if (delivery === "beam" && muzzle !== 0) {
    def.muzzle_speed_cms = 0;
    fixedCount++;
  } else if (
    delivery === "direct" &&
    (!Number.isFinite(muzzle) || muzzle <= 0 || muzzle > WEAPON_MAX_MUZZLE_SPEED_CMS)
  ) {
    def.muzzle_speed_cms =
      Number.isFinite(muzzle) && muzzle > WEAPON_MAX_MUZZLE_SPEED_CMS
        ? WEAPON_MAX_MUZZLE_SPEED_CMS
        : 100_000;
    fixedCount++;
  }

  const burst = Number(def.burst_rounds ?? 0);
  if (!Number.isFinite(burst) || burst < 1 || burst > WEAPON_MAX_BURST_ROUNDS) {
    def.burst_rounds = Math.min(
      WEAPON_MAX_BURST_ROUNDS,
      Math.max(1, Math.round(Number.isFinite(burst) ? burst : 1)),
    );
    fixedCount++;
  }

  const heat = Number(def.heat_per_shot ?? 0);
  if (!Number.isFinite(heat) || heat < 0 || heat > WEAPON_MAX_HEAT_PER_SHOT) {
    def.heat_per_shot = Math.min(
      WEAPON_MAX_HEAT_PER_SHOT,
      Math.max(0, Math.round(Number.isFinite(heat) ? heat : 0)),
    );
    fixedCount++;
  }

  const rawBands = Array.isArray(def.bands) ? def.bands : [];
  if (rawBands.length === 0) {
    def.bands = [{ max_range_cm: 100_000, dispersion_mrad: 4 }];
    fixedCount++;
  } else {
    const parsed = rawBands.slice(0, WEAPON_MAX_BANDS).map((raw) => {
      const b = asRecord(raw);
      const rawRange = Number(b?.max_range_cm ?? 100_000);
      const rawDisp = Number(b?.dispersion_mrad ?? 4);
      return {
        max_range_cm: Math.max(
          1_000,
          Math.min(WEAPON_MAX_RANGE_CM, Number.isFinite(rawRange) ? Math.round(rawRange) : 100_000),
        ),
        dispersion_mrad: Math.max(
          1,
          Math.min(WEAPON_MAX_DISPERSION_MRAD, Number.isFinite(rawDisp) ? Math.round(rawDisp) : 4),
        ),
      };
    });
    const sorted = [...parsed].sort((a, b) => a.max_range_cm - b.max_range_cm);
    let prev = 0;
    for (const band of sorted) {
      if (band.max_range_cm <= prev) {
        band.max_range_cm = prev + 10_000;
      }
      prev = band.max_range_cm;
    }
    if (sorted.length > 0 && sorted[sorted.length - 1]!.max_range_cm > WEAPON_MAX_RANGE_CM) {
      sorted[sorted.length - 1]!.max_range_cm = WEAPON_MAX_RANGE_CM;
      for (let i = sorted.length - 2; i >= 0; i--) {
        const nextRange = sorted[i + 1]!.max_range_cm;
        if (sorted[i]!.max_range_cm >= nextRange) {
          const stepped = Math.max(100 + i, nextRange - 10_000);
          sorted[i]!.max_range_cm = stepped < nextRange ? stepped : Math.max(1, nextRange - 1);
        }
      }
    }
    const changed =
      rawBands.length > WEAPON_MAX_BANDS ||
      sorted.some((b, i) => {
        const orig = asRecord(rawBands[i]);
        return (
          Number(orig?.max_range_cm) !== b.max_range_cm ||
          Number(orig?.dispersion_mrad) !== b.dispersion_mrad
        );
      });
    if (changed) {
      def.bands = sorted;
      fixedCount++;
    }
  }

  return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };
}

// =========================================================================
// Ground Weapon Pack Arsenal Readiness Scorecard & 1-Click Full Compliance
// Healer (Engine #82 / Milestone PR 200)
// =========================================================================

export type GroundWeaponArsenalGrade = "A" | "B" | "C" | "D" | "F";

export interface GroundWeaponPackEntrySummary {
  entryId: string;
  label: string;
  delivery: "direct" | "beam";
  ammunition: string;
  ammoKnown: boolean;
  maxRangeM: number;
  heatPerPull: number;
  thermalSustainable: boolean;
  errorCount: number;
  warningCount: number;
  healthScore: number;
}

export interface GroundWeaponPackReadinessReport {
  isWeaponPack: boolean;
  weaponCount: number;
  directCount: number;
  beamCount: number;
  sustainableCount: number;
  maxArsenalRangeM: number;
  weaponErrorCount: number;
  weaponWarningCount: number;
  unknownAmmoWeaponIds: string[];
  missingAmmoPackRequires: string[];
  overheatingWeaponIds: string[];
  entries: GroundWeaponPackEntrySummary[];
  autoFixableCount: number;
  readinessScore: number;
  grade: GroundWeaponArsenalGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface GroundWeaponPackHealResult {
  doc: JsonValue;
  changed: boolean;
  totalFixes: number;
  boundsFixed: number;
  overheatClamped: number;
  ammoRefsRepaired: number;
  ammoRequiresAdded: string[];
  beforeScore: number;
  afterScore: number;
  summary: string;
}

const CANONICAL_AMMO_PACK_BY_ID: Record<string, string> = {
  "tacsim.ammunition.he_105": "tacsim.pack.he_105",
  "tacsim.ammunition.ap_30": "tacsim.pack.ap_30",
  "tacsim.ammunition.ball_762": "tacsim.pack.ball_762",
  "tacsim.ammunition.laser_charge": "tacsim.pack.laser_charge",
  "tacsim.ammunition.missile_round": "tacsim.pack.missile_round",
};

function compareWeaponOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function weaponGradeFromScore(score: number): GroundWeaponArsenalGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 65) return "C";
  if (score >= 50) return "D";
  return "F";
}

function inferCanonicalAmmoId(entryId: string, delivery: "direct" | "beam"): string {
  if (delivery === "beam") return "tacsim.ammunition.laser_charge";
  const low = entryId.toLowerCase();
  if (low.includes("missile") || low.includes("rocket")) return "tacsim.ammunition.missile_round";
  if (low.includes("autocannon") || low.includes("30")) return "tacsim.ammunition.ap_30";
  if (low.includes("mg") || low.includes("coax") || low.includes("762")) return "tacsim.ammunition.ball_762";
  return "tacsim.ammunition.he_105";
}

/**
 * Audit every `kind: "weapon"` entry in a rules pack for Doc 49 loader compliance,
 * single-pull thermal lockouts, ammunition cross-reference integrity, and external
 * ammunition `manifest.requires` pack pins (Engine #82).
 */
export function analyzeGroundWeaponPackReadiness(
  doc: JsonValue | null,
  knownAmmoIds: ReadonlyArray<string> = [],
): GroundWeaponPackReadinessReport {
  const root = asRecord(doc);
  const entriesObj = asRecord(root?.entries);
  if (!entriesObj) {
    return {
      isWeaponPack: false,
      weaponCount: 0,
      directCount: 0,
      beamCount: 0,
      sustainableCount: 0,
      maxArsenalRangeM: 0,
      weaponErrorCount: 0,
      weaponWarningCount: 0,
      unknownAmmoWeaponIds: [],
      missingAmmoPackRequires: [],
      overheatingWeaponIds: [],
      entries: [],
      autoFixableCount: 0,
      readinessScore: 100,
      grade: "A",
      readyForRelease: false,
      nextPriorityAction: "No weapon entries in document",
    };
  }

  const inlineAmmoIds = new Set<string>();
  const weaponIds: string[] = [];
  for (const [eid, raw] of Object.entries(entriesObj)) {
    const rec = asRecord(raw);
    if (!rec) continue;
    const k = String(rec.kind ?? "");
    if (k === "ammunition") inlineAmmoIds.add(eid);
    else if (k === "weapon") weaponIds.push(eid);
  }
  weaponIds.sort(compareWeaponOrdinal);

  const validAmmoSet = new Set<string>([
    ...Object.keys(CANONICAL_AMMO_PACK_BY_ID),
    ...inlineAmmoIds,
    ...knownAmmoIds.map((x) => x.trim()).filter(Boolean),
  ]);

  const manifest = asRecord(root?.manifest);
  const hasManifest = manifest !== null;
  const declaredReqIds = new Set<string>();
  if (manifest && Array.isArray(manifest.requires)) {
    for (const r of manifest.requires) {
      const rRec = asRecord(r);
      const rid = String(rRec?.id ?? "").trim();
      if (rid) declaredReqIds.add(rid);
    }
  }

  let directCount = 0;
  let beamCount = 0;
  let sustainableCount = 0;
  let maxArsenalRangeM = 0;
  let weaponErrorCount = 0;
  let weaponWarningCount = 0;
  const unknownAmmoWeaponIds: string[] = [];
  const missingReqPackSet = new Set<string>();
  const overheatingWeaponIds: string[] = [];
  const summaries: GroundWeaponPackEntrySummary[] = [];

  for (const eid of weaponIds) {
    const entry = asRecord(entriesObj[eid]);
    const def = asRecord(entry?.def);
    const rep = auditGroundWeaponDef((def ?? null) as JsonValue | null);
    const label = String(def?.label ?? eid);
    const ammo = String(def?.ammunition ?? "").trim();
    const ammoKnown = !ammo || validAmmoSet.has(ammo);

    if (rep.delivery === "beam") beamCount++;
    else directCount++;
    if (rep.thermalSustainable) sustainableCount++;
    if (rep.maxRangeM > maxArsenalRangeM) maxArsenalRangeM = rep.maxRangeM;
    weaponErrorCount += rep.errorCount;
    weaponWarningCount += rep.warningCount;

    if (ammo && !ammoKnown) {
      unknownAmmoWeaponIds.push(eid);
    } else if (hasManifest && ammo && !inlineAmmoIds.has(ammo)) {
      const reqPack = CANONICAL_AMMO_PACK_BY_ID[ammo];
      if (reqPack && !declaredReqIds.has(reqPack)) {
        missingReqPackSet.add(reqPack);
      }
    }
    if (rep.findings.some((f) => f.code === "SINGLE_PULL_OVERHEAT")) {
      overheatingWeaponIds.push(eid);
    }

    summaries.push({
      entryId: eid,
      label,
      delivery: rep.delivery,
      ammunition: ammo,
      ammoKnown,
      maxRangeM: rep.maxRangeM,
      heatPerPull: rep.heatPerPull,
      thermalSustainable: rep.thermalSustainable,
      errorCount: rep.errorCount,
      warningCount: rep.warningCount,
      healthScore: rep.healthScore,
    });
  }

  const missingAmmoPackRequires = [...missingReqPackSet].sort(compareWeaponOrdinal);
  const autoFixableCount =
    weaponErrorCount +
    overheatingWeaponIds.length +
    unknownAmmoWeaponIds.length +
    missingAmmoPackRequires.length;

  const rawScore =
    100 -
    weaponErrorCount * 15 -
    weaponWarningCount * 6 -
    unknownAmmoWeaponIds.length * 12 -
    missingAmmoPackRequires.length * 8;
  const readinessScore = Math.max(0, Math.min(100, rawScore));
  const grade = weaponGradeFromScore(readinessScore);
  const isWeaponPack = weaponIds.length > 0;
  const readyForRelease =
    isWeaponPack &&
    weaponErrorCount === 0 &&
    unknownAmmoWeaponIds.length === 0 &&
    missingAmmoPackRequires.length === 0 &&
    overheatingWeaponIds.length === 0 &&
    readinessScore >= 80;

  let nextPriorityAction = "Ground weapon arsenal compliance checks passed";
  if (!isWeaponPack) {
    nextPriorityAction = "No weapon entries in document";
  } else if (autoFixableCount > 0) {
    nextPriorityAction = `Heal ${autoFixableCount} ground weapon arsenal issue(s) in 1 click`;
  }

  return {
    isWeaponPack,
    weaponCount: weaponIds.length,
    directCount,
    beamCount,
    sustainableCount,
    maxArsenalRangeM,
    weaponErrorCount,
    weaponWarningCount,
    unknownAmmoWeaponIds,
    missingAmmoPackRequires,
    overheatingWeaponIds,
    entries: summaries,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent Ground Weapon Pack Arsenal Healer: normalizes every weapon's Doc 49
 * loader bounds, clamps single-pull heat ceilings so no mount locks out on pull 1, repairs
 * dangling ammunition references, and syncs missing canonical external ammunition pack pins
 * in `manifest.requires` (Engine #82).
 */
export function healGroundWeaponPack(
  doc: JsonValue,
  knownAmmoIds: ReadonlyArray<string> = [],
): GroundWeaponPackHealResult {
  const before = analyzeGroundWeaponPackReadiness(doc, knownAmmoIds);
  const beforeScore = before.readinessScore;
  if (!before.isWeaponPack) {
    return {
      doc,
      changed: false,
      totalFixes: 0,
      boundsFixed: 0,
      overheatClamped: 0,
      ammoRefsRepaired: 0,
      ammoRequiresAdded: [],
      beforeScore,
      afterScore: beforeScore,
      summary: "No ground weapon entries to heal.",
    };
  }

  let workingDoc: JsonValue = JSON.parse(JSON.stringify(doc)) as JsonValue;
  let boundsFixed = 0;
  let overheatClamped = 0;
  let ammoRefsRepaired = 0;
  const ammoRequiresAdded: string[] = [];

  const rootObj = asRecord(workingDoc);
  const entriesObj = asRecord(rootObj?.entries);
  if (!rootObj || !entriesObj) {
    return {
      doc,
      changed: false,
      totalFixes: 0,
      boundsFixed: 0,
      overheatClamped: 0,
      ammoRefsRepaired: 0,
      ammoRequiresAdded: [],
      beforeScore,
      afterScore: beforeScore,
      summary: "No ground weapon entries to heal.",
    };
  }

  const inlineAmmoIds = new Set<string>();
  const weaponIds: string[] = [];
  for (const [eid, raw] of Object.entries(entriesObj)) {
    const rec = asRecord(raw);
    if (!rec) continue;
    const k = String(rec.kind ?? "");
    if (k === "ammunition") inlineAmmoIds.add(eid);
    else if (k === "weapon") weaponIds.push(eid);
  }
  weaponIds.sort(compareWeaponOrdinal);

  const validAmmoSet = new Set<string>([
    ...Object.keys(CANONICAL_AMMO_PACK_BY_ID),
    ...inlineAmmoIds,
    ...knownAmmoIds.map((x) => x.trim()).filter(Boolean),
  ]);

  // Stage 1: Normalize Doc 49 loader bounds on every weapon entry
  for (const eid of weaponIds) {
    const norm = normalizeGroundWeaponBounds(workingDoc, eid);
    if (norm.fixedCount > 0) {
      workingDoc = norm.doc;
      boundsFixed += norm.fixedCount;
    }
  }

  const nextRoot = asRecord(workingDoc)!;
  const nextEntries = asRecord(nextRoot.entries)!;

  // Stage 2 & 3: Clamp single-pull overheat & repair unknown ammunition refs
  for (const eid of weaponIds) {
    const def = asRecord(asRecord(nextEntries[eid])?.def);
    if (!def) continue;
    const delivery: "direct" | "beam" =
      String(def.delivery ?? "").trim() === "beam" ? "beam" : "direct";
    const burst = Math.max(1, Math.round(Number(def.burst_rounds ?? 1)));
    const heat = Math.max(0, Math.round(Number(def.heat_per_shot ?? 0)));
    if (heat * burst > STANDARD_HEAT_CEILING) {
      def.heat_per_shot = Math.floor(STANDARD_HEAT_CEILING / burst);
      overheatClamped++;
    }
    const ammo = String(def.ammunition ?? "").trim();
    if (!ammo || !validAmmoSet.has(ammo)) {
      def.ammunition = inferCanonicalAmmoId(eid, delivery);
      ammoRefsRepaired++;
    }
  }

  // Stage 4: Sync missing canonical external ammunition packs into manifest.requires
  const manifest = asRecord(nextRoot.manifest);
  if (manifest) {
    const reqList = Array.isArray(manifest.requires) ? [...manifest.requires] : [];
    const existingReqIds = new Set<string>();
    for (const r of reqList) {
      const rid = String(asRecord(r)?.id ?? "").trim();
      if (rid) existingReqIds.add(rid);
    }
    const neededPackSet = new Set<string>();
    for (const eid of weaponIds) {
      const def = asRecord(asRecord(nextEntries[eid])?.def);
      const ammo = String(def?.ammunition ?? "").trim();
      if (!ammo || inlineAmmoIds.has(ammo)) continue;
      const reqPack = CANONICAL_AMMO_PACK_BY_ID[ammo];
      if (reqPack && !existingReqIds.has(reqPack)) {
        neededPackSet.add(reqPack);
      }
    }
    for (const packId of [...neededPackSet].sort(compareWeaponOrdinal)) {
      reqList.push({ id: packId, version: 1 });
      ammoRequiresAdded.push(packId);
    }
    if (ammoRequiresAdded.length > 0) {
      manifest.requires = reqList;
      nextRoot.manifest = manifest;
    }
  }

  const totalFixes = boundsFixed + overheatClamped + ammoRefsRepaired + ammoRequiresAdded.length;
  if (totalFixes === 0) {
    return {
      doc,
      changed: false,
      totalFixes: 0,
      boundsFixed: 0,
      overheatClamped: 0,
      ammoRefsRepaired: 0,
      ammoRequiresAdded: [],
      beforeScore,
      afterScore: beforeScore,
      summary: "Ground weapon arsenal is already compliant (0 fixes needed).",
    };
  }

  const after = analyzeGroundWeaponPackReadiness(workingDoc, knownAmmoIds);
  const summaryParts: string[] = [];
  if (boundsFixed > 0) summaryParts.push(`normalized ${boundsFixed} weapon bound(s)`);
  if (overheatClamped > 0) summaryParts.push(`clamped ${overheatClamped} single-pull overheat(s)`);
  if (ammoRefsRepaired > 0) summaryParts.push(`repaired ${ammoRefsRepaired} ammo ref(s)`);
  if (ammoRequiresAdded.length > 0) summaryParts.push(`pinned ${ammoRequiresAdded.length} ammo pack require(s)`);

  return {
    doc: workingDoc,
    changed: true,
    totalFixes,
    boundsFixed,
    overheatClamped,
    ammoRefsRepaired,
    ammoRequiresAdded,
    beforeScore,
    afterScore: after.readinessScore,
    summary: `Healed ground weapon arsenal (${summaryParts.join(", ")}): ${beforeScore}% -> ${after.readinessScore}% (Grade ${after.grade}).`,
  };
}

// =========================================================================
// Multi-Pack Ground Weapon Arsenal Balance, Thermal Envelope & Range-Band
// Coverage Matrix (PR 267 / Engine #149)
// =========================================================================

export type GroundWeaponRangeBracket = "close" | "medium" | "long";

export type GroundWeaponArsenalFindingCode =
  | "EMPTY_WEAPON_ARSENAL"
  | "WEAPON_PACK_NOT_READY"
  | "DUPLICATE_WEAPON_ID"
  | "DUPLICATE_WEAPON_LABEL"
  | "MISSING_RANGE_BRACKET"
  | "SINGLE_DELIVERY_ARSENAL"
  | "NO_THERMALLY_SUSTAINABLE_WEAPON";

export interface GroundWeaponCatalogPackInput {
  packId: string;
  doc: JsonValue;
}

export interface GroundWeaponArsenalFinding {
  severity: "error" | "warning";
  code: GroundWeaponArsenalFindingCode;
  targetId: string;
  message: string;
}

export interface GroundWeaponArsenalRow {
  packId: string;
  entryId: string;
  label: string;
  delivery: "direct" | "beam";
  rangeBracket: GroundWeaponRangeBracket;
  maxRangeM: number;
  cycleMs: number;
  roundsPerMinute: number;
  heatPerMinute: number;
  thermalSustainable: boolean;
  ammunition: string;
  healthScore: number;
  packReadinessScore: number;
  packReady: boolean;
  errorCount: number;
  warningCount: number;
}

export interface CatalogWeaponArsenalReport {
  totalPacks: number;
  readyPackCount: number;
  blockedPackCount: number;
  totalWeapons: number;
  directCount: number;
  beamCount: number;
  thermalSustainableCount: number;
  thermalLimitedCount: number;
  rangeBracketCounts: Record<GroundWeaponRangeBracket, number>;
  coveredRangeBrackets: GroundWeaponRangeBracket[];
  missingRangeBrackets: GroundWeaponRangeBracket[];
  distinctAmmunitionIds: string[];
  minArsenalRangeM: number;
  maxArsenalRangeM: number;
  averageHealthScore: number;
  errorCount: number;
  warningCount: number;
  arsenalScore: number;
  grade: GroundWeaponArsenalGrade;
  weapons: GroundWeaponArsenalRow[];
  findings: GroundWeaponArsenalFinding[];
  summary: string;
  markdownReport: string;
}

const ALL_RANGE_BRACKETS: readonly GroundWeaponRangeBracket[] = ["close", "medium", "long"];

function classifyWeaponRangeBracket(maxRangeM: number): GroundWeaponRangeBracket {
  if (maxRangeM <= 1500) return "close";
  if (maxRangeM <= 2500) return "medium";
  return "long";
}

function roundIntAwayArsenal(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function arsenalGradeForScore(score: number): GroundWeaponArsenalGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/** Returns true if `doc` contains at least one `kind: "weapon"` rules entry. */
export function isGroundWeaponPackDoc(doc: JsonValue | null | undefined): boolean {
  const root = asRecord(doc);
  const entries = asRecord(root?.entries);
  if (!entries) return false;
  for (const val of Object.values(entries)) {
    const rec = asRecord(val);
    if (rec && String(rec.kind ?? "") === "weapon" && asRecord(rec.def)) return true;
  }
  return false;
}

/**
 * Audits a multi-pack ground weapon arsenal across range brackets
 * (`close` <= 1500 m, `medium` 1501..2500 m, `long` > 2500 m), delivery modes
 * (`direct` vs `beam`), thermal sustainability, ammunition diversity,
 * cross-pack duplicate weapon IDs/labels, and pack readiness.
 */
export function auditCatalogWeaponArsenal(
  inputs: readonly GroundWeaponCatalogPackInput[],
  knownAmmoIds: ReadonlyArray<string> = [],
): CatalogWeaponArsenalReport {
  const weapons: GroundWeaponArsenalRow[] = [];
  const rangeBracketCounts: Record<GroundWeaponRangeBracket, number> = {
    close: 0,
    medium: 0,
    long: 0,
  };
  const allAmmo = new Set<string>();
  const weaponIdOwners = new Map<string, string[]>();
  const labelOwners = new Map<string, { display: string; ids: string[] }>();

  interface PackMeta {
    packId: string;
    readinessScore: number;
    grade: string;
    ready: boolean;
    errorCount: number;
    warningCount: number;
  }
  const packMetas: PackMeta[] = [];

  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !isGroundWeaponPackDoc(input.doc)) continue;

    const root = asRecord(input.doc)!;
    const entriesObj = asRecord(root.entries)!;
    const manifest = asRecord(root.manifest);
    const manifestId = manifest && typeof manifest.id === "string" ? manifest.id.trim() : "";
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || `weapons_${i + 1}`;

    const packReadiness = analyzeGroundWeaponPackReadiness(input.doc, knownAmmoIds);
    packMetas.push({
      packId,
      readinessScore: packReadiness.readinessScore,
      grade: packReadiness.grade,
      ready: packReadiness.readyForRelease,
      errorCount: packReadiness.weaponErrorCount,
      warningCount: packReadiness.weaponWarningCount,
    });

    const weaponIds = Object.keys(entriesObj)
      .filter((eid) => {
        const rec = asRecord(entriesObj[eid]);
        return rec !== null && String(rec.kind ?? "") === "weapon" && asRecord(rec.def) !== null;
      })
      .sort(compareWeaponOrdinal);

    for (const eid of weaponIds) {
      const def = asRecord(asRecord(entriesObj[eid])?.def)!;
      const audit = auditGroundWeaponDef(def as JsonValue);
      const rawLabel = typeof def.label === "string" ? def.label.trim() : "";
      const label = rawLabel || eid;
      const ammo = typeof def.ammunition === "string" ? def.ammunition.trim() : "";
      const bracket = classifyWeaponRangeBracket(audit.maxRangeM);

      rangeBracketCounts[bracket] += 1;
      if (ammo) allAmmo.add(ammo);

      const idBucket = weaponIdOwners.get(eid) ?? [];
      idBucket.push(packId);
      weaponIdOwners.set(eid, idBucket);

      const lowerLabel = label.toLowerCase();
      const lblBucket = labelOwners.get(lowerLabel) ?? { display: label, ids: [] };
      lblBucket.ids.push(eid);
      labelOwners.set(lowerLabel, lblBucket);

      weapons.push({
        packId,
        entryId: eid,
        label,
        delivery: audit.delivery,
        rangeBracket: bracket,
        maxRangeM: audit.maxRangeM,
        cycleMs: audit.cycleMs,
        roundsPerMinute: audit.roundsPerMinute,
        heatPerMinute: audit.heatPerMinute,
        thermalSustainable: audit.thermalSustainable,
        ammunition: ammo,
        healthScore: audit.healthScore,
        packReadinessScore: packReadiness.readinessScore,
        packReady: packReadiness.readyForRelease,
        errorCount: audit.errorCount,
        warningCount: audit.warningCount,
      });
    }
  }

  // Sort weakest-first deterministically
  weapons.sort(
    (a, b) =>
      a.healthScore - b.healthScore ||
      a.packReadinessScore - b.packReadinessScore ||
      compareWeaponOrdinal(a.entryId, b.entryId) ||
      compareWeaponOrdinal(a.packId, b.packId),
  );

  packMetas.sort(
    (a, b) => a.readinessScore - b.readinessScore || compareWeaponOrdinal(a.packId, b.packId),
  );

  let directCount = 0;
  let beamCount = 0;
  let thermalSustainableCount = 0;
  let thermalLimitedCount = 0;
  let minRange = Number.POSITIVE_INFINITY;
  let maxRange = 0;
  let sumHealth = 0;

  for (const w of weapons) {
    if (w.delivery === "beam") beamCount += 1;
    else directCount += 1;
    if (w.thermalSustainable) thermalSustainableCount += 1;
    else thermalLimitedCount += 1;
    if (w.maxRangeM < minRange) minRange = w.maxRangeM;
    if (w.maxRangeM > maxRange) maxRange = w.maxRangeM;
    sumHealth += w.healthScore;
  }

  const totalPacks = packMetas.length;
  const readyPackCount = packMetas.filter((p) => p.ready).length;
  const blockedPackCount = totalPacks - readyPackCount;
  const totalWeapons = weapons.length;
  const minArsenalRangeM = totalWeapons === 0 ? 0 : minRange;
  const maxArsenalRangeM = totalWeapons === 0 ? 0 : maxRange;
  const averageHealthScore =
    totalWeapons === 0 ? 0 : roundIntAwayArsenal(sumHealth / totalWeapons);

  const coveredRangeBrackets = ALL_RANGE_BRACKETS.filter((b) => rangeBracketCounts[b] > 0);
  const missingRangeBrackets = ALL_RANGE_BRACKETS.filter((b) => rangeBracketCounts[b] === 0);
  const distinctAmmunitionIds = Array.from(allAmmo).sort(compareWeaponOrdinal);

  const findings: GroundWeaponArsenalFinding[] = [];
  if (totalWeapons === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_WEAPON_ARSENAL",
      targetId: "arsenal",
      message: "No valid ground weapon packs were supplied to audit.",
    });
  } else {
    for (const pm of packMetas) {
      if (!pm.ready) {
        findings.push({
          severity: "error",
          code: "WEAPON_PACK_NOT_READY",
          targetId: pm.packId,
          message: `Weapon pack '${pm.packId}' is not release-ready (Grade ${pm.grade} ${pm.readinessScore}%, ${pm.errorCount}e/${pm.warningCount}w).`,
        });
      }
    }

    const sortedWeaponIds = Array.from(weaponIdOwners.keys()).sort(compareWeaponOrdinal);
    for (const wid of sortedWeaponIds) {
      const owners = weaponIdOwners.get(wid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(compareWeaponOrdinal);
        findings.push({
          severity: "error",
          code: "DUPLICATE_WEAPON_ID",
          targetId: wid,
          message: `Duplicate weapon entry '${wid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const sortedLabels = Array.from(labelOwners.keys()).sort(compareWeaponOrdinal);
    for (const lk of sortedLabels) {
      const bucket = labelOwners.get(lk)!;
      if (bucket.ids.length > 1) {
        const sortedIds = [...bucket.ids].sort(compareWeaponOrdinal);
        findings.push({
          severity: "warning",
          code: "DUPLICATE_WEAPON_LABEL",
          targetId: sortedIds[0] ?? lk,
          message: `Duplicate weapon label '${bucket.display}' shared by: ${sortedIds.join(", ")}.`,
        });
      }
    }

    if (totalWeapons >= 2) {
      for (const mb of missingRangeBrackets) {
        findings.push({
          severity: "warning",
          code: "MISSING_RANGE_BRACKET",
          targetId: mb,
          message: `Ground weapon arsenal has zero '${mb}' range-bracket weapons.`,
        });
      }
      if (directCount === 0 || beamCount === 0) {
        const present = directCount > 0 ? "direct" : "beam";
        const absent = directCount > 0 ? "beam" : "direct";
        findings.push({
          severity: "warning",
          code: "SINGLE_DELIVERY_ARSENAL",
          targetId: "arsenal",
          message: `Ground weapon arsenal fields only '${present}' delivery mounts; add a '${absent}' weapon for tactical diversity.`,
        });
      }
    }

    if (thermalSustainableCount === 0) {
      findings.push({
        severity: "warning",
        code: "NO_THERMALLY_SUSTAINABLE_WEAPON",
        targetId: "arsenal",
        message:
          "Every ground weapon in the arsenal is heat-limited; include at least one thermally sustainable mount.",
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const arsenalScore =
    totalWeapons === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 6));
  const grade = arsenalGradeForScore(arsenalScore);

  const summary = `Weapon Arsenal Grade ${grade} (${arsenalScore}%) · ${totalWeapons} weapon(s) in ${totalPacks} pack(s) · ${directCount} direct / ${beamCount} beam · ${coveredRangeBrackets.length}/3 ranges · ${distinctAmmunitionIds.length} ammo · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Ground Weapon Arsenal Balance & Range-Band Matrix",
    "",
    `- **Score:** Grade ${grade} (${arsenalScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Arsenal:** ${totalWeapons} weapon(s) across ${totalPacks} pack(s) (${readyPackCount}/${totalPacks} release-ready) · avg health ${averageHealthScore}%`,
    `- **Delivery & Thermal:** ${directCount} direct / ${beamCount} beam · ${thermalSustainableCount} thermally sustained / ${thermalLimitedCount} heat-limited`,
    `- **Range Coverage:** ${coveredRangeBrackets.length}/3 (${coveredRangeBrackets.length > 0 ? coveredRangeBrackets.join(", ") : "none"}) · span ${minArsenalRangeM}–${maxArsenalRangeM} m`,
    `- **Ammunition Lines:** ${distinctAmmunitionIds.length} (${distinctAmmunitionIds.length > 0 ? distinctAmmunitionIds.join(", ") : "none"})`,
  ];

  if (weapons.length > 0) {
    mdLines.push(
      "",
      "### Weapon Matrix (Weakest First)",
      "",
      "| Weapon | Delivery | Bracket | Max Range | Cycle | Thermal | Ammo | Health |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :--- | :---: |",
    );
    for (const w of weapons) {
      mdLines.push(
        `| \`${w.entryId}\` (${w.label}) | ${w.delivery} | ${w.rangeBracket} | ${w.maxRangeM} m | ${w.cycleMs} ms | ${w.thermalSustainable ? "Sustained" : "Heat-limited"} | ${w.ammunition || "none"} | ${w.healthScore}% |`,
      );
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    totalPacks,
    readyPackCount,
    blockedPackCount,
    totalWeapons,
    directCount,
    beamCount,
    thermalSustainableCount,
    thermalLimitedCount,
    rangeBracketCounts,
    coveredRangeBrackets,
    missingRangeBrackets,
    distinctAmmunitionIds,
    minArsenalRangeM,
    maxArsenalRangeM,
    averageHealthScore,
    errorCount,
    warningCount,
    arsenalScore,
    grade,
    weapons,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
