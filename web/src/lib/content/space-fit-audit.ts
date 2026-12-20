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

// =========================================================================
// Space Fit Role Loadout Presets & Salvo Interception Simulator (PR 154)
// =========================================================================

export type SpaceFitPresetId =
  | "dray_hauler"
  | "corvette_escort"
  | "raider_heavy"
  | "halcyon_cruiser";

export interface SpaceFitPresetMeta {
  id: SpaceFitPresetId;
  shortLabel: string;
  label: string;
}

export const SPACE_FIT_PRESETS: ReadonlyArray<SpaceFitPresetMeta> = [
  { id: "dray_hauler", shortLabel: "Dray Hauler", label: "Dray bulk hauler" },
  { id: "corvette_escort", shortLabel: "Customs Corvette", label: "Republic Customs corvette" },
  { id: "raider_heavy", shortLabel: "Belt Raider", label: "Belt raider" },
  { id: "halcyon_cruiser", shortLabel: "Halcyon Cruiser", label: "Halcyon cruiser" },
];

export const TORPEDO_WARHEAD_DAMAGE = 180;

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

export function buildSpaceFitPresetDef(presetId: SpaceFitPresetId): Record<string, unknown> {
  if (presetId === "corvette_escort") {
    return {
      label: "Republic Customs corvette",
      unit: "tacsim.unit.corvette",
      pixel_model: "corvette",
      decoys: 6,
      rcs: {
        trans_dv_mmps_per_frame: 40,
        closure_dv_mmps_per_frame: 35,
        attitude_rate_mdeg_s_per_frame: 240,
        roll_rate_mdeg_s_per_frame: 320,
        damp_trans_mmps_per_frame: 20,
        damp_attitude_mdeg_s_per_frame: 120,
        damp_roll_mdeg_s_per_frame: 160,
        kg_per_pulse_batch: 1,
      },
      mounts: [
        { id: "torp_bow", mount: "tacsim.space_mount.twin_tubes", magazine: 8 },
        { id: "laser_1", mount: "tacsim.space_mount.turret_laser_short", modes: ["offence", "defence"], mode: "offence" },
        { id: "laser_2", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "defence" },
        { id: "rail_spinal", mount: "tacsim.space_mount.spinal_gun", magazine: 24 },
        { id: "pdc_port", mount: "tacsim.space_mount.rotary_pd", magazine: 3000 },
        { id: "pdc_stbd", mount: "tacsim.space_mount.rotary_pd", magazine: 3000 },
      ],
    };
  }
  if (presetId === "raider_heavy") {
    return {
      label: "Belt raider",
      unit: "tacsim.unit.raider_heavy",
      pixel_model: "raider",
      decoys: 6,
      rcs: {
        trans_dv_mmps_per_frame: 35,
        closure_dv_mmps_per_frame: 30,
        attitude_rate_mdeg_s_per_frame: 210,
        roll_rate_mdeg_s_per_frame: 280,
        damp_trans_mmps_per_frame: 18,
        damp_attitude_mdeg_s_per_frame: 105,
        damp_roll_mdeg_s_per_frame: 140,
        kg_per_pulse_batch: 1,
      },
      mounts: [
        { id: "torp_bow", mount: "tacsim.space_mount.twin_tubes", magazine: 8 },
        { id: "laser_1", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
        { id: "laser_2", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "defence" },
        { id: "rail_spinal", mount: "tacsim.space_mount.spinal_gun_slow", magazine: 24 },
        { id: "pdc_port", mount: "tacsim.space_mount.rotary_pd", magazine: 3000 },
        { id: "pdc_stbd", mount: "tacsim.space_mount.rotary_pd", magazine: 3000 },
      ],
    };
  }
  if (presetId === "halcyon_cruiser") {
    return {
      label: "Halcyon cruiser",
      unit: "tacsim.unit.halcyon",
      pixel_model: "halcyon",
      decoys: 8,
      rcs: {
        trans_dv_mmps_per_frame: 18,
        closure_dv_mmps_per_frame: 15,
        attitude_rate_mdeg_s_per_frame: 100,
        roll_rate_mdeg_s_per_frame: 140,
        damp_trans_mmps_per_frame: 9,
        damp_attitude_mdeg_s_per_frame: 50,
        damp_roll_mdeg_s_per_frame: 70,
        kg_per_pulse_batch: 2,
      },
      mounts: [
        { id: "torp_bow", mount: "tacsim.space_mount.twin_tubes", magazine: 16 },
        { id: "laser_dorsal", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
        { id: "laser_ventral", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
        { id: "rail_spinal", mount: "tacsim.space_mount.spinal_gun", magazine: 32 },
        { id: "pdc_port", mount: "tacsim.space_mount.rotary_pd", magazine: 4000 },
        { id: "pdc_stbd", mount: "tacsim.space_mount.rotary_pd", magazine: 4000 },
        { id: "pdc_dorsal", mount: "tacsim.space_mount.rotary_pd", magazine: 4000 },
        { id: "pdc_ventral", mount: "tacsim.space_mount.rotary_pd", magazine: 4000 },
      ],
    };
  }
  return {
    label: "Dray bulk hauler",
    unit: "tacsim.unit.dray",
    pixel_model: "freighter",
    decoys: 4,
    rcs: {
      trans_dv_mmps_per_frame: 30,
      closure_dv_mmps_per_frame: 25,
      attitude_rate_mdeg_s_per_frame: 180,
      roll_rate_mdeg_s_per_frame: 240,
      damp_trans_mmps_per_frame: 15,
      damp_attitude_mdeg_s_per_frame: 90,
      damp_roll_mdeg_s_per_frame: 120,
      kg_per_pulse_batch: 1,
    },
    mounts: [
      { id: "laser_dorsal", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
      { id: "laser_ventral", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
      { id: "pdc_dorsal", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
      { id: "pdc_ventral", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
    ],
  };
}

/** Immutably applies a canonical 100%-readiness space_fit loadout preset. */
export function applySpaceFitPreset(
  doc: JsonValue,
  entryId: string,
  presetId: SpaceFitPresetId,
): JsonValue {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);
  const entry = asRecord(entries[entryId]);
  if (entry.kind !== "space_fit") return doc;
  const oldDef = asRecord(entry.def);
  const nextDef = buildSpaceFitPresetDef(presetId);
  if (typeof oldDef.note === "string" && oldDef.note.length > 0) {
    nextDef.note = oldDef.note;
  }
  entry.def = nextDef;
  entries[entryId] = entry;
  next.entries = entries;
  return next as JsonValue;
}

export type SalvoInterceptVerdict = "clean_stop" | "partial_leak" | "overwhelmed";

export interface SalvoInterceptionReport {
  incomingTorpedoes: number;
  useDecoy: boolean;
  decoyDiverted: number;
  laserIntercepted: number;
  pdcIntercepted: number;
  leakers: number;
  leakerDamage: number;
  interceptPct: number;
  verdict: SalvoInterceptVerdict;
}

/**
 * Simulates Doc 49 CC.8 layered torpedo salvo interception (decoy diversion +
 * defense-posture lasers at 45 km + rotary point-defense pairs at 4 km).
 */
export function simulateSalvoInterception(
  def: JsonValue | null,
  incomingTorpedoes = 2,
  useDecoy = false,
): SalvoInterceptionReport {
  const incoming = Math.max(1, Math.min(16, Math.round(incomingTorpedoes)));
  const audit = analyzeSpaceFit(def);
  let rem = incoming;
  const decoyDiverted = useDecoy && audit.decoys > 0 ? Math.min(1, rem) : 0;
  rem -= decoyDiverted;
  const laserIntercepted = Math.min(rem, audit.defenseLasers);
  rem -= laserIntercepted;
  const pdcCapacity = Math.floor(audit.rotaryPds / 2);
  const pdcIntercepted = Math.min(rem, pdcCapacity);
  rem -= pdcIntercepted;
  const leakers = rem;
  const leakerDamage = leakers * TORPEDO_WARHEAD_DAMAGE;
  const interceptPct = roundAwayFromZero(((incoming - leakers) / incoming) * 100);
  const verdict: SalvoInterceptVerdict =
    leakers === 0 ? "clean_stop" : leakers < incoming ? "partial_leak" : "overwhelmed";

  return {
    incomingTorpedoes: incoming,
    useDecoy,
    decoyDiverted,
    laserIntercepted,
    pdcIntercepted,
    leakers,
    leakerDamage,
    interceptPct,
    verdict,
  };
}

// =========================================================================
// Space Fit Fleet Readiness Scorecard & 1-Click 6-Stage Pack Healer (PR 201)
// =========================================================================

export const CANONICAL_SPACE_MOUNTS_PACK_ID = "tacsim.pack.space_mounts";

export const CANONICAL_SPACE_MOUNT_IDS: ReadonlyArray<string> = [
  "tacsim.space_mount.rotary_pd",
  "tacsim.space_mount.spinal_gun",
  "tacsim.space_mount.spinal_gun_slow",
  "tacsim.space_mount.turret_laser",
  "tacsim.space_mount.turret_laser_short",
  "tacsim.space_mount.twin_tubes",
];

export type SpaceFitReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface SpaceFitUnitRef {
  unit_id: string;
  label?: string;
  class?: string;
  is_ship?: boolean;
}

export interface SpaceFitPackReadinessReport {
  isSpaceFitPack: boolean;
  fitCount: number;
  warshipCount: number;
  haulerCount: number;
  unscreenedCount: number;
  unscreenedFitIds: string[];
  unbalancedRcsFitIds: string[];
  unknownMountRefCount: number;
  unknownMountFitIds: string[];
  unknownUnitRefFitIds: string[];
  missingSpaceMountsRequire: boolean;
  eligibleShipUnitCount: number;
  coveredShipUnitCount: number;
  uncoveredShipUnitIds: string[];
  fleetCoveragePct: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: SpaceFitReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface SpaceFitPackHealResult {
  doc: JsonValue;
  changed: boolean;
  repairedMountRefs: number;
  repairedUnitRefs: number;
  repairedFitFields: number;
  screenedHulls: number;
  synthesizedFits: number;
  pinnedManifestRequires: number;
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: SpaceFitReadinessGrade;
  gradeAfter: SpaceFitReadinessGrade;
  summary: string;
}

function ordinalCompare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function spaceFitGradeFromScore(score: number): SpaceFitReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Identifies ship hulls in the unit catalog eligible for dedicated Doc 49 space fits.
 * Excludes unfielded recovery lifters (e.g. Tycho lifter) and stations/drones/targets.
 */
export function isSpaceFitEligibleShipUnit(unit: SpaceFitUnitRef | null | undefined): boolean {
  if (!unit || !unit.is_ship) return false;
  const id = typeof unit.unit_id === "string" ? unit.unit_id.trim().toLowerCase() : "";
  if (!id) return false;
  const cls = typeof unit.class === "string" ? unit.class.trim().toLowerCase() : "";
  if (cls === "station" || cls === "drone") return false;
  if (
    id.includes("lifter") ||
    id.includes("station") ||
    id.includes("drone") ||
    id.includes("target")
  ) {
    return false;
  }
  return true;
}

function docHasSpaceMountsRequire(docObj: Record<string, unknown>): boolean {
  const manifest = asRecord(docObj.manifest);
  const reqs = Array.isArray(manifest.requires) ? manifest.requires : [];
  for (const r of reqs) {
    const rec = asRecord(r);
    if (typeof rec.id === "string" && rec.id.trim() === CANONICAL_SPACE_MOUNTS_PACK_ID) {
      return true;
    }
  }
  return false;
}

function inferCanonicalSpaceMountRef(mountId: string, rawRef: string): string {
  const hay = `${mountId} ${rawRef}`.toLowerCase();
  if (hay.includes("laser") || hay.includes("beam") || hay.includes("turret")) {
    return hay.includes("short")
      ? "tacsim.space_mount.turret_laser_short"
      : "tacsim.space_mount.turret_laser";
  }
  if (hay.includes("torp") || hay.includes("tube") || hay.includes("missile")) {
    return "tacsim.space_mount.twin_tubes";
  }
  if (hay.includes("spinal") || hay.includes("rail") || hay.includes("coil")) {
    return hay.includes("slow")
      ? "tacsim.space_mount.spinal_gun_slow"
      : "tacsim.space_mount.spinal_gun";
  }
  return "tacsim.space_mount.rotary_pd";
}

function pickSpaceFitPresetForUnit(unitId: string, unitClass?: string): SpaceFitPresetId {
  const id = unitId.toLowerCase();
  const cls = (unitClass ?? "").toLowerCase();
  if (id.includes("halcyon") || id.includes("cruiser")) return "halcyon_cruiser";
  if (id.includes("raider")) return "raider_heavy";
  if (
    id.includes("corvette") ||
    id.includes("frigate") ||
    id.includes("destroyer") ||
    id.includes("escort") ||
    id.includes("picket") ||
    cls === "capital"
  ) {
    return "corvette_escort";
  }
  return "dray_hauler";
}

function resolveCanonicalShipUnitId(
  fitId: string,
  knownUnits: Set<string>,
  sortedKnownUnits: string[],
  eligibleShipUnitIds: string[],
): string {
  const suffix = fitId.startsWith("tacsim.space_fit.")
    ? fitId.slice("tacsim.space_fit.".length)
    : fitId;
  const lower = suffix.toLowerCase();
  if (knownUnits.size > 0) {
    const direct = `tacsim.unit.${suffix}`;
    if (knownUnits.has(direct)) return direct;
    const keywords = ["halcyon", "raider", "corvette", "dray_p", "dray"];
    for (const kw of keywords) {
      if (lower.includes(kw)) {
        const hitShip = eligibleShipUnitIds.find((u) => u.toLowerCase().includes(kw));
        if (hitShip) return hitShip;
        const hitAny = sortedKnownUnits.find((u) => u.toLowerCase().includes(kw));
        if (hitAny) return hitAny;
      }
    }
    if (eligibleShipUnitIds.length > 0) return eligibleShipUnitIds[0]!;
    return sortedKnownUnits[0]!;
  }
  if (lower.includes("halcyon")) return "tacsim.unit.halcyon";
  if (lower.includes("raider")) return "tacsim.unit.raider_heavy";
  if (lower.includes("corvette")) return "tacsim.unit.corvette";
  if (lower.includes("dray_p")) return "tacsim.unit.dray_p";
  return "tacsim.unit.dray";
}

function buildSpaceFitEntrySlug(unitId: string): string {
  const stripped = unitId.startsWith("tacsim.unit.")
    ? unitId.slice("tacsim.unit.".length)
    : unitId;
  const cleaned = stripped.replace(/[^A-Za-z0-9_]+/g, "_").replace(/^_+|_+$/g, "");
  return cleaned.length > 0 ? cleaned : "ship";
}

/**
 * Evaluates fleet-wide readiness across all `space_fit` entries in a pack:
 * salvo screen coverage, 6-DOF RCS balance, dangling mount/unit refs,
 * `tacsim.pack.space_mounts` manifest pin, and eligible ship hull coverage.
 */
export function analyzeSpaceFitPackReadiness(
  doc: JsonValue | null,
  unitsCatalog: ReadonlyArray<SpaceFitUnitRef> = [],
  knownMountIds: ReadonlyArray<string> = [],
): SpaceFitPackReadinessReport {
  const obj = asRecord(doc);
  const entries = asRecord(obj.entries);
  const manifest = asRecord(obj.manifest);
  const hasManifest = Object.keys(manifest).length > 0;
  const manifestId = typeof manifest.id === "string" ? manifest.id : "";

  const validMounts = new Set<string>(CANONICAL_SPACE_MOUNT_IDS);
  for (const m of knownMountIds) {
    if (typeof m === "string" && m.trim().length > 0) validMounts.add(m.trim());
  }

  const knownUnits = new Set<string>();
  const eligibleMap = new Map<string, SpaceFitUnitRef>();
  for (const u of unitsCatalog) {
    if (!u || typeof u.unit_id !== "string") continue;
    const uid = u.unit_id.trim();
    if (!uid) continue;
    knownUnits.add(uid);
    if (isSpaceFitEligibleShipUnit(u) && !eligibleMap.has(uid)) {
      eligibleMap.set(uid, u);
    }
  }
  const eligibleShipUnitIds = Array.from(eligibleMap.keys()).sort(ordinalCompare);

  const fitIds = Object.keys(entries)
    .filter((k) => asRecord(entries[k]).kind === "space_fit")
    .sort(ordinalCompare);

  let warshipCount = 0;
  let haulerCount = 0;
  let unscreenedCount = 0;
  const unscreenedFitIds: string[] = [];
  const unbalancedRcsFitIds: string[] = [];
  let unknownMountRefCount = 0;
  const unknownMountFitIds: string[] = [];
  const unknownUnitRefFitIds: string[] = [];
  const coveredUnits = new Set<string>();
  let usesCanonicalSpaceMounts = false;
  let totalErrors = 0;
  let totalWarnings = 0;

  for (const fitId of fitIds) {
    const entry = asRecord(entries[fitId]);
    const def = asRecord(entry.def);
    const fitRep = analyzeSpaceFit(def as JsonValue);

    if (fitRep.screenRating === "warship") warshipCount++;
    else if (fitRep.screenRating === "hauler") haulerCount++;
    else {
      unscreenedCount++;
      unscreenedFitIds.push(fitId);
    }
    if (!fitRep.rcsBalanced) {
      unbalancedRcsFitIds.push(fitId);
    }

    for (const f of fitRep.findings) {
      if (f.severity === "error") totalErrors++;
      else totalWarnings++;
    }

    const unitRef = typeof def.unit === "string" ? def.unit.trim() : "";
    if (!unitRef || (knownUnits.size > 0 && !knownUnits.has(unitRef))) {
      unknownUnitRefFitIds.push(fitId);
      totalErrors++;
    } else {
      coveredUnits.add(unitRef);
    }

    const mounts = Array.isArray(def.mounts) ? def.mounts : [];
    let fitHasUnknownMount = false;
    for (const rawM of mounts) {
      const m = asRecord(rawM);
      const mRef = typeof m.mount === "string" ? m.mount.trim() : "";
      if (mRef.startsWith("tacsim.space_mount.")) {
        usesCanonicalSpaceMounts = true;
      }
      if (!mRef || !validMounts.has(mRef)) {
        unknownMountRefCount++;
        totalErrors++;
        fitHasUnknownMount = true;
      }
    }
    if (fitHasUnknownMount) {
      unknownMountFitIds.push(fitId);
    }
  }

  let coveredShipUnitCount = 0;
  const uncoveredShipUnitIds: string[] = [];
  for (const uid of eligibleShipUnitIds) {
    if (coveredUnits.has(uid)) {
      coveredShipUnitCount++;
    } else {
      uncoveredShipUnitIds.push(uid);
      totalWarnings++;
    }
  }

  const missingSpaceMountsRequire =
    hasManifest && usesCanonicalSpaceMounts && !docHasSpaceMountsRequire(obj);
  if (missingSpaceMountsRequire) {
    totalWarnings++;
  }

  const fitCount = fitIds.length;
  const isSpaceFitPack = fitCount > 0 || manifestId.includes("space_fit");
  const fleetCoveragePct =
    eligibleShipUnitIds.length === 0
      ? fitCount > 0
        ? 100
        : 0
      : roundAwayFromZero((coveredShipUnitCount / eligibleShipUnitIds.length) * 100);

  const readinessScore =
    fitCount === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - totalErrors * 15 - totalWarnings * 6));
  const grade = spaceFitGradeFromScore(readinessScore);
  const readyForRelease =
    fitCount > 0 && totalErrors === 0 && totalWarnings === 0 && readinessScore >= 90;
  const autoFixableCount =
    fitCount > 0 || uncoveredShipUnitIds.length > 0 ? totalErrors + totalWarnings : 0;

  let nextPriorityAction: string;
  if (fitCount === 0 && uncoveredShipUnitIds.length === 0) {
    nextPriorityAction = "Add a space_fit entry or apply a hull loadout preset.";
  } else if (fitCount === 0 && uncoveredShipUnitIds.length > 0) {
    nextPriorityAction = `Synthesize space fits for ${uncoveredShipUnitIds.length} uncovered ship hull(s).`;
  } else if (unknownMountRefCount > 0) {
    nextPriorityAction = `Repair ${unknownMountRefCount} dangling space mount reference(s) across ${unknownMountFitIds.length} fit(s).`;
  } else if (unknownUnitRefFitIds.length > 0) {
    nextPriorityAction = `Rebind ${unknownUnitRefFitIds.length} space fit(s) targeting unknown hull unit(s).`;
  } else if (totalErrors > 0) {
    nextPriorityAction = `Fix ${totalErrors} space fit compliance error(s) (modes, magazines, mount IDs, or RCS).`;
  } else if (unscreenedCount > 0) {
    nextPriorityAction = `Screen ${unscreenedCount} unscreened hull(s) to at least 1.0 torp/salvo capacity.`;
  } else if (unbalancedRcsFitIds.length > 0) {
    nextPriorityAction = `Balance 6-DOF RCS damping ratios on ${unbalancedRcsFitIds.length} fit(s).`;
  } else if (uncoveredShipUnitIds.length > 0) {
    nextPriorityAction = `Add canonical space fits for ${uncoveredShipUnitIds.length} uncovered ship hull(s).`;
  } else if (missingSpaceMountsRequire) {
    nextPriorityAction = "Pin tacsim.pack.space_mounts in manifest.requires.";
  } else if (totalWarnings > 0) {
    nextPriorityAction = `Resolve ${totalWarnings} remaining space fit warning(s) (decoys or PDC magazines).`;
  } else {
    nextPriorityAction = `All ${fitCount} space fit(s) pass Doc 49 salvo screen, RCS damping, and catalog checks.`;
  }

  return {
    isSpaceFitPack,
    fitCount,
    warshipCount,
    haulerCount,
    unscreenedCount,
    unscreenedFitIds,
    unbalancedRcsFitIds,
    unknownMountRefCount,
    unknownMountFitIds,
    unknownUnitRefFitIds,
    missingSpaceMountsRequire,
    eligibleShipUnitCount: eligibleShipUnitIds.length,
    coveredShipUnitCount,
    uncoveredShipUnitIds,
    fleetCoveragePct,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent 6-stage space-fit fleet healer:
 * 1. Repairs dangling `mounts[*].mount` refs to canonical `tacsim.space_mount.*`.
 * 2. Rebinds empty/unknown `def.unit` refs to valid ship units.
 * 3. Runs `repairSpaceFit` on every fit (IDs, laser modes, magazines, decoys, RCS).
 * 4. Screens any `UNSCREENED_HULL` fit to >= 1.0 torp/salvo (flips dual-mode laser or adds rotary PD).
 * 5. Synthesizes canonical `space_fit` entries for uncovered eligible ship hulls.
 * 6. Pins `tacsim.pack.space_mounts` in `manifest.requires` when missing.
 */
export function healSpaceFitPack(
  doc: JsonValue,
  unitsCatalog: ReadonlyArray<SpaceFitUnitRef> = [],
  knownMountIds: ReadonlyArray<string> = [],
): SpaceFitPackHealResult {
  const before = analyzeSpaceFitPackReadiness(doc, unitsCatalog, knownMountIds);
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      repairedMountRefs: 0,
      repairedUnitRefs: 0,
      repairedFitFields: 0,
      screenedHulls: 0,
      synthesizedFits: 0,
      pinnedManifestRequires: 0,
      totalActions: 0,
      scoreBefore: before.readinessScore,
      scoreAfter: before.readinessScore,
      gradeBefore: before.grade,
      gradeAfter: before.grade,
      summary: "No space-fit document available to heal.",
    };
  }

  const validMounts = new Set<string>(CANONICAL_SPACE_MOUNT_IDS);
  for (const m of knownMountIds) {
    if (typeof m === "string" && m.trim().length > 0) validMounts.add(m.trim());
  }

  const knownUnits = new Set<string>();
  const eligibleMap = new Map<string, SpaceFitUnitRef>();
  for (const u of unitsCatalog) {
    if (!u || typeof u.unit_id !== "string") continue;
    const uid = u.unit_id.trim();
    if (!uid) continue;
    knownUnits.add(uid);
    if (isSpaceFitEligibleShipUnit(u) && !eligibleMap.has(uid)) {
      eligibleMap.set(uid, u);
    }
  }
  const sortedKnownUnits = Array.from(knownUnits).sort(ordinalCompare);
  const eligibleShipUnitIds = Array.from(eligibleMap.keys()).sort(ordinalCompare);

  let workingDoc = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entriesObj = asRecord(workingDoc.entries);
  workingDoc.entries = entriesObj;

  const existingFitIds = Object.keys(entriesObj)
    .filter((k) => asRecord(entriesObj[k]).kind === "space_fit")
    .sort(ordinalCompare);

  let repairedMountRefs = 0;
  let repairedUnitRefs = 0;
  let repairedFitFields = 0;
  let screenedHulls = 0;
  let synthesizedFits = 0;
  let pinnedManifestRequires = 0;

  // Stage 1: Repair dangling mounts[*].mount refs
  for (const fitId of existingFitIds) {
    const entry = asRecord(entriesObj[fitId]);
    const def = asRecord(entry.def);
    if (Array.isArray(def.mounts)) {
      for (let i = 0; i < def.mounts.length; i++) {
        const m = { ...asRecord(def.mounts[i]) };
        const mId = typeof m.id === "string" ? m.id : "";
        const mRef = typeof m.mount === "string" ? m.mount.trim() : "";
        if (!mRef || !validMounts.has(mRef)) {
          const canonical = inferCanonicalSpaceMountRef(mId, mRef);
          m.mount = canonical;
          if (canonical.includes("laser")) {
            const declared = Array.isArray(m.modes)
              ? m.modes.filter((x): x is string => typeof x === "string")
              : [];
            if (declared.length === 0) {
              m.modes = ["offence", "defence"];
            }
            const curMode = typeof m.mode === "string" ? m.mode : "";
            if (curMode !== "defence" && curMode !== "offence") {
              m.mode = "defence";
            }
          }
          def.mounts[i] = m;
          repairedMountRefs++;
        }
      }
      entry.def = def;
      entriesObj[fitId] = entry;
    }
  }

  // Stage 2: Repair empty or unknown def.unit refs
  for (const fitId of existingFitIds) {
    const entry = asRecord(entriesObj[fitId]);
    const def = asRecord(entry.def);
    const unitRef = typeof def.unit === "string" ? def.unit.trim() : "";
    if (!unitRef || (knownUnits.size > 0 && !knownUnits.has(unitRef))) {
      def.unit = resolveCanonicalShipUnitId(
        fitId,
        knownUnits,
        sortedKnownUnits,
        eligibleShipUnitIds,
      );
      entry.def = def;
      entriesObj[fitId] = entry;
      repairedUnitRefs++;
    }
  }

  // Stage 3: Run repairSpaceFit on every existing space_fit
  for (const fitId of existingFitIds) {
    const res = repairSpaceFit(workingDoc as JsonValue, fitId);
    if (res.fixedCount > 0) {
      workingDoc = res.doc as Record<string, unknown>;
      repairedFitFields += res.fixedCount;
    }
  }

  // Stage 4: Screen any UNSCREENED_HULL fits to >= 1.0 torp/salvo
  const entriesAfterRepair = asRecord(workingDoc.entries);
  for (const fitId of existingFitIds) {
    const entry = asRecord(entriesAfterRepair[fitId]);
    const def = asRecord(entry.def);
    let fitRep = analyzeSpaceFit(def as JsonValue);
    if (fitRep.screenRating !== "unscreened") continue;

    // Try flipping one eligible dual-mode laser to defence first
    const flipped = flipDualModeLaserPosture(workingDoc as JsonValue, fitId, "defence");
    const flippedDef = asRecord(asRecord(asRecord(flipped).entries)[fitId]).def as JsonValue;
    const flippedRep = analyzeSpaceFit(flippedDef);
    if (flippedRep.screenCapacity > fitRep.screenCapacity) {
      workingDoc = flipped as Record<string, unknown>;
      fitRep = flippedRep;
    }

    const curEntries = asRecord(workingDoc.entries);
    const curEntry = asRecord(curEntries[fitId]);
    const curDef = asRecord(curEntry.def);
    const mounts = Array.isArray(curDef.mounts) ? [...curDef.mounts] : [];
    const seenIds = new Set<string>();
    for (const rawM of mounts) {
      const id = typeof asRecord(rawM).id === "string" ? String(asRecord(rawM).id) : "";
      if (id) seenIds.add(id);
    }

    const preferredPdcIds = ["pdc_dorsal", "pdc_ventral", "pdc_port", "pdc_stbd"];
    while (fitRep.screenCapacity < 1.0) {
      let nextId = preferredPdcIds.find((cand) => !seenIds.has(cand));
      if (!nextId) {
        let idx = 1;
        while (seenIds.has(`pdc_${idx}`)) idx++;
        nextId = `pdc_${idx}`;
      }
      seenIds.add(nextId);
      mounts.push({
        id: nextId,
        mount: "tacsim.space_mount.rotary_pd",
        magazine: 2000,
      });
      curDef.mounts = mounts;
      fitRep = analyzeSpaceFit(curDef as JsonValue);
    }
    curDef.mounts = mounts;
    curEntry.def = curDef;
    curEntries[fitId] = curEntry;
    workingDoc.entries = curEntries;
    screenedHulls++;
  }

  // Stage 5: Synthesize canonical space_fit entries for uncovered eligible ship hulls
  const entriesForSynth = asRecord(workingDoc.entries);
  const coveredUnits = new Set<string>();
  for (const key of Object.keys(entriesForSynth)) {
    const entry = asRecord(entriesForSynth[key]);
    if (entry.kind !== "space_fit") continue;
    const unitRef = typeof asRecord(entry.def).unit === "string" ? String(asRecord(entry.def).unit).trim() : "";
    if (unitRef) coveredUnits.add(unitRef);
  }
  for (const uid of eligibleShipUnitIds) {
    if (coveredUnits.has(uid)) continue;
    const u = eligibleMap.get(uid)!;
    const presetId = pickSpaceFitPresetForUnit(uid, u.class);
    const synthDef = buildSpaceFitPresetDef(presetId);
    synthDef.unit = uid;
    synthDef.label = u.label && u.label.trim().length > 0 ? u.label.trim() : uid;

    const baseId = `tacsim.space_fit.${buildSpaceFitEntrySlug(uid)}`;
    let newId = baseId;
    let suffix = 2;
    while (Object.prototype.hasOwnProperty.call(entriesForSynth, newId)) {
      newId = `${baseId}_${suffix}`;
      suffix++;
    }
    entriesForSynth[newId] = { kind: "space_fit", def: synthDef };
    coveredUnits.add(uid);
    synthesizedFits++;
  }
  workingDoc.entries = entriesForSynth;

  // Stage 6: Pin tacsim.pack.space_mounts in manifest.requires if missing
  const manifestObj = asRecord(workingDoc.manifest);
  if (Object.keys(manifestObj).length > 0 && !docHasSpaceMountsRequire(workingDoc)) {
    let usesCanonicalMounts = false;
    for (const key of Object.keys(entriesForSynth)) {
      const entry = asRecord(entriesForSynth[key]);
      if (entry.kind !== "space_fit") continue;
      const mounts = Array.isArray(asRecord(entry.def).mounts)
        ? (asRecord(entry.def).mounts as unknown[])
        : [];
      for (const rawM of mounts) {
        const mRef = typeof asRecord(rawM).mount === "string" ? String(asRecord(rawM).mount).trim() : "";
        if (mRef.startsWith("tacsim.space_mount.")) {
          usesCanonicalMounts = true;
          break;
        }
      }
      if (usesCanonicalMounts) break;
    }
    if (usesCanonicalMounts) {
      const reqs = Array.isArray(manifestObj.requires) ? [...manifestObj.requires] : [];
      reqs.push({ id: CANONICAL_SPACE_MOUNTS_PACK_ID, version: 1 });
      manifestObj.requires = reqs;
      workingDoc.manifest = manifestObj;
      pinnedManifestRequires = 1;
    }
  }

  const totalActions =
    repairedMountRefs +
    repairedUnitRefs +
    repairedFitFields +
    screenedHulls +
    synthesizedFits +
    pinnedManifestRequires;
  const changed = totalActions > 0;
  const outDoc = changed ? (workingDoc as JsonValue) : doc;
  const after = analyzeSpaceFitPackReadiness(outDoc, unitsCatalog, knownMountIds);
  const summary = changed
    ? `Healed space fit fleet pack (${totalActions} action(s): ${repairedMountRefs} mount ref(s), ${repairedUnitRefs} unit ref(s), ${repairedFitFields} fit field(s), ${screenedHulls} screened hull(s), ${synthesizedFits} synthesized fit(s), ${pinnedManifestRequires} manifest pin(s); ${before.readinessScore}% ${before.grade} -> ${after.readinessScore}% ${after.grade}).`
    : `Space fit fleet pack already clean (${after.readinessScore}% Grade ${after.grade}).`;

  return {
    doc: outDoc,
    changed,
    repairedMountRefs,
    repairedUnitRefs,
    repairedFitFields,
    screenedHulls,
    synthesizedFits,
    pinnedManifestRequires,
    totalActions,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    gradeBefore: before.grade,
    gradeAfter: after.grade,
    summary,
  };
}
