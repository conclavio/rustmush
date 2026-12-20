// Unified Combat Unit & Ship Design Release Gate Scorecard & 1-Click 4-Stage Full Unit Healer
// (Content Studio PR 219 — Engine #101).
// Composes hardpoint/thermal loadout readiness, armor/consequence survivability integrity,
// ship interior deck resilience, and ship flight logistics/mission envelope readiness into
// one adaptive release gate and strictly idempotent 4-stage healer.
import type { JsonValue } from "../proto";
import { extractUnitShipModel } from "./unit-ship-editor";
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

function resolveNextPriorityAction(
  findings: readonly UnitReleaseGateFinding[],
): string {
  if (findings.length === 0) {
    return "Unit design passes release gate — ready for PR";
  }
  const has = (code: UnitReleaseGateFindingCode): boolean =>
    findings.some((f) => f.code === code);
  if (has("MISSING_UNIT_DEFINITION")) {
    return "Add a valid unit entry definition before publishing";
  }
  if (has("LOADOUT_ERROR")) {
    return "Repair hardpoint component IDs, section refs, and thermal sink errors";
  }
  if (has("SURVIVABILITY_ERROR")) {
    return "Repair broken armor/consequence refs and silhouette band integrity";
  }
  if (has("FLIGHT_LOGISTICS_ERROR")) {
    return "Repair ship dry mass, drive law, landing thrust, or payload rail errors";
  }
  if (has("INTERIOR_ERROR")) {
    return "Repair ship interior compartment connectivity, berths sync, or payload ceiling";
  }
  if (has("LOADOUT_WARNING")) {
    return "Tune thermal dissipation, primary sight, power plant, and manifest requires";
  }
  if (has("SURVIVABILITY_WARNING")) {
    return "Add missing silhouette bands, kill condition, and normalize hit weights";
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
      autoFixable: loadout.needsHealing,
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
      autoFixable: survHealWarnCount > 0,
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
        autoFixable: flight.autoFixableCount > 0,
        message: `${flight.totalWarnings} flight endurance/envelope warning(s) for ${flight.targetId}.`,
      });
    }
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
 * 1-click deterministic, strictly idempotent 4-stage full unit/ship healer:
 * Stage 1: Hardpoint & thermal loadout optimizer (`healUnitHardpointLoadout`)
 * Stage 2: Armor, consequence & silhouette integrity healer (`healUnitVulnerabilityIntegrity`)
 * Stage 3: Ship flight logistics & mission envelope healer (`healShipFlightLogistics`)
 * Stage 4: Ship interior resilience, berths sync & payload ceiling healer (`healShipInteriorFull`)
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
      summary: `Unit "${reportBefore.unitLabel}" already passes all automated release-gate checks (Grade ${reportBefore.grade} ${reportBefore.readinessScore}%).`,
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
    summary: `Healed unit "${reportAfter.unitLabel}" (${totalActions} action(s): ${parts.join(", ")}) — Grade ${reportBefore.grade} (${reportBefore.readinessScore}%) -> Grade ${reportAfter.grade} (${reportAfter.readinessScore}%).`,
  };
}
