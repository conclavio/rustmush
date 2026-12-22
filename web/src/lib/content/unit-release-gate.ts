// Unified Combat Unit & Ship Design Release Gate Scorecard & 1-Click 4-Stage Full Unit Healer
// (Content Studio PR 219 — Engine #101).
// Composes hardpoint/thermal loadout readiness, armor/consequence survivability integrity,
// ship interior deck resilience, and ship flight logistics/mission envelope readiness into
// one adaptive release gate and strictly idempotent 4-stage healer.
import type { JsonValue } from "../proto";
import { extractUnitShipModel, validateUnitShipModel } from "./unit-ship-editor";
import {
  analyzeUnitLoadoutReadiness,
  healUnitHardpointLoadout,
  type UnitLoadoutReadinessReport,
} from "./unit-hardpoint-audit";
import {
  analyzeUnitSurvivabilityProfile,
  healUnitVulnerabilityIntegrity,
  type UnitSurvivabilityProfile,
} from "./unit-vulnerability";
import {
  analyzeShipInteriorResilience,
  healShipInteriorFull,
  type ShipInteriorResilienceReport,
} from "./ship-interior-audit";
import {
  analyzeShipFlightReadiness,
  healShipFlightLogistics,
  type ShipFlightReadinessReport,
  type ShipMissionProfileId,
} from "./ship-logistics-rail-audit";

export type UnitReleaseGateGrade = "A" | "B" | "C" | "D" | "F";

export type UnitReleaseGatePillar =
  | "schema"
  | "loadout"
  | "survivability"
  | "interior"
  | "flight";

export type UnitReleaseGateFindingCode =
  | "MISSING_UNIT_DEFINITION"
  | "SCHEMA_ERROR"
  | "LOADOUT_ERROR"
  | "LOADOUT_WARNING"
  | "SURVIVABILITY_ERROR"
  | "SURVIVABILITY_WARNING"
  | "INTERIOR_ERROR"
  | "INTERIOR_WARNING"
  | "FLIGHT_LOGISTICS_ERROR"
  | "FLIGHT_LOGISTICS_WARNING";

export interface UnitReleaseGateFinding {
  severity: "error" | "warning";
  pillar: UnitReleaseGatePillar;
  code: UnitReleaseGateFindingCode;
  count: number;
  autoFixable: boolean;
  message: string;
}

export interface UnitReleaseGateReport {
  hasUnit: boolean;
  unitId: string;
  unitLabel: string;
  unitClass: string;
  isShip: boolean;
  hasInterior: boolean;
  hasLogistics: boolean;
  missionTargetId: ShipMissionProfileId;
  loadoutScore: number;
  survivabilityScore: number;
  interiorScore: number;
  flightScore: number;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: UnitReleaseGateGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
  findings: UnitReleaseGateFinding[];
  loadout: UnitLoadoutReadinessReport;
  survivability: UnitSurvivabilityProfile | null;
  interior: ShipInteriorResilienceReport;
  flight: ShipFlightReadinessReport;
}

export interface UnitReleaseGateHealResult {
  doc: JsonValue;
  healed: boolean;
  loadoutFixes: number;
  survivabilityFixes: number;
  flightFixes: number;
  interiorFixes: number;
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: UnitReleaseGateGrade;
  gradeAfter: UnitReleaseGateGrade;
  reportBefore: UnitReleaseGateReport;
  reportAfter: UnitReleaseGateReport;
  summary: string;
}

function gradeForScore(score: number): UnitReleaseGateGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/** The pillar that already reports a unit validator's error. The gate reports the rest itself. */
const PILLAR_OF_ISSUE: Readonly<Record<string, UnitReleaseGatePillar>> = {
  duplicate_component_id: "loadout",
  dangling_component_section: "loadout",
  missing_heat_sink: "loadout",
  broken_struck_through: "survivability",
  duplicate_facet_band: "survivability",
  bad_hit_weights: "survivability",
  dangling_weight_section: "survivability",
  invalid_logistics: "flight",
  invalid_interior_store: "interior",
  invalid_interior_space: "interior",
  invalid_interior_exit: "interior",
  dangling_interior_exit: "interior",
};

function resolveNextPriorityAction(
  findings: readonly UnitReleaseGateFinding[],
): string {
  if (findings.length === 0) {
    return "No fault found here. The server's Check decides whether the unit can go live";
  }
  const has = (code: UnitReleaseGateFindingCode): boolean =>
    findings.some((f) => f.code === code);
  if (has("MISSING_UNIT_DEFINITION")) {
    return "Add a valid unit entry definition before publishing";
  }
  const schema = findings.find((f) => f.code === "SCHEMA_ERROR");
  if (schema) return schema.message;
  if (has("LOADOUT_ERROR")) {
    return "Repair hardpoint component IDs, section refs, power fields, and thermal sink errors";
  }
  if (has("SURVIVABILITY_ERROR")) {
    return "Repair broken armor/consequence refs and silhouette band integrity";
  }
  if (has("FLIGHT_LOGISTICS_ERROR")) {
    return "Repair ship dry mass, berths, drive law, or payload rail errors";
  }
  if (has("INTERIOR_ERROR")) {
    return "Repair ship interior compartment connectivity, berths sync, or payload ceiling";
  }
  if (has("LOADOUT_WARNING")) {
    return "Check thermal dissipation, primary sight, power plant, and manifest requires";
  }
  if (has("SURVIVABILITY_WARNING")) {
    return "Check the silhouette bands, kill condition, hit weights, and flank armor";
  }
  if (has("FLIGHT_LOGISTICS_WARNING")) {
    return "Size ship fuel and provisions for target corridor mission envelope";
  }
  return "Polish ship interior hatches, store rooms, and compartment aliases";
}

/**
 * Evaluate a combat unit or spacecraft pack across all active release-gate pillars
 * (hardpoints/loadout, armor/consequence survivability, ship interior decks, and
 * ship flight logistics & mission envelope).
 */
export function analyzeUnitReleaseGate(
  doc: JsonValue | null,
  missionTargetId: ShipMissionProfileId | string = "inner_corridor",
): UnitReleaseGateReport {
  const model = doc ? extractUnitShipModel(doc) : null;
  const loadout = analyzeUnitLoadoutReadiness(doc);
  const survivability = doc ? analyzeUnitSurvivabilityProfile(doc) : null;
  const interior = doc
    ? analyzeShipInteriorResilience(doc)
    : analyzeShipInteriorResilience({});
  const flight = analyzeShipFlightReadiness(doc, missionTargetId);

  if (!model || !survivability) {
    const missing: UnitReleaseGateFinding = {
      severity: "error",
      pillar: "schema",
      code: "MISSING_UNIT_DEFINITION",
      count: 1,
      autoFixable: false,
      message: "Document does not contain a valid combat unit or spacecraft definition.",
    };
    const findings = [missing];
    return {
      hasUnit: false,
      unitId: "",
      unitLabel: "Unknown Unit",
      unitClass: "",
      isShip: false,
      hasInterior: false,
      hasLogistics: false,
      missionTargetId: flight.targetId,
      loadoutScore: 0,
      survivabilityScore: 0,
      interiorScore: 0,
      flightScore: 0,
      errorCount: 1,
      warningCount: 0,
      autoFixableCount: 0,
      readinessScore: 0,
      grade: "F",
      readyForRelease: false,
      nextPriorityAction: resolveNextPriorityAction(findings),
      findings,
      loadout,
      survivability,
      interior,
      flight,
    };
  }

  const findings: UnitReleaseGateFinding[] = [];

  // 1. Loadout & Hardpoints
  if (loadout.audit.errorCount > 0) {
    findings.push({
      severity: "error",
      pillar: "loadout",
      code: "LOADOUT_ERROR",
      count: loadout.audit.errorCount,
      autoFixable: true,
      message: `${loadout.audit.errorCount} hardpoint/thermal loadout error(s) (score ${loadout.loadoutReadinessScore}%).`,
    });
  }
  if (loadout.audit.warningCount > 0) {
    findings.push({
      severity: "warning",
      pillar: "loadout",
      code: "LOADOUT_WARNING",
      count: loadout.audit.warningCount,
      autoFixable: false,
      message: `${loadout.audit.warningCount} hardpoint/requires loadout warning(s).`,
    });
  }

  // 2. Armor & Vulnerability Survivability
  if (survivability.integrityErrorCount > 0) {
    findings.push({
      severity: "error",
      pillar: "survivability",
      code: "SURVIVABILITY_ERROR",
      count: survivability.integrityErrorCount,
      autoFixable: survivability.needsHealing,
      message: `${survivability.integrityErrorCount} armor/consequence integrity error(s) (score ${survivability.survivabilityScore}%).`,
    });
  }
  const survHealWarnCount =
    survivability.missingStandardBands.length +
    survivability.unnormalizedBandCount +
    (survivability.hasKillCondition ? 0 : 1);
  const survTotalWarnCount = Math.max(
    survivability.integrityWarningCount,
    survHealWarnCount,
  );
  if (survTotalWarnCount > 0 || survivability.bilateralAsymmetric || survivability.zeroArmorExposureCount > 0) {
    const warnCount =
      survTotalWarnCount +
      (survivability.bilateralAsymmetric ? 1 : 0) +
      survivability.zeroArmorExposureCount;
    findings.push({
      severity: "warning",
      pillar: "survivability",
      code: "SURVIVABILITY_WARNING",
      count: warnCount,
      autoFixable: false,
      message: `${warnCount} survivability/silhouette warning(s) across ${survivability.presentStandardBandCount}/5 standard bands.`,
    });
  }

  // 3. Ship Interior Resilience (or payload ceiling overflow on non-interior hulls)
  const hasInterior = interior.hasInterior;
  const interiorErrCount = hasInterior
    ? interior.audit.errorCount + (interior.payloadOverCeiling ? 1 : 0)
    : interior.payloadOverCeiling
      ? 1
      : 0;
  if (interiorErrCount > 0) {
    findings.push({
      severity: "error",
      pillar: "interior",
      code: "INTERIOR_ERROR",
      count: interiorErrCount,
      autoFixable: interior.needsHealing,
      message: `${interiorErrCount} ship interior/payload ceiling error(s) (resilience ${interior.resilienceScore}%).`,
    });
  }
  if (hasInterior && interior.audit.warningCount > 0) {
    findings.push({
      severity: "warning",
      pillar: "interior",
      code: "INTERIOR_WARNING",
      count: interior.audit.warningCount,
      autoFixable: interior.needsHealing,
      message: `${interior.audit.warningCount} ship interior hatch/store/bay warning(s).`,
    });
  }

  // 4. Ship Flight Logistics & Mission Envelope
  const hasLogistics = flight.hasLogistics;
  if (hasLogistics) {
    if (flight.totalErrors > 0) {
      findings.push({
        severity: "error",
        pillar: "flight",
        code: "FLIGHT_LOGISTICS_ERROR",
        count: flight.totalErrors,
        autoFixable: flight.autoFixableCount > 0,
        message: `${flight.totalErrors} flight logistics/rail error(s) for ${flight.targetId} (score ${flight.readinessScore}%).`,
      });
    }
    if (flight.totalWarnings > 0) {
      findings.push({
        severity: "warning",
        pillar: "flight",
        code: "FLIGHT_LOGISTICS_WARNING",
        count: flight.totalWarnings,
        autoFixable: false,
        message: `${flight.totalWarnings} flight endurance/envelope warning(s) for ${flight.targetId}.`,
      });
    }
  }

  // 5. What the unit validator refuses and no pillar above reports
  const schemaErrors = validateUnitShipModel(model).filter(
    (issue) =>
      issue.severity === "error" &&
      !findings.some((f) => f.severity === "error" && f.pillar === PILLAR_OF_ISSUE[issue.code]),
  );
  if (schemaErrors.length > 0) {
    findings.unshift({
      severity: "error",
      pillar: "schema",
      code: "SCHEMA_ERROR",
      count: schemaErrors.length,
      autoFixable: false,
      message: `${schemaErrors.length} fault(s) that the server refuses. First: ${schemaErrors[0]!.message}`,
    });
  }

  const loadoutScore = loadout.loadoutReadinessScore;
  const survivabilityScore = survivability.survivabilityScore;
  const interiorScore = hasInterior || interior.payloadOverCeiling ? interior.resilienceScore : 100;
  const flightScore = hasLogistics ? flight.readinessScore : 100;

  let rawWeighted: number;
  if (hasInterior && hasLogistics) {
    rawWeighted =
      loadoutScore * 25 +
      survivabilityScore * 25 +
      interiorScore * 25 +
      flightScore * 25;
  } else if (hasLogistics) {
    rawWeighted =
      loadoutScore * 35 + survivabilityScore * 35 + flightScore * 30;
  } else if (hasInterior) {
    rawWeighted =
      loadoutScore * 35 + survivabilityScore * 35 + interiorScore * 30;
  } else {
    rawWeighted = loadoutScore * 50 + survivabilityScore * 50;
  }

  let errorCount = 0;
  let autoFixableCount = 0;
  for (const f of findings) {
    if (f.severity === "error") errorCount++;
    if (f.autoFixable) autoFixableCount++;
  }
  const warningCount = findings.length - errorCount;

  let readinessScore = Math.floor((rawWeighted + 50) / 100);
  if (errorCount > 0 && readinessScore > 89) {
    readinessScore = 89;
  }
  const grade = gradeForScore(readinessScore);
  const readyForRelease = errorCount === 0 && readinessScore >= 75;

  return {
    hasUnit: true,
    unitId: model.unitId,
    unitLabel: model.label,
    unitClass: model.unitClass,
    isShip: model.isShip || loadout.isShip || hasLogistics,
    hasInterior,
    hasLogistics,
    missionTargetId: flight.targetId,
    loadoutScore,
    survivabilityScore,
    interiorScore,
    flightScore,
    errorCount,
    warningCount,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction: resolveNextPriorityAction(findings),
    findings,
    loadout,
    survivability,
    interior,
    flight,
  };
}

/**
 * Mend what the loader refuses in a unit, and nothing else (Q-53-21):
 * Stage 1: the rack (`healUnitHardpointLoadout`)
 * Stage 2: the hit tables and consequences (`healUnitVulnerabilityIntegrity`)
 * Stage 3: the logistics figures (`healShipFlightLogistics`)
 * Stage 4: the interior, its berths slot and the payload ceiling (`healShipInteriorFull`)
 */
export function healUnitReleaseGateFull(
  doc: JsonValue,
  missionTargetId: ShipMissionProfileId | string = "inner_corridor",
): UnitReleaseGateHealResult {
  const reportBefore = analyzeUnitReleaseGate(doc, missionTargetId);
  if (!reportBefore.hasUnit) {
    return {
      doc,
      healed: false,
      loadoutFixes: 0,
      survivabilityFixes: 0,
      flightFixes: 0,
      interiorFixes: 0,
      totalActions: 0,
      scoreBefore: reportBefore.readinessScore,
      scoreAfter: reportBefore.readinessScore,
      gradeBefore: reportBefore.grade,
      gradeAfter: reportBefore.grade,
      reportBefore,
      reportAfter: reportBefore,
      summary: "No valid combat unit or spacecraft definition found to heal.",
    };
  }

  let curDoc = doc;
  let loadoutFixes = 0;
  let survivabilityFixes = 0;
  let flightFixes = 0;
  let interiorFixes = 0;

  // Stage 1: Hardpoint & thermal loadout
  const loadRes = healUnitHardpointLoadout(curDoc);
  if (loadRes.healed && loadRes.totalFixes > 0) {
    curDoc = loadRes.doc;
    loadoutFixes = loadRes.totalFixes;
  }

  // Stage 2: Armor & vulnerability integrity
  const survRes = healUnitVulnerabilityIntegrity(curDoc);
  if (survRes.healed && survRes.totalFixes > 0) {
    curDoc = survRes.doc;
    survivabilityFixes = survRes.totalFixes;
  }

  // Stage 3: Ship flight logistics (runs BEFORE interior so berths & payload sync sees final logistics)
  const midFlight = analyzeShipFlightReadiness(curDoc, missionTargetId);
  if (midFlight.hasLogistics && midFlight.autoFixableCount > 0) {
    const flightRes = healShipFlightLogistics(curDoc, missionTargetId);
    if (flightRes.changed && flightRes.totalActions > 0) {
      curDoc = flightRes.doc;
      flightFixes = flightRes.totalActions;
    }
  }

  // Stage 4: Ship interior resilience & payload ceiling sync
  const midInterior = analyzeShipInteriorResilience(curDoc);
  if (midInterior.needsHealing) {
    const intRes = healShipInteriorFull(curDoc);
    if (intRes.healed && intRes.totalFixes > 0) {
      curDoc = intRes.doc;
      interiorFixes = intRes.totalFixes;
    }
  }

  const totalActions = loadoutFixes + survivabilityFixes + flightFixes + interiorFixes;
  const reportAfter =
    totalActions > 0 ? analyzeUnitReleaseGate(curDoc, missionTargetId) : reportBefore;

  if (totalActions === 0) {
    return {
      doc,
      healed: false,
      loadoutFixes: 0,
      survivabilityFixes: 0,
      flightFixes: 0,
      interiorFixes: 0,
      totalActions: 0,
      scoreBefore: reportBefore.readinessScore,
      scoreAfter: reportBefore.readinessScore,
      gradeBefore: reportBefore.grade,
      gradeAfter: reportBefore.grade,
      reportBefore,
      reportAfter,
      summary: `Nothing in unit "${reportBefore.unitLabel}" can be mended here (advice score ${reportBefore.readinessScore}%).`,
    };
  }

  const parts: string[] = [];
  if (loadoutFixes > 0) parts.push(`${loadoutFixes} loadout fix(es)`);
  if (survivabilityFixes > 0) parts.push(`${survivabilityFixes} survivability fix(es)`);
  if (flightFixes > 0) parts.push(`${flightFixes} flight logistics fix(es)`);
  if (interiorFixes > 0) parts.push(`${interiorFixes} interior fix(es)`);

  return {
    doc: curDoc,
    healed: true,
    loadoutFixes,
    survivabilityFixes,
    flightFixes,
    interiorFixes,
    totalActions,
    scoreBefore: reportBefore.readinessScore,
    scoreAfter: reportAfter.readinessScore,
    gradeBefore: reportBefore.grade,
    gradeAfter: reportAfter.grade,
    reportBefore,
    reportAfter,
    summary: `Healed unit "${reportAfter.unitLabel}" (${totalActions} action(s): ${parts.join(", ")}) — advice score ${reportBefore.readinessScore}% -> ${reportAfter.readinessScore}%.`,
  };
}

// =========================================================================
// Multi-Pack Ship & Combat Unit Catalog Fleet Release Matrix
// (PR 269 / Engine #151)
// =========================================================================

export type UnitFleetMatrixFindingCode =
  | "EMPTY_UNIT_FLEET"
  | "UNIT_PACK_NOT_READY"
  | "DUPLICATE_UNIT_ID"
  | "DUPLICATE_UNIT_LABEL"
  | "MISSING_FLEET_DOMAIN"
  | "MISSING_UNIT_CLASS"
  | "SHIP_WITHOUT_LOGISTICS_OR_INTERIOR";

export interface UnitCatalogPackInput {
  packId: string;
  doc: JsonValue;
}

export interface UnitFleetMatrixFinding {
  severity: "error" | "warning";
  code: UnitFleetMatrixFindingCode;
  targetId: string;
  message: string;
}

export interface UnitFleetMatrixRow {
  packId: string;
  unitId: string;
  label: string;
  unitClass: string;
  isShip: boolean;
  hasInterior: boolean;
  hasLogistics: boolean;
  totalArmor: number;
  totalInternals: number;
  sectionCount: number;
  hardpointCount: number;
  loadoutScore: number;
  survivabilityScore: number;
  interiorScore: number;
  flightScore: number;
  readinessScore: number;
  grade: UnitReleaseGateGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
}

export interface CatalogUnitFleetMatrixReport {
  missionTargetId: ShipMissionProfileId;
  totalPacks: number;
  readyPackCount: number;
  blockedPackCount: number;
  shipCount: number;
  groundCount: number;
  interiorCount: number;
  logisticsCount: number;
  coveredClasses: string[];
  missingClasses: string[];
  averageReadinessScore: number;
  minReadinessScore: number;
  maxReadinessScore: number;
  totalArmorPool: number;
  totalInternalsPool: number;
  totalHardpoints: number;
  totalAutoFixableCount: number;
  errorCount: number;
  warningCount: number;
  fleetScore: number;
  grade: UnitReleaseGateGrade;
  units: UnitFleetMatrixRow[];
  findings: UnitFleetMatrixFinding[];
  summary: string;
  markdownReport: string;
}

const CANONICAL_FLEET_CLASSES: readonly string[] = [
  "armour",
  "capital",
  "drone",
  "hauler",
  "station",
  "vehicle",
];

function cmpOrdinalUnit(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function roundIntAwayUnit(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function normalizeFleetMissionTarget(
  targetId: ShipMissionProfileId | string,
): ShipMissionProfileId {
  if (targetId === "belt_local" || targetId === "deep_roundtrip") {
    return targetId;
  }
  return "inner_corridor";
}

/** Returns true if `doc` contains at least one `kind: "unit"` rules entry. */
export function isUnitPackDoc(doc: JsonValue | null | undefined): boolean {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return false;
  const entries = (doc as Record<string, unknown>).entries;
  if (!entries || typeof entries !== "object" || Array.isArray(entries)) return false;
  for (const val of Object.values(entries as Record<string, unknown>)) {
    if (!val || typeof val !== "object" || Array.isArray(val)) continue;
    const rec = val as Record<string, unknown>;
    if (rec.kind === "unit" && rec.def && typeof rec.def === "object" && !Array.isArray(rec.def)) {
      return true;
    }
  }
  return false;
}

/**
 * Audits a multi-pack ship & combat unit catalog across release-gate readiness,
 * ship vs ground domain split, canonical class coverage, duplicate IDs/labels,
 * and spacecraft interior/logistics completeness.
 */
export function auditCatalogUnitFleetMatrix(
  inputs: readonly UnitCatalogPackInput[],
  missionTargetId: ShipMissionProfileId | string = "inner_corridor",
): CatalogUnitFleetMatrixReport {
  const effectiveTarget = normalizeFleetMissionTarget(missionTargetId);
  const rows: UnitFleetMatrixRow[] = [];
  const unitIdOwners = new Map<string, string[]>();
  const labelOwners = new Map<string, { display: string; ids: string[] }>();

  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !isUnitPackDoc(input.doc)) continue;

    const root = input.doc as Record<string, unknown>;
    const manifest =
      root.manifest && typeof root.manifest === "object" && !Array.isArray(root.manifest)
        ? (root.manifest as Record<string, unknown>)
        : null;
    const manifestId = manifest && typeof manifest.id === "string" ? manifest.id.trim() : "";
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || `unit_${i + 1}`;

    const model = extractUnitShipModel(input.doc);
    const gate = analyzeUnitReleaseGate(input.doc, effectiveTarget);
    if (!model || !gate.hasUnit) continue;

    const unitId = gate.unitId || model.unitId || packId;
    const label = (gate.unitLabel || model.label || unitId).trim() || unitId;
    const unitClass = (gate.unitClass || model.unitClass || "armour").trim().toLowerCase() || "armour";

    const idBucket = unitIdOwners.get(unitId) ?? [];
    idBucket.push(packId);
    unitIdOwners.set(unitId, idBucket);

    const lowerLabel = label.toLowerCase();
    const lblBucket = labelOwners.get(lowerLabel) ?? { display: label, ids: [] };
    lblBucket.ids.push(unitId);
    labelOwners.set(lowerLabel, lblBucket);

    rows.push({
      packId,
      unitId,
      label,
      unitClass,
      isShip: gate.isShip,
      hasInterior: gate.hasInterior,
      hasLogistics: gate.hasLogistics,
      totalArmor: model.totalArmor,
      totalInternals: model.totalInternals,
      sectionCount: model.sections.length,
      hardpointCount: model.components.length,
      loadoutScore: gate.loadoutScore,
      survivabilityScore: gate.survivabilityScore,
      interiorScore: gate.interiorScore,
      flightScore: gate.flightScore,
      readinessScore: gate.readinessScore,
      grade: gate.grade,
      readyForRelease: gate.readyForRelease,
      errorCount: gate.errorCount,
      warningCount: gate.warningCount,
      autoFixableCount: gate.autoFixableCount,
    });
  }

  // Sort weakest-first deterministically
  rows.sort(
    (a, b) =>
      (a.readyForRelease ? 1 : 0) - (b.readyForRelease ? 1 : 0) ||
      a.readinessScore - b.readinessScore ||
      b.errorCount - a.errorCount ||
      b.warningCount - a.warningCount ||
      cmpOrdinalUnit(a.unitId, b.unitId) ||
      cmpOrdinalUnit(a.packId, b.packId),
  );

  const totalPacks = rows.length;
  let readyPackCount = 0;
  let shipCount = 0;
  let groundCount = 0;
  let interiorCount = 0;
  let logisticsCount = 0;
  let sumReadiness = 0;
  let minReadinessScore = totalPacks > 0 ? 100 : 0;
  let maxReadinessScore = 0;
  let totalArmorPool = 0;
  let totalInternalsPool = 0;
  let totalHardpoints = 0;
  let totalAutoFixableCount = 0;
  const classCounts = new Map<string, number>();

  for (const r of rows) {
    if (r.readyForRelease) readyPackCount += 1;
    if (r.isShip) shipCount += 1;
    else groundCount += 1;
    if (r.hasInterior) interiorCount += 1;
    if (r.hasLogistics) logisticsCount += 1;
    sumReadiness += r.readinessScore;
    if (r.readinessScore < minReadinessScore) minReadinessScore = r.readinessScore;
    if (r.readinessScore > maxReadinessScore) maxReadinessScore = r.readinessScore;
    totalArmorPool += r.totalArmor;
    totalInternalsPool += r.totalInternals;
    totalHardpoints += r.hardpointCount;
    totalAutoFixableCount += r.autoFixableCount;
    classCounts.set(r.unitClass, (classCounts.get(r.unitClass) ?? 0) + 1);
  }

  const blockedPackCount = totalPacks - readyPackCount;
  const averageReadinessScore =
    totalPacks > 0 ? roundIntAwayUnit(sumReadiness / totalPacks) : 0;
  const coveredClasses = CANONICAL_FLEET_CLASSES.filter((c) => (classCounts.get(c) ?? 0) > 0);
  const missingClasses = CANONICAL_FLEET_CLASSES.filter((c) => (classCounts.get(c) ?? 0) === 0);

  const findings: UnitFleetMatrixFinding[] = [];
  if (totalPacks === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_UNIT_FLEET",
      targetId: "fleet",
      message: "No valid ship or combat unit packs were supplied to audit.",
    });
  } else {
    for (const r of rows) {
      if (!r.readyForRelease) {
        findings.push({
          severity: "error",
          code: "UNIT_PACK_NOT_READY",
          targetId: r.packId,
          message: `Unit pack '${r.packId}' (${r.unitId}) is not release-ready (Grade ${r.grade} ${r.readinessScore}%, ${r.errorCount}e/${r.warningCount}w).`,
        });
      }
    }

    const sortedIds = Array.from(unitIdOwners.keys()).sort(cmpOrdinalUnit);
    for (const uid of sortedIds) {
      const owners = unitIdOwners.get(uid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinalUnit);
        findings.push({
          severity: "error",
          code: "DUPLICATE_UNIT_ID",
          targetId: uid,
          message: `Duplicate unit entry '${uid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const sortedLabels = Array.from(labelOwners.keys()).sort(cmpOrdinalUnit);
    for (const lk of sortedLabels) {
      const bucket = labelOwners.get(lk)!;
      if (bucket.ids.length > 1) {
        const sortedIdsForLbl = [...bucket.ids].sort(cmpOrdinalUnit);
        findings.push({
          severity: "warning",
          code: "DUPLICATE_UNIT_LABEL",
          targetId: sortedIdsForLbl[0] ?? lk,
          message: `Duplicate unit label '${bucket.display}' shared by: ${sortedIdsForLbl.join(", ")}.`,
        });
      }
    }

    if (shipCount === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_FLEET_DOMAIN",
        targetId: "ship",
        message: "Fleet catalog has zero spacecraft/interior-capable ships; author hauler, vehicle, or capital ship packs.",
      });
    }
    if (groundCount === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_FLEET_DOMAIN",
        targetId: "ground",
        message: "Fleet catalog has zero ground combat or structure units; author combat tank, drone, or station packs.",
      });
    }

    for (const mc of missingClasses) {
      findings.push({
        severity: "warning",
        code: "MISSING_UNIT_CLASS",
        targetId: mc,
        message: `Fleet catalog has zero '${mc}' class units across the 6 canonical TacSim classes.`,
      });
    }

    for (const r of rows) {
      if (r.isShip && (!r.hasInterior || !r.hasLogistics)) {
        const missingParts: string[] = [];
        if (!r.hasInterior) missingParts.push("interior deck graph");
        if (!r.hasLogistics) missingParts.push("flight logistics block");
        findings.push({
          severity: "warning",
          code: "SHIP_WITHOUT_LOGISTICS_OR_INTERIOR",
          targetId: r.unitId,
          message: `Spacecraft '${r.unitId}' is missing ${missingParts.join(" and ")}.`,
        });
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const fleetScore =
    totalPacks === 0
      ? 0
      : Math.max(0, Math.min(100, averageReadinessScore - errorCount * 15 - warningCount * 5));
  const grade = gradeForScore(fleetScore);

  const summary = `Unit Fleet Matrix Grade ${grade} (${fleetScore}%) · ${readyPackCount}/${totalPacks} ready (${shipCount} ship / ${groundCount} ground) · Classes ${coveredClasses.length}/6 · Avg ${averageReadinessScore}% · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Ship & Combat Unit Catalog Fleet Release Matrix",
    "",
    `- **Score:** Grade ${grade} (${fleetScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Fleet:** ${totalPacks} unit(s) (${readyPackCount}/${totalPacks} release-ready · ${shipCount} ship / ${groundCount} ground · ${interiorCount} interior · ${logisticsCount} logistics · target \`${effectiveTarget}\`)`,
    `- **Class Coverage:** ${coveredClasses.length}/6 (${coveredClasses.length > 0 ? coveredClasses.join(", ") : "none"}) · missing: ${missingClasses.length > 0 ? missingClasses.join(", ") : "none"}`,
    `- **Readiness & Pool:** avg ${averageReadinessScore}% (range ${minReadinessScore}%..${maxReadinessScore}%) · ${totalArmorPool} armor · ${totalInternalsPool} internals · ${totalHardpoints} hardpoint(s) · ${totalAutoFixableCount} auto-fixable`,
  ];

  if (rows.length > 0) {
    mdLines.push(
      "",
      "### Unit Release Roster (Weakest First)",
      "",
      "| Unit | Class | Domain | Armor / Int | Hardpoints | Loadout | Surv | Readiness | Status |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const r of rows) {
      mdLines.push(
        `| \`${r.unitId}\` (${r.label}) | ${r.unitClass} | ${r.isShip ? "ship" : "ground"} | ${r.totalArmor} / ${r.totalInternals} | ${r.hardpointCount} | ${r.loadoutScore}% | ${r.survivabilityScore}% | ${r.grade} (${r.readinessScore}%) | ${r.readyForRelease ? "ready" : "blocked"} |`,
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
    missionTargetId: effectiveTarget,
    totalPacks,
    readyPackCount,
    blockedPackCount,
    shipCount,
    groundCount,
    interiorCount,
    logisticsCount,
    coveredClasses,
    missingClasses,
    averageReadinessScore,
    minReadinessScore,
    maxReadinessScore,
    totalArmorPool,
    totalInternalsPool,
    totalHardpoints,
    totalAutoFixableCount,
    errorCount,
    warningCount,
    fleetScore,
    grade,
    units: rows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
