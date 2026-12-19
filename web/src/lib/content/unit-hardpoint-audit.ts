// Unit Hardpoint Thermal Budget, Weapon-Sensor Engagement Envelope & Manifest
// Requires Auditor/Synchronizer (Content Studio PR 41).
import type { JsonValue } from "../proto";

export interface WeaponHardpointSpec {
  packId: string;
  cycleMs: number;
  heatPerShot: number;
  maxRangeM: number;
  enduranceMin: number;
}

export interface SensorHardpointSpec {
  packId: string;
  sightRangeM: number;
  primarySight: boolean;
}

export const SHIPPED_WEAPON_SPECS: Record<string, WeaponHardpointSpec> = {
  "tacsim.weapon.cannon_105": {
    packId: "tacsim.pack.cannon_105",
    cycleMs: 15000,
    heatPerShot: 0,
    maxRangeM: 3000,
    enduranceMin: 6.0,
  },
  "tacsim.weapon.mg_coax": {
    packId: "tacsim.pack.mg_coax",
    cycleMs: 5000,
    heatPerShot: 0,
    maxRangeM: 1200,
    enduranceMin: 5.0,
  },
  "tacsim.weapon.laser_mk1": {
    packId: "tacsim.pack.laser_mk1",
    cycleMs: 5000,
    heatPerShot: 20,
    maxRangeM: 2400,
    enduranceMin: 4.0,
  },
  "tacsim.weapon.autocannon_30": {
    packId: "tacsim.pack.autocannon_30",
    cycleMs: 10000,
    heatPerShot: 0,
    maxRangeM: 2000,
    enduranceMin: 6.7,
  },
  "tacsim.weapon.missile_lr": {
    packId: "tacsim.pack.missile_lr",
    cycleMs: 30000,
    heatPerShot: 0,
    maxRangeM: 3000,
    enduranceMin: 2.0,
  },
};

export const SHIPPED_SENSOR_SPECS: Record<string, SensorHardpointSpec> = {
  "tacsim.sensor.visual_mk1": {
    packId: "tacsim.pack.visual_mk1",
    sightRangeM: 600,
    primarySight: true,
  },
  "tacsim.sensor.thermal_mk1": {
    packId: "tacsim.pack.thermal_mk1",
    sightRangeM: 450,
    primarySight: true,
  },
  "tacsim.sensor.ecm_mk1": {
    packId: "tacsim.pack.ecm_mk1",
    sightRangeM: 0,
    primarySight: false,
  },
  "tacsim.sensor.eccm_mk1": {
    packId: "tacsim.pack.eccm_mk1",
    sightRangeM: 0,
    primarySight: false,
  },
};

export interface MountedWeaponRow {
  slotId: string;
  section: string;
  weaponRef: string;
  maxRangeM: number;
  heatPerS: number;
  enduranceMin: number;
  sectionValid: boolean;
}

export interface HardpointAuditFinding {
  severity: "error" | "warning";
  code: string;
  message: string;
}

export interface UnitHardpointAuditReport {
  weaponCount: number;
  sensorCount: number;
  hasPrimarySight: boolean;
  hasEcm: boolean;
  hasEccm: boolean;
  hasPowerPlant: boolean;
  hasCore: boolean;
  totalHeatPerS: number;
  salvoHeat: number;
  heatMax: number;
  heatDissipationPerS: number;
  netHeatPerS: number;
  sustainableDutyPct: number;
  secondsToOverheat: number | null;
  thermallySustainable: boolean;
  maxWeaponRangeM: number;
  maxSightRangeM: number;
  blindFireMarginM: number;
  expectedRequires: string[];
  missingRequires: string[];
  unusedRequires: string[];
  weaponRows: MountedWeaponRow[];
  findings: HardpointAuditFinding[];
  errorCount: number;
  warningCount: number;
  readinessScore: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function cloneDoc(doc: JsonValue): Record<string, unknown> {
  return JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
}

function findUnitDef(root: Record<string, unknown>): Record<string, unknown> | null {
  const entries = asRecord(root.entries);
  for (const raw of Object.values(entries)) {
    const entry = asRecord(raw);
    if (entry.kind === "unit") {
      return asRecord(entry.def);
    }
  }
  return null;
}

function expectedPackForComponent(roleKind: string, refId: string): string | null {
  if (roleKind === "weapon") {
    return SHIPPED_WEAPON_SPECS[refId]?.packId ?? null;
  }
  if (roleKind === "sensor" || roleKind === "ecm" || roleKind === "eccm") {
    return SHIPPED_SENSOR_SPECS[refId]?.packId ?? null;
  }
  if (roleKind === "core" && refId.startsWith("tacsim.core.")) {
    return "tacsim.pack.cores";
  }
  if (roleKind === "power" && refId.startsWith("tacsim.plant.")) {
    return "tacsim.pack.plants";
  }
  return null;
}

/**
 * Audit a unit/ship pack's hardpoint loadout for thermal duty-cycle safety,
 * weapon-vs-sensor range envelope, section integrity, and manifest requires parity.
 */
export function analyzeUnitHardpoints(
  doc: JsonValue | null,
): UnitHardpointAuditReport {
  const empty: UnitHardpointAuditReport = {
    weaponCount: 0,
    sensorCount: 0,
    hasPrimarySight: false,
    hasEcm: false,
    hasEccm: false,
    hasPowerPlant: false,
    hasCore: false,
    totalHeatPerS: 0,
    salvoHeat: 0,
    heatMax: 0,
    heatDissipationPerS: 0,
    netHeatPerS: 0,
    sustainableDutyPct: 100,
    secondsToOverheat: null,
    thermallySustainable: true,
    maxWeaponRangeM: 0,
    maxSightRangeM: 0,
    blindFireMarginM: 0,
    expectedRequires: [],
    missingRequires: [],
    unusedRequires: [],
    weaponRows: [],
    findings: [],
    errorCount: 0,
    warningCount: 0,
    readinessScore: 100,
  };

  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return empty;
  const root = doc as Record<string, unknown>;
  const def = findUnitDef(root);
  if (!def) return empty;

  const unitClass = typeof def.class === "string" ? def.class : "";
  const logistics = asRecord(def.logistics);
  const isShip =
    unitClass === "hauler" ||
    unitClass === "capital" ||
    Boolean(logistics.drive);

  const sectionIds = new Set<string>();
  const rawSections = Array.isArray(def.sections) ? def.sections : [];
  for (const s of rawSections) {
    const so = asRecord(s);
    if (typeof so.id === "string" && so.id) sectionIds.add(so.id);
  }

  const heatMax =
    typeof def.heat_max === "number" && Number.isFinite(def.heat_max)
      ? def.heat_max
      : 0;
  const heatDissipationPerS =
    typeof def.heat_dissipation_per_s === "number" &&
    Number.isFinite(def.heat_dissipation_per_s)
      ? def.heat_dissipation_per_s
      : 0;

  const expectedSet = new Set<string>();
  const findings: HardpointAuditFinding[] = [];
  const weaponRows: MountedWeaponRow[] = [];

  let weaponCount = 0;
  let sensorCount = 0;
  let hasPrimarySight = false;
  let hasEcm = false;
  let hasEccm = false;
  let hasPowerPlant = false;
  let hasCore = false;
  let totalHeatPerS = 0;
  let salvoHeat = 0;
  let maxWeaponRangeM = 0;
  let maxSightRangeM = 0;

  const rawComps = Array.isArray(def.components) ? def.components : [];
  const seenCompIds = new Set<string>();
  for (const raw of rawComps) {
    const c = asRecord(raw);
    const rawSlotId = typeof c.id === "string" ? c.id.trim() : "";
    const slotId = rawSlotId || "slot";
    const section = typeof c.section === "string" ? c.section : "";
    const role = asRecord(c.role);
    const kind = typeof role.kind === "string" ? role.kind : "";
    const sectionValid = sectionIds.size === 0 || sectionIds.has(section);

    if (rawSlotId) {
      if (seenCompIds.has(rawSlotId)) {
        findings.push({
          severity: "error",
          code: "DUPLICATE_COMPONENT_ID",
          message: `Component id '${rawSlotId}' is declared more than once.`,
        });
      } else {
        seenCompIds.add(rawSlotId);
      }
    }

    if (!sectionValid) {
      findings.push({
        severity: "error",
        code: "ORPHAN_COMPONENT_SECTION",
        message: `Component '${slotId}' is mounted in unknown section '${section}'.`,
      });
    }

    let refId = "";
    if (kind === "weapon") {
      weaponCount += 1;
      refId = typeof role.weapon === "string" ? role.weapon.trim() : "";
      if (!refId) {
        findings.push({
          severity: "error",
          code: "EMPTY_COMPONENT_REF",
          message: `Weapon component '${slotId}' is missing a weapon reference id.`,
        });
      }
      const spec = SHIPPED_WEAPON_SPECS[refId];
      const heatPerS =
        spec && spec.cycleMs > 0
          ? Number(((spec.heatPerShot * 1000) / spec.cycleMs).toFixed(2))
          : 0;
      totalHeatPerS = Number((totalHeatPerS + heatPerS).toFixed(2));
      salvoHeat += spec?.heatPerShot ?? 0;
      const maxRangeM = spec?.maxRangeM ?? 0;
      if (maxRangeM > maxWeaponRangeM) maxWeaponRangeM = maxRangeM;
      weaponRows.push({
        slotId,
        section,
        weaponRef: refId,
        maxRangeM,
        heatPerS,
        enduranceMin: spec?.enduranceMin ?? 0,
        sectionValid,
      });
    } else if (kind === "sensor" || kind === "ecm" || kind === "eccm") {
      sensorCount += 1;
      refId = typeof role.sensor === "string" ? role.sensor.trim() : "";
      if (!refId) {
        findings.push({
          severity: "error",
          code: "EMPTY_COMPONENT_REF",
          message: `Sensor component '${slotId}' is missing a sensor reference id.`,
        });
      }
      const spec = SHIPPED_SENSOR_SPECS[refId];
      if (kind === "sensor" && spec?.primarySight) {
        hasPrimarySight = true;
        if (spec.sightRangeM > maxSightRangeM) maxSightRangeM = spec.sightRangeM;
      }
      if (kind === "ecm" || refId === "tacsim.sensor.ecm_mk1") hasEcm = true;
      if (kind === "eccm" || refId === "tacsim.sensor.eccm_mk1") hasEccm = true;
    } else if (kind === "power") {
      hasPowerPlant = true;
      refId = typeof role.plant === "string" ? role.plant.trim() : "";
      if (!refId) {
        findings.push({
          severity: "error",
          code: "EMPTY_COMPONENT_REF",
          message: `Power component '${slotId}' is missing a plant reference id.`,
        });
      }
    } else if (kind === "core") {
      hasCore = true;
      refId = typeof role.core === "string" ? role.core.trim() : "";
      if (!refId) {
        findings.push({
          severity: "error",
          code: "EMPTY_COMPONENT_REF",
          message: `Core component '${slotId}' is missing a core reference id.`,
        });
      }
    }

    const packId = expectedPackForComponent(kind, refId);
    if (packId) expectedSet.add(packId);
  }

  // Manifest requires parity
  const manifest = asRecord(root.manifest);
  const rawRequires = Array.isArray(manifest.requires) ? manifest.requires : [];
  const declaredRequires = new Set<string>();
  for (const r of rawRequires) {
    const ro = asRecord(r);
    if (typeof ro.id === "string" && ro.id) declaredRequires.add(ro.id);
  }

  const expectedRequires = Array.from(expectedSet).sort();
  const missingRequires = expectedRequires.filter((p) => !declaredRequires.has(p));
  const managedPacks = new Set<string>([
    ...Object.values(SHIPPED_WEAPON_SPECS).map((s) => s.packId),
    ...Object.values(SHIPPED_SENSOR_SPECS).map((s) => s.packId),
    "tacsim.pack.cores",
    "tacsim.pack.plants",
  ]);
  const unusedRequires = Array.from(declaredRequires)
    .filter((p) => managedPacks.has(p) && !expectedSet.has(p))
    .sort();

  if (missingRequires.length > 0) {
    findings.push({
      severity: "error",
      code: "MISSING_MANIFEST_REQUIRES",
      message: `manifest.requires is missing component pack(s): ${missingRequires.join(", ")}.`,
    });
  }
  if (unusedRequires.length > 0) {
    findings.push({
      severity: "warning",
      code: "UNUSED_MANIFEST_REQUIRES",
      message: `manifest.requires retains unmounted component pack(s): ${unusedRequires.join(", ")}.`,
    });
  }

  // Thermal sustainability
  const netHeatPerS = Number((totalHeatPerS - heatDissipationPerS).toFixed(2));
  const thermallySustainable = totalHeatPerS <= 0 || netHeatPerS <= 0;
  const sustainableDutyPct =
    totalHeatPerS <= 0 || heatDissipationPerS >= totalHeatPerS
      ? 100
      : Math.max(0, Math.round((heatDissipationPerS / totalHeatPerS) * 100));
  const secondsToOverheat =
    totalHeatPerS <= 0 || netHeatPerS <= 0
      ? null
      : heatMax <= 0
        ? 0
        : Math.round(heatMax / netHeatPerS);

  if (totalHeatPerS > 0 && (heatMax <= 0 || heatDissipationPerS <= 0)) {
    findings.push({
      severity: "error",
      code: "MISSING_THERMAL_SINK",
      message: `Mounted energy weapon(s) generate ${totalHeatPerS} heat/s but unit lacks heat_max or heat_dissipation_per_s.`,
    });
  } else if (totalHeatPerS > 0 && (salvoHeat > heatMax || sustainableDutyPct < 50)) {
    findings.push({
      severity: "warning",
      code: "THERMAL_LOCKOUT_RISK",
      message: `Salvo heat (${salvoHeat}) vs cap (${heatMax}) and ${sustainableDutyPct}% duty cycle risk rapid weapon lockout.`,
    });
  }

  if (weaponCount > 0 && !isShip && !hasPrimarySight) {
    findings.push({
      severity: "warning",
      code: "MISSING_PRIMARY_SIGHT",
      message: "Armed ground unit has no primary visual or thermal sight mounted.",
    });
  }
  if (!hasPowerPlant && rawComps.length > 0) {
    findings.push({
      severity: "warning",
      code: "MISSING_POWER_PLANT",
      message: "Unit has mounted components without a power plant.",
    });
  }

  const blindFireMarginM = Math.max(0, maxWeaponRangeM - maxSightRangeM);
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const readinessScore = Math.max(0, 100 - errorCount * 20 - warningCount * 8);

  return {
    weaponCount,
    sensorCount,
    hasPrimarySight,
    hasEcm,
    hasEccm,
    hasPowerPlant,
    hasCore,
    totalHeatPerS,
    salvoHeat,
    heatMax,
    heatDissipationPerS,
    netHeatPerS,
    sustainableDutyPct,
    secondsToOverheat,
    thermallySustainable,
    maxWeaponRangeM,
    maxSightRangeM,
    blindFireMarginM,
    expectedRequires,
    missingRequires,
    unusedRequires,
    weaponRows,
    findings,
    errorCount,
    warningCount,
    readinessScore,
  };
}

/** Sync `manifest.requires[]` in one click: add missing component packs and prune unused managed packs. */
export function syncUnitManifestRequires(doc: JsonValue): {
  updated: JsonValue;
  addedCount: number;
  removedCount: number;
} {
  const audit = analyzeUnitHardpoints(doc);
  if (audit.missingRequires.length === 0 && audit.unusedRequires.length === 0) {
    return { updated: doc, addedCount: 0, removedCount: 0 };
  }
  const next = cloneDoc(doc);
  const manifest = asRecord(next.manifest);
  const unusedSet = new Set(audit.unusedRequires);
  const existing = Array.isArray(manifest.requires) ? [...manifest.requires] : [];
  const filtered: unknown[] = [];
  let removedCount = 0;
  for (const item of existing) {
    const rec = asRecord(item);
    const id = typeof rec.id === "string" ? rec.id : "";
    if (id && unusedSet.has(id)) {
      removedCount++;
      continue;
    }
    filtered.push(item);
  }
  for (const packId of audit.missingRequires) {
    filtered.push({ id: packId, version: 1 });
  }
  manifest.requires = filtered;
  next.manifest = manifest;
  return {
    updated: next as JsonValue,
    addedCount: audit.missingRequires.length,
    removedCount,
  };
}

/** Auto-tune `heat_max` and `heat_dissipation_per_s` for mounted energy weapons. */
export function autoTuneUnitThermalSink(doc: JsonValue): {
  updated: JsonValue;
  heatMax: number;
  dissipationPerS: number;
} {
  const audit = analyzeUnitHardpoints(doc);
  const targetMax = Math.max(60, Math.round(audit.salvoHeat * 3));
  const targetDiss = Math.max(3, Math.ceil(audit.totalHeatPerS * 0.75));
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return { updated: doc, heatMax: targetMax, dissipationPerS: targetDiss };
  }
  const existingDef = findUnitDef(doc as Record<string, unknown>);
  if (
    !existingDef ||
    (existingDef.heat_max === targetMax &&
      existingDef.heat_dissipation_per_s === targetDiss)
  ) {
    return { updated: doc, heatMax: targetMax, dissipationPerS: targetDiss };
  }
  const next = cloneDoc(doc);
  const def = findUnitDef(next);
  if (def) {
    def.heat_max = targetMax;
    def.heat_dissipation_per_s = targetDiss;
  }
  return {
    updated: next as JsonValue,
    heatMax: targetMax,
    dissipationPerS: targetDiss,
  };
}
