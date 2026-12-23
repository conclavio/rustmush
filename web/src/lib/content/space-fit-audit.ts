// Space Fit Torpedo Salvo Screen, Magazine Endurance & 6-DOF RCS Damping Auditor
// for `space/fits.json` (Doc 49 unit CC.8, Content Studio PR 44).
import type { JsonValue } from "../proto";
import { sanitizeSpaceFitMount, spaceMountMagazineCap } from "./catalog-editor";
import {
  SHIPPED_GUNS,
  layGunCatalog,
  mayMissReferences,
  spaceMountRow,
  type GunCatalog,
} from "./shipped-guns";
import {
  analyzeSpaceMountBallistics,
  analyzeSpaceMountPackReadiness,
  type SpaceMountBallisticsFamily,
} from "./space-mount-ballistics";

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

/** The eight thruster rates, each 1 to 10,000: `SpaceRcsDef::check` in
 * `crates/tacsim/src/definitions/space_mount.rs`. */
const RCS_FIELDS = [
  "trans_dv_mmps_per_frame",
  "closure_dv_mmps_per_frame",
  "attitude_rate_mdeg_s_per_frame",
  "roll_rate_mdeg_s_per_frame",
  "damp_trans_mmps_per_frame",
  "damp_attitude_mdeg_s_per_frame",
  "damp_roll_mdeg_s_per_frame",
  "kg_per_pulse_batch",
] as const;
const MAX_RCS = 10_000;

function rcsFieldRefused(rcs: Record<string, unknown>, field: string): boolean {
  const val = rcs[field];
  if (val === undefined) return false;
  return typeof val !== "number" || !(val >= 1 && val <= MAX_RCS);
}

/**
 * What the loader refuses in one slot: `SpaceFitDef::check` and `check_against` in
 * `crates/tacsim/src/definitions/space_mount.rs`. A laser names its modes and its start mode and
 * keeps no magazine. Every other family names a magazine and has no modes. A slot whose row no known
 * pack declares has an unknown family, so nothing is said of it here.
 */
function slotLoaderFaults(
  m: Record<string, unknown>,
  name: string,
  guns: GunCatalog,
): SpaceFitFinding[] {
  const row = spaceMountRow(typeof m.mount === "string" ? m.mount : "", guns);
  if (!row) return [];
  const faults: SpaceFitFinding[] = [];
  const fault = (code: string, message: string): void => {
    faults.push({ severity: "error", code, message });
  };
  const modes = Array.isArray(m.modes) ? m.modes : [];
  if (row.family === "laser") {
    if (modes.length === 0 || m.mode === undefined) {
      fault("INVALID_LASER_MODE", `Laser mount '${name}' must name its modes and its start mode.`);
    } else if (
      modes.some((x) => !row.laserModes.includes(x)) ||
      new Set(modes).size !== modes.length ||
      !modes.includes(m.mode)
    ) {
      fault(
        "INVALID_LASER_MODE",
        `Laser mount '${name}' has modes [${modes.join(", ")}] and starts in '${String(m.mode)}'; its row works in [${row.laserModes.join(", ")}].`,
      );
    }
    if (m.magazine !== undefined) {
      fault("LASER_HAS_MAGAZINE", `Laser mount '${name}' keeps no magazine, but one is set.`);
    }
    return faults;
  }
  const cap = spaceMountMagazineCap(row.family);
  if (typeof m.magazine !== "number") {
    fault("MISSING_MAGAZINE", `Mount '${name}' must name its magazine.`);
  } else if (m.magazine < 0 || m.magazine > cap) {
    fault("MAGAZINE_OUT_OF_BOUNDS", `Mount '${name}' stows ${m.magazine}; the limit is 0 to ${cap}.`);
  }
  if (modes.length > 0 || m.mode !== undefined) {
    fault("MODES_ON_NON_LASER", `Mount '${name}' is not a laser, so it has no modes.`);
  }
  return faults;
}

/**
 * Analyze a `space_fit` entry definition for torpedo salvo screen coverage,
 * point-defense/torpedo/spinal magazine endurance, and 6-DOF RCS damping ratios.
 */
export function analyzeSpaceFit(
  def: JsonValue | null,
  guns: GunCatalog = SHIPPED_GUNS,
): SpaceFitAuditReport {
  const obj = asRecord(def);
  const mounts = Array.isArray(obj.mounts) ? obj.mounts : [];
  const decoys = typeof obj.decoys === "number" ? obj.decoys : 0;

  let defenseLasers = 0;
  let offenseLasers = 0;
  let rotaryPds = 0;
  let torpedoTubes = 0;
  let spinalGuns = 0;
  let totalTorpRounds = 0;
  // Every mount fires from its own magazine, so the first one to run dry sets the time.
  let pdcBurstEnduranceS: number | null = null;
  let spinalEnduranceS: number | null = null;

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

    findings.push(...slotLoaderFaults(m, id || ref, guns));

    const row = spaceMountRow(ref, guns);
    const family = row?.family;
    const firesForS =
      row && row.burstRounds > 0
        ? Math.round((Math.floor(Math.max(0, mag) / row.burstRounds) * row.cycleMs) / 1000)
        : 0;
    if (family === "laser") {
      if (mode === "defence") defenseLasers += 1;
      else offenseLasers += 1;
    } else if (family === "point_defence") {
      rotaryPds += 1;
      pdcBurstEnduranceS = Math.min(pdcBurstEnduranceS ?? firesForS, firesForS);
      if (m.magazine === 0) {
        findings.push({
          severity: "warning",
          code: "EMPTY_WEAPON_MAGAZINE",
          message: `Rotary mount '${id || ref}' has an empty magazine (${mag} rounds).`,
        });
      } else if (mag > 0 && mag < 1000) {
        findings.push({
          severity: "warning",
          code: "LOW_PDC_MAGAZINE",
          message: `Rotary mount '${id || ref}' carries only ${mag} rounds (< 1,000 recommended).`,
        });
      }
    } else if (family === "tubes") {
      torpedoTubes += 1;
      totalTorpRounds += Math.max(0, mag);
      if (m.magazine === 0) {
        findings.push({
          severity: "warning",
          code: "EMPTY_WEAPON_MAGAZINE",
          message: `Torpedo mount '${id || ref}' has an empty magazine (${mag} torpedoes).`,
        });
      }
    } else if (family === "spinal") {
      spinalGuns += 1;
      spinalEnduranceS = Math.min(spinalEnduranceS ?? firesForS, firesForS);
      if (m.magazine === 0) {
        findings.push({
          severity: "warning",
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
  if (RCS_FIELDS.some((field) => rcsFieldRefused(rcs, field))) {
    findings.push({
      severity: "error",
      code: "NON_POSITIVE_RCS_RATE",
      message: `Thruster rates and pulse propellant mass must each lie in 1 to ${MAX_RCS}.`,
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

  const torpedoSalvos = Math.floor(totalTorpRounds / 2);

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
    pdcBurstEnduranceS: pdcBurstEnduranceS ?? 0,
    torpedoSalvos,
    spinalEnduranceS: spinalEnduranceS ?? 0,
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
  guns: GunCatalog = SHIPPED_GUNS,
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
    if (spaceMountRow(ref, guns)?.family === "laser" && supportsTarget && curMode !== targetMode) {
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
 * Mend what the loader refuses in one space fit, and nothing else (Q-53-21): slot ids, laser
 * modes, magazines and thruster rates out of bounds. Screening, decoys, thin magazines and
 * damping are design, so the audit reports them and this leaves them alone.
 */
export function repairSpaceFit(
  doc: JsonValue,
  entryId: string,
  guns: GunCatalog = SHIPPED_GUNS,
): { doc: JsonValue; fixedCount: number } {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const def = asRecord(asRecord(asRecord(next.entries)[entryId]).def);
  if (Object.keys(def).length === 0) return { doc, fixedCount: 0 };

  let fixedCount = 0;
  if (Array.isArray(def.mounts)) {
    const mounts = def.mounts.map(asRecord);
    const allIds = new Set(mounts.map((m) => String(m.id ?? "")));
    const earlier = new Set<string>();
    def.mounts = mounts.map((m) => {
      const repeated = earlier.has(String(m.id ?? "").trim());
      const fixed = sanitizeSpaceFitMount(m, repeated ? allIds : earlier, guns);
      for (const key of ["id", "mount", "magazine", "modes", "mode"]) {
        if (JSON.stringify(fixed[key]) !== JSON.stringify(m[key])) fixedCount++;
      }
      earlier.add(String(fixed.id));
      allIds.add(String(fixed.id));
      return fixed;
    });
  }

  const rcs = asRecord(def.rcs);
  for (const field of RCS_FIELDS) {
    if (!rcsFieldRefused(rcs, field)) continue;
    const val = typeof rcs[field] === "number" ? rcs[field] : 1;
    rcs[field] = Math.max(1, Math.min(MAX_RCS, val));
    fixedCount++;
  }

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
  guns: GunCatalog = SHIPPED_GUNS,
): SalvoInterceptionReport {
  const incoming = Math.max(1, Math.min(16, Math.round(incomingTorpedoes)));
  const audit = analyzeSpaceFit(def, guns);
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
// Space Fit Fleet Readiness Scorecard & Pack Healer (PR 201)
// =========================================================================

export const CANONICAL_SPACE_MOUNTS_PACK_ID = "tacsim.pack.space_mounts";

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

/** `knownUnits` are the server's; without them no hull is called unknown. */
function isUnknownUnitRef(
  unitRef: string,
  knownUnits: ReadonlySet<string>,
  guns: GunCatalog,
  mayMiss: boolean,
): boolean {
  if (!unitRef) return true;
  return knownUnits.size > 0 && !mayMiss && !knownUnits.has(unitRef) && !guns.units.has(unitRef);
}

/**
 * Evaluates fleet-wide readiness across all `space_fit` entries in a pack:
 * salvo screen coverage, 6-DOF RCS balance, dangling mount/unit refs,
 * `tacsim.pack.space_mounts` manifest pin, and eligible ship hull coverage.
 */
export function analyzeSpaceFitPackReadiness(
  doc: JsonValue | null,
  unitsCatalog: ReadonlyArray<SpaceFitUnitRef> = [],
  guns: GunCatalog = SHIPPED_GUNS,
): SpaceFitPackReadinessReport {
  const obj = asRecord(doc);
  const entries = asRecord(obj.entries);
  const manifest = asRecord(obj.manifest);
  const hasManifest = Object.keys(manifest).length > 0;
  const manifestId = typeof manifest.id === "string" ? manifest.id : "";
  const mayMiss = mayMissReferences(doc, guns);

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
    const fitRep = analyzeSpaceFit(def as JsonValue, guns);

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
    if (isUnknownUnitRef(unitRef, knownUnits, guns, mayMiss)) {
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
      if (!mRef || (!mayMiss && !guns.mounts.has(mRef))) {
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
      // Shown, not scored: one pack cannot see the fits that other packs hold.
      uncoveredShipUnitIds.push(uid);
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
  const autoFixableCount = totalErrors + (missingSpaceMountsRequire ? 1 : 0);

  let nextPriorityAction: string;
  if (fitCount === 0) {
    nextPriorityAction = "Add a space_fit entry or apply a hull loadout preset.";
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
 * Mend what the loader refuses in a pack of space fits, and nothing else (Q-53-21):
 * 1. `mounts[*].mount` refs that no known pack declares.
 * 2. Empty or unknown `def.unit` refs.
 * 3. `repairSpaceFit` on every fit.
 * 4. The `tacsim.pack.space_mounts` pin in `manifest.requires` when it is missing.
 */
export function healSpaceFitPack(
  doc: JsonValue,
  unitsCatalog: ReadonlyArray<SpaceFitUnitRef> = [],
  guns: GunCatalog = SHIPPED_GUNS,
): SpaceFitPackHealResult {
  const before = analyzeSpaceFitPackReadiness(doc, unitsCatalog, guns);
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      repairedMountRefs: 0,
      repairedUnitRefs: 0,
      repairedFitFields: 0,
      pinnedManifestRequires: 0,
      totalActions: 0,
      scoreBefore: before.readinessScore,
      scoreAfter: before.readinessScore,
      gradeBefore: before.grade,
      gradeAfter: before.grade,
      summary: "No space-fit document available to heal.",
    };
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
  const mayMiss = mayMissReferences(doc, guns);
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
        if (!mRef || (!mayMiss && !guns.mounts.has(mRef))) {
          m.mount = inferCanonicalSpaceMountRef(mId, mRef);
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
    if (isUnknownUnitRef(unitRef, knownUnits, guns, mayMiss)) {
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
    const res = repairSpaceFit(workingDoc as JsonValue, fitId, guns);
    if (res.fixedCount > 0) {
      workingDoc = res.doc as Record<string, unknown>;
      repairedFitFields += res.fixedCount;
    }
  }

  // Stage 4: Pin tacsim.pack.space_mounts in manifest.requires if missing
  const manifestObj = asRecord(workingDoc.manifest);
  const fittedEntries = asRecord(workingDoc.entries);
  if (Object.keys(manifestObj).length > 0 && !docHasSpaceMountsRequire(workingDoc)) {
    let usesCanonicalMounts = false;
    for (const key of Object.keys(fittedEntries)) {
      const entry = asRecord(fittedEntries[key]);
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
    pinnedManifestRequires;
  const changed = totalActions > 0;
  const outDoc = changed ? (workingDoc as JsonValue) : doc;
  const after = analyzeSpaceFitPackReadiness(outDoc, unitsCatalog, guns);
  const summary = changed
    ? `Healed space fit fleet pack (${totalActions} action(s): ${repairedMountRefs} mount ref(s), ${repairedUnitRefs} unit ref(s), ${repairedFitFields} fit field(s), ${pinnedManifestRequires} manifest pin(s); ${before.readinessScore}% ${before.grade} -> ${after.readinessScore}% ${after.grade}).`
    : `Space fit fleet pack already clean (${after.readinessScore}% Grade ${after.grade}).`;

  return {
    doc: outDoc,
    changed,
    repairedMountRefs,
    repairedUnitRefs,
    repairedFitFields,
    pinnedManifestRequires,
    totalActions,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    gradeBefore: before.grade,
    gradeAfter: after.grade,
    summary,
  };
}

// =========================================================================
// Multi-Pack Space Ship-Fit & Mount Cross-Pack Ordnance Compatibility Matrix
// (PR 270 / Engine #152)
// =========================================================================

export type SpaceOrdnanceSuiteFindingCode =
  | "EMPTY_SPACE_ORDNANCE_SUITE"
  | "SPACE_FIT_PACK_NOT_READY"
  | "SPACE_MOUNT_PACK_NOT_READY"
  | "DUPLICATE_SPACE_FIT_ID"
  | "DUPLICATE_SPACE_MOUNT_ID"
  | "UNKNOWN_MOUNT_REFERENCE"
  | "MOUNT_MODE_FAMILY_MISMATCH"
  | "MISSING_FIT_OR_MOUNT_HALF"
  | "MISSING_SPACE_FAMILY"
  | "UNUSED_SPACE_MOUNT";

export interface SpaceOrdnanceCatalogPackInput {
  packId: string;
  doc: JsonValue;
}

export interface SpaceOrdnanceSuiteFinding {
  severity: "error" | "warning";
  code: SpaceOrdnanceSuiteFindingCode;
  targetId: string;
  message: string;
}

export interface SpaceFitOrdnanceRow {
  packId: string;
  fitId: string;
  label: string;
  unitId: string;
  screenRating: SalvoScreenRating;
  screenCapacity: number;
  rcsBalanced: boolean;
  mountCount: number;
  resolvedMountCount: number;
  unresolvedMountCount: number;
  combinedSustainedDpm: number;
  fitReadinessScore: number;
  packReadinessScore: number;
  packReady: boolean;
}

export interface SpaceMountUsageRow {
  packId: string;
  mountId: string;
  label: string;
  familyKind: SpaceMountBallisticsFamily;
  sustainedDpm: number;
  maxRangeKm: number;
  fittedSlotCount: number;
  errorCount: number;
  warnCount: number;
  packReadinessScore: number;
  packReady: boolean;
}

export interface CatalogSpaceOrdnanceSuiteReport {
  totalPacks: number;
  fitPackCount: number;
  mountPackCount: number;
  readyPackCount: number;
  blockedPackCount: number;
  totalFits: number;
  warshipFitCount: number;
  haulerFitCount: number;
  unscreenedFitCount: number;
  totalMounts: number;
  usedMountCount: number;
  unusedMountCount: number;
  coveredFamilies: SpaceMountBallisticsFamily[];
  missingFamilies: SpaceMountBallisticsFamily[];
  totalSlotCount: number;
  resolvedSlotCount: number;
  unresolvedSlotCount: number;
  errorCount: number;
  warningCount: number;
  suiteScore: number;
  grade: SpaceFitReadinessGrade;
  fits: SpaceFitOrdnanceRow[];
  mounts: SpaceMountUsageRow[];
  findings: SpaceOrdnanceSuiteFinding[];
  summary: string;
  markdownReport: string;
}

const CANONICAL_ORDNANCE_FAMILIES: readonly SpaceMountBallisticsFamily[] = [
  "tubes",
  "laser",
  "spinal",
  "point_defence",
];

function cmpOrdinalSpace(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function round1AwaySpace(val: number): number {
  const scaled = val * 10;
  const r = scaled >= 0 ? Math.floor(scaled + 0.5) : -Math.floor(-scaled + 0.5);
  return r / 10;
}

function ordnanceSuiteGradeForScore(score: number): SpaceFitReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/** Returns true if `doc` contains at least one `kind: "space_fit"` rules entry. */
export function isSpaceFitPackDoc(doc: JsonValue | null | undefined): boolean {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return false;
  const entries = (doc as Record<string, unknown>).entries;
  if (!entries || typeof entries !== "object" || Array.isArray(entries)) return false;
  for (const val of Object.values(entries as Record<string, unknown>)) {
    if (!val || typeof val !== "object" || Array.isArray(val)) continue;
    const rec = val as Record<string, unknown>;
    if (rec.kind === "space_fit" && rec.def && typeof rec.def === "object" && !Array.isArray(rec.def)) {
      return true;
    }
  }
  return false;
}

/** Returns true if `doc` contains at least one `kind: "space_mount"` rules entry. */
export function isSpaceMountPackDoc(doc: JsonValue | null | undefined): boolean {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return false;
  const entries = (doc as Record<string, unknown>).entries;
  if (!entries || typeof entries !== "object" || Array.isArray(entries)) return false;
  for (const val of Object.values(entries as Record<string, unknown>)) {
    if (!val || typeof val !== "object" || Array.isArray(val)) continue;
    const rec = val as Record<string, unknown>;
    if (rec.kind === "space_mount" && rec.def && typeof rec.def === "object" && !Array.isArray(rec.def)) {
      return true;
    }
  }
  return false;
}

/**
 * Cross-audits a multi-pack space ordnance catalog (`space/fits.json` × `space/mounts.json`),
 * verifying mount-ID resolution, weapon-family slot compatibility (laser dual-mode vs ammo
 * magazines), 4-family coverage, unused mounts, salvo screen ratings, and pack readiness.
 */
export function auditCatalogSpaceOrdnanceSuite(
  inputs: readonly SpaceOrdnanceCatalogPackInput[],
  guns: GunCatalog = SHIPPED_GUNS,
): CatalogSpaceOrdnanceSuiteReport {
  interface PackStatus {
    packId: string;
    kind: "fit" | "mount";
    readinessScore: number;
    grade: SpaceFitReadinessGrade;
    ready: boolean;
    errorCount: number;
    warningCount: number;
  }

  const mountPackStatuses: PackStatus[] = [];
  const fitPackStatuses: PackStatus[] = [];
  const mountIdOwners = new Map<string, string[]>();
  const fitIdOwners = new Map<string, string[]>();
  const mountUsageCount = new Map<string, number>();
  const mountRows: SpaceMountUsageRow[] = [];
  const fitRows: SpaceFitOrdnanceRow[] = [];
  const crossFitFindingsByFit = new Map<string, SpaceOrdnanceSuiteFinding[]>();
  const distinctPackKeys = new Set<string>();
  const readyPackKeys = new Set<string>();
  const blockedPackKeys = new Set<string>();

  interface ValidPackInput {
    packId: string;
    doc: JsonValue;
    hasFits: boolean;
    hasMounts: boolean;
  }
  const validPacks: ValidPackInput[] = [];
  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !input.doc) continue;
    const hasFits = isSpaceFitPackDoc(input.doc);
    const hasMounts = isSpaceMountPackDoc(input.doc);
    if (!hasFits && !hasMounts) continue;
    const root = asRecord(input.doc);
    const manifest = asRecord(root.manifest);
    const manifestId = typeof manifest.id === "string" ? manifest.id.trim() : "";
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || `space_${i + 1}`;
    validPacks.push({ packId, doc: input.doc, hasFits, hasMounts });
    distinctPackKeys.add(`${i}:${packId}`);
  }

  // Pass 1: collect all space_mount entries
  for (let idx = 0; idx < validPacks.length; idx++) {
    const vp = validPacks[idx]!;
    if (!vp.hasMounts) continue;
    const mPack = analyzeSpaceMountPackReadiness(vp.doc);
    mountPackStatuses.push({
      packId: vp.packId,
      kind: "mount",
      readinessScore: mPack.readinessScore,
      grade: mPack.grade,
      ready: mPack.readyForRelease,
      errorCount: mPack.totalErrors,
      warningCount: mPack.totalWarnings,
    });
    if (!mPack.readyForRelease) blockedPackKeys.add(`${idx}:${vp.packId}`);

    const entries = asRecord(asRecord(vp.doc).entries);
    const mIds = Object.keys(entries)
      .filter((k) => {
        const rec = asRecord(entries[k]);
        return rec.kind === "space_mount" && rec.def && typeof rec.def === "object" && !Array.isArray(rec.def);
      })
      .sort(cmpOrdinalSpace);

    for (const mid of mIds) {
      const def = asRecord(entries[mid]).def as JsonValue;
      const defObj = asRecord(def);
      const bal = analyzeSpaceMountBallistics(def);
      const rawLabel = typeof defObj.label === "string" ? defObj.label.trim() : "";
      const label = rawLabel || mid;

      const owners = mountIdOwners.get(mid) ?? [];
      owners.push(vp.packId);
      mountIdOwners.set(mid, owners);

      mountRows.push({
        packId: vp.packId,
        mountId: mid,
        label,
        familyKind: bal.familyKind,
        sustainedDpm: bal.sustainedDpm,
        maxRangeKm: round1AwaySpace(bal.maxRangeKm),
        fittedSlotCount: 0,
        errorCount: bal.errorCount,
        warnCount: bal.warnCount,
        packReadinessScore: mPack.readinessScore,
        packReady: mPack.readyForRelease,
      });
    }
  }

  const suiteGuns = layGunCatalog(validPacks.map((vp) => vp.doc), guns);
  const mountFigures = (mountRef: string) => {
    const row = suiteGuns.mounts.get(mountRef);
    return row ? analyzeSpaceMountBallistics(row.def as JsonValue) : null;
  };

  let totalSlotCount = 0;
  let resolvedSlotCount = 0;
  let unresolvedSlotCount = 0;

  // Pass 2: collect all space_fit entries and cross-check against live mounts
  for (let idx = 0; idx < validPacks.length; idx++) {
    const vp = validPacks[idx]!;
    if (!vp.hasFits) continue;
    const fPack = analyzeSpaceFitPackReadiness(vp.doc, [], suiteGuns);
    const mayMiss = mayMissReferences(vp.doc, suiteGuns);
    fitPackStatuses.push({
      packId: vp.packId,
      kind: "fit",
      readinessScore: fPack.readinessScore,
      grade: fPack.grade,
      ready: fPack.readyForRelease,
      errorCount: fPack.totalErrors,
      warningCount: fPack.totalWarnings,
    });
    if (!fPack.readyForRelease) blockedPackKeys.add(`${idx}:${vp.packId}`);

    const entries = asRecord(asRecord(vp.doc).entries);
    const fIds = Object.keys(entries)
      .filter((k) => {
        const rec = asRecord(entries[k]);
        return rec.kind === "space_fit" && rec.def && typeof rec.def === "object" && !Array.isArray(rec.def);
      })
      .sort(cmpOrdinalSpace);

    for (const fid of fIds) {
      const def = asRecord(entries[fid]).def as JsonValue;
      const defObj = asRecord(def);
      const fitAudit = analyzeSpaceFit(def, suiteGuns);
      const rawLabel = typeof defObj.label === "string" ? defObj.label.trim() : "";
      const label = rawLabel || fid;
      const unitId = typeof defObj.unit === "string" ? defObj.unit.trim() : "";

      const owners = fitIdOwners.get(fid) ?? [];
      owners.push(vp.packId);
      fitIdOwners.set(fid, owners);

      const slots = Array.isArray(defObj.mounts) ? defObj.mounts : [];
      let fitResolved = 0;
      let fitUnresolved = 0;
      let combinedSustainedDpm = 0;
      const slotFindings: SpaceOrdnanceSuiteFinding[] = [];

      for (const rawSlot of slots) {
        const slot = asRecord(rawSlot);
        const slotId = typeof slot.id === "string" && slot.id.trim() ? slot.id.trim() : "slot";
        const mountRef = typeof slot.mount === "string" ? slot.mount.trim() : "";
        totalSlotCount += 1;

        const mInfo = mountFigures(mountRef);
        if (!mInfo) {
          // A pack that nobody here has read may hold it, so it is not checked.
          if (mountRef && mayMiss) continue;
          fitUnresolved += 1;
          unresolvedSlotCount += 1;
          slotFindings.push({
            severity: "error",
            code: "UNKNOWN_MOUNT_REFERENCE",
            targetId: fid,
            message: `Fit '${fid}' slot '${slotId}' references unknown space mount '${mountRef || "(empty)"}'.`,
          });
          continue;
        }

        fitResolved += 1;
        resolvedSlotCount += 1;
        mountUsageCount.set(mountRef, (mountUsageCount.get(mountRef) ?? 0) + 1);
        combinedSustainedDpm += mInfo.sustainedDpm;

        const hasMag = typeof slot.magazine === "number" && Number.isFinite(slot.magazine) && slot.magazine > 0;
        const hasModes =
          (Array.isArray(slot.modes) && slot.modes.length > 0) ||
          (typeof slot.mode === "string" && slot.mode.trim().length > 0);

        if (mInfo.familyKind === "laser") {
          if (hasMag) {
            slotFindings.push({
              severity: "error",
              code: "MOUNT_MODE_FAMILY_MISMATCH",
              targetId: fid,
              message: `Fit '${fid}' slot '${slotId}' assigns an ammo magazine to laser mount '${mountRef}'.`,
            });
          }
        } else if (
          mInfo.familyKind === "tubes" ||
          mInfo.familyKind === "spinal" ||
          mInfo.familyKind === "point_defence"
        ) {
          if (hasModes) {
            slotFindings.push({
              severity: "error",
              code: "MOUNT_MODE_FAMILY_MISMATCH",
              targetId: fid,
              message: `Fit '${fid}' slot '${slotId}' declares laser posture modes on '${mInfo.familyKind}' mount '${mountRef}'.`,
            });
          } else if (!hasMag) {
            slotFindings.push({
              severity: "error",
              code: "MOUNT_MODE_FAMILY_MISMATCH",
              targetId: fid,
              message: `Fit '${fid}' slot '${slotId}' omits a positive magazine for '${mInfo.familyKind}' mount '${mountRef}'.`,
            });
          }
        }
      }

      if (slotFindings.length > 0) {
        const prev = crossFitFindingsByFit.get(fid) ?? [];
        prev.push(...slotFindings);
        crossFitFindingsByFit.set(fid, prev);
      }

      fitRows.push({
        packId: vp.packId,
        fitId: fid,
        label,
        unitId,
        screenRating: fitAudit.screenRating,
        screenCapacity: round1AwaySpace(fitAudit.screenCapacity),
        rcsBalanced: fitAudit.rcsBalanced,
        mountCount: slots.length,
        resolvedMountCount: fitResolved,
        unresolvedMountCount: fitUnresolved,
        combinedSustainedDpm,
        fitReadinessScore: fitAudit.readinessScore,
        packReadinessScore: fPack.readinessScore,
        packReady: fPack.readyForRelease,
      });
    }
  }

  // Finalize ready pack counts
  for (const pk of distinctPackKeys) {
    if (!blockedPackKeys.has(pk)) readyPackKeys.add(pk);
  }

  // Populate mount fittedSlotCount
  for (const mr of mountRows) {
    mr.fittedSlotCount = mountUsageCount.get(mr.mountId) ?? 0;
  }

  // Sort weakest-first deterministically
  fitRows.sort(
    (a, b) =>
      b.unresolvedMountCount - a.unresolvedMountCount ||
      (a.packReady ? 1 : 0) - (b.packReady ? 1 : 0) ||
      a.fitReadinessScore - b.fitReadinessScore ||
      cmpOrdinalSpace(a.fitId, b.fitId) ||
      cmpOrdinalSpace(a.packId, b.packId),
  );

  mountRows.sort(
    (a, b) =>
      b.errorCount - a.errorCount ||
      b.warnCount - a.warnCount ||
      a.fittedSlotCount - b.fittedSlotCount ||
      cmpOrdinalSpace(a.mountId, b.mountId) ||
      cmpOrdinalSpace(a.packId, b.packId),
  );

  fitPackStatuses.sort(
    (a, b) => a.readinessScore - b.readinessScore || cmpOrdinalSpace(a.packId, b.packId),
  );
  mountPackStatuses.sort(
    (a, b) => a.readinessScore - b.readinessScore || cmpOrdinalSpace(a.packId, b.packId),
  );

  const totalPacks = distinctPackKeys.size;
  const fitPackCount = fitPackStatuses.length;
  const mountPackCount = mountPackStatuses.length;
  const readyPackCount = readyPackKeys.size;
  const blockedPackCount = totalPacks - readyPackCount;
  const totalFits = fitRows.length;
  const warshipFitCount = fitRows.filter((f) => f.screenRating === "warship").length;
  const haulerFitCount = fitRows.filter((f) => f.screenRating === "hauler").length;
  const unscreenedFitCount = fitRows.filter((f) => f.screenRating === "unscreened").length;
  const totalMounts = mountRows.length;
  const usedMountCount = mountRows.filter((m) => m.fittedSlotCount > 0).length;
  const unusedMountCount = totalMounts - usedMountCount;

  const familySet = new Set<SpaceMountBallisticsFamily>(mountRows.map((m) => m.familyKind));
  const coveredFamilies = CANONICAL_ORDNANCE_FAMILIES.filter((f) => familySet.has(f));
  const missingFamilies = CANONICAL_ORDNANCE_FAMILIES.filter((f) => !familySet.has(f));

  const findings: SpaceOrdnanceSuiteFinding[] = [];
  if (totalFits === 0 && totalMounts === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_SPACE_ORDNANCE_SUITE",
      targetId: "suite",
      message: "No valid space_fit or space_mount packs were supplied to audit.",
    });
  } else {
    for (const fp of fitPackStatuses) {
      if (!fp.ready) {
        findings.push({
          severity: "error",
          code: "SPACE_FIT_PACK_NOT_READY",
          targetId: fp.packId,
          message: `Space fit pack '${fp.packId}' is not release-ready (Grade ${fp.grade} ${fp.readinessScore}%, ${fp.errorCount}e/${fp.warningCount}w).`,
        });
      }
    }
    for (const mp of mountPackStatuses) {
      if (!mp.ready) {
        findings.push({
          severity: "error",
          code: "SPACE_MOUNT_PACK_NOT_READY",
          targetId: mp.packId,
          message: `Space mount pack '${mp.packId}' is not release-ready (Grade ${mp.grade} ${mp.readinessScore}%, ${mp.errorCount}e/${mp.warningCount}w).`,
        });
      }
    }

    const sortedFitIds = Array.from(fitIdOwners.keys()).sort(cmpOrdinalSpace);
    for (const fid of sortedFitIds) {
      const owners = fitIdOwners.get(fid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinalSpace);
        findings.push({
          severity: "error",
          code: "DUPLICATE_SPACE_FIT_ID",
          targetId: fid,
          message: `Duplicate space_fit '${fid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const sortedMountIds = Array.from(mountIdOwners.keys()).sort(cmpOrdinalSpace);
    for (const mid of sortedMountIds) {
      const owners = mountIdOwners.get(mid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinalSpace);
        findings.push({
          severity: "error",
          code: "DUPLICATE_SPACE_MOUNT_ID",
          targetId: mid,
          message: `Duplicate space_mount '${mid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const emittedFitCross = new Set<string>();
    for (const fr of fitRows) {
      if (emittedFitCross.has(fr.fitId)) continue;
      emittedFitCross.add(fr.fitId);
      const cf = crossFitFindingsByFit.get(fr.fitId);
      if (cf) findings.push(...cf);
    }

    if (totalMounts > 0 && totalFits === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_FIT_OR_MOUNT_HALF",
        targetId: "fits",
        message: "Space mount packs were supplied without any space_fit catalog; stage fits.json to verify hull adoption.",
      });
    }

    if (totalMounts > 0) {
      for (const mf of missingFamilies) {
        findings.push({
          severity: "warning",
          code: "MISSING_SPACE_FAMILY",
          targetId: mf,
          message: `Space mount catalog has zero '${mf}' entries across the 4 Doc 49 weapon families.`,
        });
      }
    }

    if (totalFits > 0 && totalMounts > 0) {
      const emittedUnused = new Set<string>();
      for (const mr of mountRows) {
        if (mr.fittedSlotCount === 0 && !emittedUnused.has(mr.mountId)) {
          emittedUnused.add(mr.mountId);
          findings.push({
            severity: "warning",
            code: "UNUSED_SPACE_MOUNT",
            targetId: mr.mountId,
            message: `Space mount '${mr.mountId}' (${mr.familyKind}) is not fitted on any ship fit in the catalog.`,
          });
        }
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const suiteScore =
    totalFits === 0 && totalMounts === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 15 - warningCount * 6));
  const grade = ordnanceSuiteGradeForScore(suiteScore);

  const summary = `Space Ordnance Matrix Grade ${grade} (${suiteScore}%) · ${totalFits} fit(s) (${warshipFitCount} warship / ${haulerFitCount} hauler) × ${totalMounts} mount(s) (${coveredFamilies.length}/4 families) · ${resolvedSlotCount}/${totalSlotCount} slots linked · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Space Ship-Fit & Mount Cross-Pack Ordnance Matrix",
    "",
    `- **Score:** Grade ${grade} (${suiteScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Packs:** ${totalPacks} pack(s) (${readyPackCount}/${totalPacks} release-ready · ${fitPackCount} fit pack(s) / ${mountPackCount} mount pack(s))`,
    `- **Ship Fits:** ${totalFits} fit(s) (${warshipFitCount} warship / ${haulerFitCount} hauler / ${unscreenedFitCount} unscreened) · ${resolvedSlotCount}/${totalSlotCount} mount slot(s) linked (${unresolvedSlotCount} unresolved)`,
    `- **Space Mounts:** ${totalMounts} mount(s) (${usedMountCount} fitted / ${unusedMountCount} unused) · Families ${coveredFamilies.length}/4 (${coveredFamilies.length > 0 ? coveredFamilies.join(", ") : "none"})`,
  ];

  if (fitRows.length > 0) {
    mdLines.push(
      "",
      "### Ship Fits (Weakest First)",
      "",
      "| Fit | Hull | Screen | Slots Linked | Sustained dmg/min | Fit Score |",
      "| :--- | :--- | :---: | :---: | :---: | :---: |",
    );
    for (const fr of fitRows) {
      mdLines.push(
        `| \`${fr.fitId}\` (${fr.label}) | \`${fr.unitId || "-"}\` | ${fr.screenRating} (${fr.screenCapacity.toFixed(1)}) | ${fr.resolvedMountCount}/${fr.mountCount} | ${fr.combinedSustainedDpm} | ${fr.fitReadinessScore}% |`,
      );
    }
  }

  if (mountRows.length > 0) {
    mdLines.push(
      "",
      "### Space Mounts & Hull Adoption",
      "",
      "| Mount | Family | Sustained dmg/min | Max Range | Fitted Slots | Pack Score |",
      "| :--- | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const mr of mountRows) {
      mdLines.push(
        `| \`${mr.mountId}\` (${mr.label}) | ${mr.familyKind} | ${mr.sustainedDpm} | ${mr.maxRangeKm.toFixed(1)} km | ${mr.fittedSlotCount} | ${mr.packReadinessScore}% |`,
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
    fitPackCount,
    mountPackCount,
    readyPackCount,
    blockedPackCount,
    totalFits,
    warshipFitCount,
    haulerFitCount,
    unscreenedFitCount,
    totalMounts,
    usedMountCount,
    unusedMountCount,
    coveredFamilies,
    missingFamilies,
    totalSlotCount,
    resolvedSlotCount,
    unresolvedSlotCount,
    errorCount,
    warningCount,
    suiteScore,
    grade,
    fits: fitRows,
    mounts: mountRows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
