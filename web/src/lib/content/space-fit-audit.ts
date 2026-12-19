// Space Fit Torpedo Salvo Screen, Magazine Endurance & 6-DOF RCS Damping Auditor
// for `space/fits.json` (Doc 49 unit CC.8, Content Studio PR 44).
import type { JsonValue } from "../proto";

export type SalvoScreenRating = "warship" | "hauler" | "unscreened";

export interface SpaceFitFinding {
  severity: "error" | "warning";
  code: string;
  message: string;
}

export interface SpaceFitAuditReport {
  mountCount: number;
  defenseLasers: number;
  offenseLasers: number;
  rotaryPds: number;
  torpedoTubes: number;
  spinalGuns: number;
  decoys: number;
  screenCapacity: number;
  screenRating: SalvoScreenRating;
  pdcBurstEnduranceS: number;
  torpedoSalvos: number;
  spinalEnduranceS: number;
  transDampPct: number;
  attitudeDampPct: number;
  rollDampPct: number;
  rcsBalanced: boolean;
  findings: SpaceFitFinding[];
  readinessScore: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function ratioPct(num: number, den: number): number {
  if (den <= 0) return 0;
  return Math.round((num / den) * 100);
}

/**
 * Analyze a `space_fit` entry definition for torpedo salvo screen coverage,
 * point-defense/torpedo/spinal magazine endurance, and 6-DOF RCS damping ratios.
 */
export function analyzeSpaceFit(def: JsonValue | null): SpaceFitAuditReport {
  const obj = asRecord(def);
  const mounts = Array.isArray(obj.mounts) ? obj.mounts : [];
  const decoys = typeof obj.decoys === "number" ? obj.decoys : 0;

  let defenseLasers = 0;
  let offenseLasers = 0;
  let rotaryPds = 0;
  let torpedoTubes = 0;
  let spinalGuns = 0;
  let totalPdcRounds = 0;
  let totalTorpRounds = 0;
  let totalSpinalRounds = 0;

  const seenIds = new Set<string>();
  const findings: SpaceFitFinding[] = [];

  for (const raw of mounts) {
    const m = asRecord(raw);
    const id = typeof m.id === "string" ? m.id : "";
    const ref = typeof m.mount === "string" ? m.mount : "";
    const mag = typeof m.magazine === "number" ? m.magazine : 0;
    const mode = typeof m.mode === "string" ? m.mode : "offence";

    if (id) {
      if (seenIds.has(id)) {
        findings.push({
          severity: "error",
          code: "DUPLICATE_MOUNT_ID",
          message: `Duplicate mount id '${id}' on space fit.`,
        });
      } else {
        seenIds.add(id);
      }
    }

    if (ref.includes("laser")) {
      const declaredModes = Array.isArray(m.modes)
        ? m.modes.filter((x): x is string => typeof x === "string")
        : [];
      const validMode =
        (mode === "defence" || mode === "offence") &&
        (declaredModes.length === 0 || declaredModes.includes(mode));
      if (!validMode) {
        findings.push({
          severity: "error",
          code: "INVALID_LASER_MODE",
          message: `Laser mount '${id || ref}' has invalid mode '${mode}'.`,
        });
      }
      if (mode === "defence") defenseLasers += 1;
      else offenseLasers += 1;
    } else if (ref.includes("rotary_pd")) {
      rotaryPds += 1;
      totalPdcRounds += Math.max(0, mag);
      if (mag <= 0) {
        findings.push({
          severity: "error",
          code: "EMPTY_WEAPON_MAGAZINE",
          message: `Rotary mount '${id || ref}' has an empty magazine (${mag} rounds).`,
        });
      } else if (mag < 1000) {
        findings.push({
          severity: "warning",
          code: "LOW_PDC_MAGAZINE",
          message: `Rotary mount '${id || ref}' carries only ${mag} rounds (< 1,000 recommended).`,
        });
      }
    } else if (ref.includes("tubes")) {
      torpedoTubes += 1;
      totalTorpRounds += Math.max(0, mag);
      if (mag <= 0) {
        findings.push({
          severity: "error",
          code: "EMPTY_WEAPON_MAGAZINE",
          message: `Torpedo mount '${id || ref}' has an empty magazine (${mag} torpedoes).`,
        });
      }
    } else if (ref.includes("spinal")) {
      spinalGuns += 1;
      totalSpinalRounds += Math.max(0, mag);
      if (mag <= 0) {
        findings.push({
          severity: "error",
          code: "EMPTY_WEAPON_MAGAZINE",
          message: `Spinal mount '${id || ref}' has an empty magazine (${mag} rounds).`,
        });
      }
    }
  }

  const screenCapacity = Number((defenseLasers * 1.0 + rotaryPds * 0.5).toFixed(1));
  const screenRating: SalvoScreenRating =
    screenCapacity >= 2.0
      ? "warship"
      : screenCapacity >= 1.0
        ? "hauler"
        : "unscreened";

  if (screenRating === "unscreened") {
    findings.push({
      severity: "warning",
      code: "UNSCREENED_HULL",
      message: `Torpedo screen capacity (${screenCapacity} torp/salvo) cannot reliably intercept incoming salvos.`,
    });
  }
  if (decoys <= 0) {
    findings.push({
      severity: "warning",
      code: "NO_DECOYS",
      message: "Space fit stows zero decoy countermeasures.",
    });
  }

  const rcs = asRecord(obj.rcs);
  const transDv = typeof rcs.trans_dv_mmps_per_frame === "number" ? rcs.trans_dv_mmps_per_frame : 30;
  const attRate =
    typeof rcs.attitude_rate_mdeg_s_per_frame === "number"
      ? rcs.attitude_rate_mdeg_s_per_frame
      : 180;
  const rollRate =
    typeof rcs.roll_rate_mdeg_s_per_frame === "number"
      ? rcs.roll_rate_mdeg_s_per_frame
      : 240;
  const kgPerPulse =
    typeof rcs.kg_per_pulse_batch === "number" ? rcs.kg_per_pulse_batch : null;
  if (
    transDv <= 0 ||
    attRate <= 0 ||
    rollRate <= 0 ||
    (kgPerPulse !== null && kgPerPulse <= 0)
  ) {
    findings.push({
      severity: "error",
      code: "NON_POSITIVE_RCS_RATE",
      message: "Thruster authority rates and pulse propellant mass must all be positive.",
    });
  }
  const dampTrans =
    typeof rcs.damp_trans_mmps_per_frame === "number" ? rcs.damp_trans_mmps_per_frame : 15;
  const dampAtt =
    typeof rcs.damp_attitude_mdeg_s_per_frame === "number"
      ? rcs.damp_attitude_mdeg_s_per_frame
      : 90;
  const dampRoll =
    typeof rcs.damp_roll_mdeg_s_per_frame === "number" ? rcs.damp_roll_mdeg_s_per_frame : 120;

  const transDampPct = ratioPct(dampTrans, transDv);
  const attitudeDampPct = ratioPct(dampAtt, attRate);
  const rollDampPct = ratioPct(dampRoll, rollRate);

  const inBand = (pct: number): boolean => pct >= 35 && pct <= 75;
  const rcsBalanced =
    inBand(transDampPct) && inBand(attitudeDampPct) && inBand(rollDampPct);
  if (!rcsBalanced) {
    findings.push({
      severity: "warning",
      code: "RCS_DAMPING_UNBALANCED",
      message: `Thruster damping ratios (${transDampPct}% / ${attitudeDampPct}% / ${rollDampPct}%) fall outside the 35-75% docking stability band.`,
    });
  }

  const pdcBurstEnduranceS = Math.round((totalPdcRounds / 50) * 0.5);
  const torpedoSalvos = Math.floor(totalTorpRounds / 2);
  const spinalEnduranceS = totalSpinalRounds * 6;

  const errCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warning").length;
  const readinessScore = Math.max(0, 100 - errCount * 20 - warnCount * 10);

  return {
    mountCount: mounts.length,
    defenseLasers,
    offenseLasers,
    rotaryPds,
    torpedoTubes,
    spinalGuns,
    decoys,
    screenCapacity,
    screenRating,
    pdcBurstEnduranceS,
    torpedoSalvos,
    spinalEnduranceS,
    transDampPct,
    attitudeDampPct,
    rollDampPct,
    rcsBalanced,
    findings,
    readinessScore,
  };
}

/** Balance 6-DOF RCS damping fields to exact 50% authority ratios on a space_fit entry. */
export function balanceSpaceFitRcsDamping(
  doc: JsonValue,
  entryId: string,
): JsonValue {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const rcs = { ...asRecord(def.rcs) };

  let transDv = typeof rcs.trans_dv_mmps_per_frame === "number" ? rcs.trans_dv_mmps_per_frame : 30;
  let attRate =
    typeof rcs.attitude_rate_mdeg_s_per_frame === "number"
      ? rcs.attitude_rate_mdeg_s_per_frame
      : 180;
  let rollRate =
    typeof rcs.roll_rate_mdeg_s_per_frame === "number"
      ? rcs.roll_rate_mdeg_s_per_frame
      : 240;

  if (transDv <= 0) {
    transDv = 40;
    rcs.trans_dv_mmps_per_frame = transDv;
  }
  if (attRate <= 0) {
    attRate = 200;
    rcs.attitude_rate_mdeg_s_per_frame = attRate;
  }
  if (rollRate <= 0) {
    rollRate = 240;
    rcs.roll_rate_mdeg_s_per_frame = rollRate;
  }

  rcs.damp_trans_mmps_per_frame = Math.max(1, Math.round(transDv * 0.5));
  rcs.damp_attitude_mdeg_s_per_frame = Math.max(1, Math.round(attRate * 0.5));
  rcs.damp_roll_mdeg_s_per_frame = Math.max(1, Math.round(rollRate * 0.5));
  def.rcs = rcs;
  entry.def = def;
  entries[entryId] = entry;
  next.entries = entries;
  return next as JsonValue;
}

/** Flip the first eligible dual-mode turret laser mount to the requested schema mode (`defence` | `offence`). */
export function flipDualModeLaserPosture(
  doc: JsonValue,
  entryId: string,
  targetMode: "defence" | "offence",
): JsonValue {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const mounts = Array.isArray(def.mounts) ? [...def.mounts] : [];

  for (let i = 0; i < mounts.length; i++) {
    const m = { ...asRecord(mounts[i]) };
    const ref = typeof m.mount === "string" ? m.mount : "";
    const curMode = typeof m.mode === "string" ? m.mode : "offence";
    const declaredModes = Array.isArray(m.modes)
      ? m.modes.filter((x): x is string => typeof x === "string")
      : [];
    const supportsTarget = declaredModes.length === 0 || declaredModes.includes(targetMode);
    if (ref.includes("laser") && supportsTarget && curMode !== targetMode) {
      m.mode = targetMode;
      mounts[i] = m;
      break;
    }
  }
  def.mounts = mounts;
  entry.def = def;
  entries[entryId] = entry;
  next.entries = entries;
  return next as JsonValue;
}

/**
 * 1-click space-fit healer: deduplicates mount IDs, fixes invalid laser modes,
 * tops up empty/low kinetic magazines, restores decoys when zero, and repairs
 * non-positive RCS rates + unbalanced damping ratios.
 */
export function repairSpaceFit(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; fixedCount: number } {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  if (Object.keys(def).length === 0) return { doc, fixedCount: 0 };

  let fixedCount = 0;
  const mounts = Array.isArray(def.mounts) ? [...def.mounts] : [];
  const seen = new Set<string>();
  for (let i = 0; i < mounts.length; i++) {
    const m = { ...asRecord(mounts[i]) };
    const rawId = typeof m.id === "string" ? m.id : "";
    const ref = typeof m.mount === "string" ? m.mount : "";
    if (rawId) {
      if (seen.has(rawId)) {
        let suffix = 2;
        let cand = `${rawId}_${suffix}`;
        while (seen.has(cand)) {
          suffix++;
          cand = `${rawId}_${suffix}`;
        }
        m.id = cand;
        seen.add(cand);
        fixedCount++;
      } else {
        seen.add(rawId);
      }
    }

    if (ref.includes("laser")) {
      const mode = typeof m.mode === "string" ? m.mode : "offence";
      const declared = Array.isArray(m.modes)
        ? m.modes.filter((x): x is string => typeof x === "string")
        : [];
      const valid =
        (mode === "defence" || mode === "offence") &&
        (declared.length === 0 || declared.includes(mode));
      if (!valid) {
        const pick =
          declared.find((x) => x === "defence" || x === "offence") ?? "defence";
        m.mode = pick;
        fixedCount++;
      }
    } else if (ref.includes("rotary_pd")) {
      const mag = typeof m.magazine === "number" ? m.magazine : 0;
      if (mag < 1000) {
        m.magazine = 2000;
        fixedCount++;
      }
    } else if (ref.includes("tubes")) {
      const mag = typeof m.magazine === "number" ? m.magazine : 0;
      if (mag <= 0) {
        m.magazine = 8;
        fixedCount++;
      }
    } else if (ref.includes("spinal")) {
      const mag = typeof m.magazine === "number" ? m.magazine : 0;
      if (mag <= 0) {
        m.magazine = 20;
        fixedCount++;
      }
    }
    mounts[i] = m;
  }
  def.mounts = mounts;

  const decoys = typeof def.decoys === "number" ? def.decoys : 0;
  if (decoys <= 0) {
    def.decoys = 4;
    fixedCount++;
  }

  const rcs = { ...asRecord(def.rcs) };
  if (Object.keys(rcs).length > 0) {
    if (typeof rcs.trans_dv_mmps_per_frame !== "number" || rcs.trans_dv_mmps_per_frame <= 0) {
      rcs.trans_dv_mmps_per_frame = 40;
      fixedCount++;
    }
    if (
      typeof rcs.attitude_rate_mdeg_s_per_frame !== "number" ||
      rcs.attitude_rate_mdeg_s_per_frame <= 0
    ) {
      rcs.attitude_rate_mdeg_s_per_frame = 200;
      fixedCount++;
    }
    if (
      typeof rcs.roll_rate_mdeg_s_per_frame !== "number" ||
      rcs.roll_rate_mdeg_s_per_frame <= 0
    ) {
      rcs.roll_rate_mdeg_s_per_frame = 240;
      fixedCount++;
    }
    if (typeof rcs.kg_per_pulse_batch === "number" && rcs.kg_per_pulse_batch <= 0) {
      rcs.kg_per_pulse_batch = 15;
      fixedCount++;
    }
    const transDv = Number(rcs.trans_dv_mmps_per_frame);
    const attRate = Number(rcs.attitude_rate_mdeg_s_per_frame);
    const rollRate = Number(rcs.roll_rate_mdeg_s_per_frame);
    const tPct = ratioPct(Number(rcs.damp_trans_mmps_per_frame ?? 0), transDv);
    const aPct = ratioPct(Number(rcs.damp_attitude_mdeg_s_per_frame ?? 0), attRate);
    const rPct = ratioPct(Number(rcs.damp_roll_mdeg_s_per_frame ?? 0), rollRate);
    if (tPct < 35 || tPct > 75 || aPct < 35 || aPct > 75 || rPct < 35 || rPct > 75) {
      rcs.damp_trans_mmps_per_frame = Math.max(1, Math.round(transDv * 0.5));
      rcs.damp_attitude_mdeg_s_per_frame = Math.max(1, Math.round(attRate * 0.5));
      rcs.damp_roll_mdeg_s_per_frame = Math.max(1, Math.round(rollRate * 0.5));
      fixedCount++;
    }
    def.rcs = rcs;
  }

  entry.def = def;
  entries[entryId] = entry;
  next.entries = entries;
  return { doc: fixedCount > 0 ? (next as JsonValue) : doc, fixedCount };
}
