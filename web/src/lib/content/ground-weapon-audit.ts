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
