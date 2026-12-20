// Unified Station Release Gate Scorecard & 1-Click 5-Stage Full Station Healer
// (Content Studio PR 217 — Engine #99).
// Composes layout schema validation, walkability/evacuation, theme prose linting,
// room examine details readiness, port-role access readiness, and structural
// resilience into one deterministic release gate and idempotent full healer.
import type { JsonValue } from "../proto";
import type { CatalogData } from "./store";
import {
  extractStationBlueprint,
  isCrossPackRoomRef,
  MAX_ATLAS_NAME_BYTES,
  rectEdgeDistanceM,
  rectsShareEdge,
  validateStationBlueprint,
  type StationBlueprint,
  type StationRoomNode,
  type StationValidationIssue,
} from "./station-layout-editor";
import {
  addEmergencyBulkheadEscape,
  analyzeStationEvacuation,
  analyzeStationStructuralResilience,
  analyzeStationWalkability,
  repairAllWalkabilityIssues,
  type StationEvacuationReport,
  type StationStructuralResilienceReport,
  type StationWalkabilityReport,
} from "./station-walkability";
import {
  autoSanitizeStationProse,
  lintStationProse,
  type StationProseLintReport,
} from "./station-prose-linter";
import {
  analyzeStationDetailReadiness,
  healStationDetails,
  type StationDetailReadinessReport,
} from "./station-detail-audit";
import {
  analyzeStationPortAccessReadiness,
  optimizeStationPortAccess,
  type StationPortAccessReadinessReport,
} from "./station-port-binding-audit";

export type StationReleaseGrade = "A" | "B" | "C" | "D" | "F";

export type StationReleasePillar =
  | "layout"
  | "topology"
  | "prose"
  | "details"
  | "port"
  | "resilience";

export type StationReleaseGateFindingCode =
  | "EMPTY_STATION_LAYOUT"
  | "LAYOUT_SCHEMA_ERROR"
  | "UNREACHABLE_ROOMS"
  | "TRAPPED_EVACUATION_ROOMS"
  | "ASYMMETRIC_ONE_WAY_EXITS"
  | "OVERLAPPING_ROOMS"
  | "SLOW_EVACUATION_ROUTE"
  | "PROSE_LINT_ERROR"
  | "PROSE_LINT_WARNING"
  | "DETAIL_READINESS_ERROR"
  | "DETAIL_READINESS_WARNING"
  | "PORT_BINDING_ERROR"
  | "PORT_ACCESS_WARNING"
  | "STRUCTURAL_CHOKE_ADVISORY";

export interface StationReleaseGateFinding {
  severity: "error" | "warning";
  pillar: StationReleasePillar;
  code: StationReleaseGateFindingCode;
  focusId: string;
  count: number;
  autoFixable: boolean;
  message: string;
}

export interface StationReleaseGateReport {
  packId: string;
  stationName: string;
  category: string;
  roomCount: number;
  deckCount: number;
  exitCount: number;
  itemCount: number;
  matchedPortId: string;
  layoutScore: number;
  walkabilityScore: number;
  evacuationScore: number;
  topologyScore: number;
  proseScore: number;
  detailScore: number;
  portAccessScore: number;
  resilienceScore: number;
  resilienceGrade: StationReleaseGrade;
  layoutErrorCount: number;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: StationReleaseGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
  findings: StationReleaseGateFinding[];
  walkability: StationWalkabilityReport;
  evacuation: StationEvacuationReport;
  resilience: StationStructuralResilienceReport;
  proseLint: StationProseLintReport;
  detailReadiness: StationDetailReadinessReport;
  portAccess: StationPortAccessReadinessReport;
}

export interface StationReleaseGateHealResult {
  doc: JsonValue;
  healed: boolean;
  bootstrappedEmptyStation: boolean;
  layoutSchemaFixes: number;
  portAccessFixes: number;
  walkabilityFixes: number;
  emergencyHatchesAdded: number;
  proseFixes: number;
  detailFixes: number;
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: StationReleaseGrade;
  gradeAfter: StationReleaseGrade;
  reportBefore: StationReleaseGateReport;
  reportAfter: StationReleaseGateReport;
  summary: string;
}

const VALID_ROOM_KINDS = new Set(["indoor", "outdoor", "circulation"]);
const VALID_ROOM_ACCESS = new Set(["public", "restricted"]);

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function asObj(val: unknown): Record<string, unknown> | null {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : null;
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function round1(val: number): number {
  return roundAwayFromZero(val * 10) / 10;
}

function utf8Bytes(text: string): number {
  return new TextEncoder().encode(text).length;
}

function truncateUtf8(text: string, maxBytes: number): string {
  const enc = new TextEncoder();
  if (enc.encode(text).length <= maxBytes) return text;
  let out = "";
  let used = 0;
  for (const ch of text) {
    const b = enc.encode(ch).length;
    if (used + b > maxBytes) break;
    out += ch;
    used += b;
  }
  return out;
}

function gradeForScore(score: number): StationReleaseGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function filterOwnedLayoutErrors(
  issues: readonly StationValidationIssue[],
): StationValidationIssue[] {
  return issues
    .filter(
      (i) =>
        i.severity === "error" &&
        i.code !== "desc_too_long" &&
        i.code !== "short_desc_too_long",
    )
    .sort(
      (a, b) =>
        cmpOrdinal(a.focusId ?? "", b.focusId ?? "") || cmpOrdinal(a.code, b.code),
    );
}

function resolveNextPriorityAction(
  findings: readonly StationReleaseGateFinding[],
): string {
  if (findings.length === 0) {
    return "Station passes release gate — ready for PR";
  }
  const has = (code: StationReleaseGateFindingCode): boolean =>
    findings.some((f) => f.code === code);
  if (has("EMPTY_STATION_LAYOUT")) {
    return "Bootstrap starter berth room and dock layout";
  }
  if (has("LAYOUT_SCHEMA_ERROR")) {
    return "Repair station layout schema and portal geometry errors";
  }
  if (has("PORT_BINDING_ERROR")) {
    return "Restore missing berth gallery, dock markers, or port role bindings";
  }
  if (has("UNREACHABLE_ROOMS")) {
    return "Bridge unreachable rooms back into the walkable station graph";
  }
  if (has("TRAPPED_EVACUATION_ROOMS")) {
    return "Install emergency bulkhead escape hatches for trapped public rooms";
  }
  if (has("PROSE_LINT_ERROR")) {
    return "Sanitize banned theme terms, empty descriptions, or byte-limit overflows";
  }
  if (has("DETAIL_READINESS_ERROR")) {
    return "Repair missing room prose, blank detail keywords, or detail byte overflows";
  }
  if (has("ASYMMETRIC_ONE_WAY_EXITS") || has("OVERLAPPING_ROOMS")) {
    return "Add missing return exits and separate overlapping room footprints";
  }
  if (has("PORT_ACCESS_WARNING")) {
    return "Normalize port dock markers and cross-deck vertical portals";
  }
  if (has("PROSE_LINT_WARNING")) {
    return "Expand under-length room description stubs";
  }
  if (has("DETAIL_READINESS_WARNING")) {
    return "Seed missing examine details and differentiate duplicate detail prose";
  }
  if (has("SLOW_EVACUATION_ROUTE")) {
    return "Shorten longest evacuation route below 90s target";
  }
  return "Review structural chokepoints and add redundant bypass corridors if needed";
}

/**
 * Analyze a station neighborhood pack across all five release-gate pillars
 * (layout schema, walkability & evacuation, theme prose, examine details, and
 * port-role access) plus advisory structural resilience.
 */
export function analyzeStationReleaseGate(
  doc: JsonValue,
  catalog: CatalogData | null = null,
): StationReleaseGateReport {
  const bp = extractStationBlueprint(doc);
  const walkability: StationWalkabilityReport = bp
    ? analyzeStationWalkability(bp)
    : {
        startRoomId: "",
        totalRooms: 0,
        reachableCount: 0,
        hopDistance: {},
        unreachableRoomIds: [],
        oneWayTrapRoomIds: [],
        asymmetricExits: [],
        overlappingPairs: [],
        walkabilityScore: 0,
      };
  const evacuation = analyzeStationEvacuation(bp);
  const resilience = analyzeStationStructuralResilience(bp);
  const proseLint = lintStationProse(bp);
  const detailReadiness = analyzeStationDetailReadiness(bp);
  const portAccess = analyzeStationPortAccessReadiness(bp, catalog);

  if (!bp || bp.rooms.length === 0) {
    const emptyFinding: StationReleaseGateFinding = {
      severity: "error",
      pillar: "layout",
      code: "EMPTY_STATION_LAYOUT",
      focusId: "",
      count: 1,
      autoFixable: true,
      message: "Station pack defines zero rooms; bootstrap a starter berth layout before shipping.",
    };
    const findings: StationReleaseGateFinding[] = [emptyFinding];
    return {
      packId: bp?.packId ?? "",
      stationName: bp?.name ?? "Station",
      category: bp?.category ?? "station",
      roomCount: 0,
      deckCount: bp?.decks.length ?? 0,
      exitCount: bp?.exits.length ?? 0,
      itemCount: bp?.items.length ?? 0,
      matchedPortId: portAccess.audit.matchedPortId,
      layoutScore: 0,
      walkabilityScore: 0,
      evacuationScore: 0,
      topologyScore: 0,
      proseScore: 0,
      detailScore: 0,
      portAccessScore: portAccess.matchedPort ? portAccess.readinessScore : 0,
      resilienceScore: 0,
      resilienceGrade: "F",
      layoutErrorCount: 1,
      errorCount: 1,
      warningCount: 0,
      autoFixableCount: 1,
      readinessScore: 0,
      grade: "F",
      readyForRelease: false,
      nextPriorityAction: resolveNextPriorityAction(findings),
      findings,
      walkability,
      evacuation,
      resilience,
      proseLint,
      detailReadiness,
      portAccess,
    };
  }

  const findings: StationReleaseGateFinding[] = [];

  // 1. Layout Schema Errors
  const layoutIssues = validateStationBlueprint(bp);
  const layoutSchemaErrors = filterOwnedLayoutErrors(layoutIssues);
  if (layoutSchemaErrors.length > 0) {
    const first = layoutSchemaErrors[0]!;
    findings.push({
      severity: "error",
      pillar: "layout",
      code: "LAYOUT_SCHEMA_ERROR",
      focusId: first.focusId ?? "",
      count: layoutSchemaErrors.length,
      autoFixable: true,
      message: `${layoutSchemaErrors.length} layout schema/portal error(s) detected (first: ${first.code}).`,
    });
  }

  // 2. Topology (Walkability + Evacuation)
  if (walkability.unreachableRoomIds.length > 0) {
    const sortedUnreachable = [...walkability.unreachableRoomIds].sort(cmpOrdinal);
    findings.push({
      severity: "error",
      pillar: "topology",
      code: "UNREACHABLE_ROOMS",
      focusId: sortedUnreachable[0]!,
      count: sortedUnreachable.length,
      autoFixable: true,
      message: `${sortedUnreachable.length} room(s) cannot be reached from "${walkability.startRoomId}".`,
    });
  }
  if (evacuation.trappedRoomIds.length > 0) {
    findings.push({
      severity: "error",
      pillar: "topology",
      code: "TRAPPED_EVACUATION_ROOMS",
      focusId: evacuation.trappedRoomIds[0]!,
      count: evacuation.trappedRoomIds.length,
      autoFixable: true,
      message: `${evacuation.trappedRoomIds.length} public room(s) have no unlocked egress path.`,
    });
  }
  if (walkability.asymmetricExits.length > 0) {
    findings.push({
      severity: "warning",
      pillar: "topology",
      code: "ASYMMETRIC_ONE_WAY_EXITS",
      focusId: walkability.asymmetricExits[0]!.exitId,
      count: walkability.asymmetricExits.length,
      autoFixable: true,
      message: `${walkability.asymmetricExits.length} one-way exit(s) lack a matching return passage.`,
    });
  }
  if (walkability.overlappingPairs.length > 0) {
    findings.push({
      severity: "warning",
      pillar: "topology",
      code: "OVERLAPPING_ROOMS",
      focusId: walkability.overlappingPairs[0]!.roomAId,
      count: walkability.overlappingPairs.length,
      autoFixable: true,
      message: `${walkability.overlappingPairs.length} same-deck room pair(s) have overlapping footprints.`,
    });
  }
  if (evacuation.maxEvacuationS > 90) {
    findings.push({
      severity: "warning",
      pillar: "topology",
      code: "SLOW_EVACUATION_ROUTE",
      focusId: evacuation.worstEvacuableRoomId,
      count: 1,
      autoFixable: false,
      message: `Slowest evacuation route takes ${evacuation.maxEvacuationS}s (> 90s target) from "${evacuation.worstEvacuableRoomId}".`,
    });
  }

  // 3. Prose Linter
  const proseErrors = proseLint.findings.filter((f) => f.severity === "error");
  if (proseErrors.length > 0) {
    findings.push({
      severity: "error",
      pillar: "prose",
      code: "PROSE_LINT_ERROR",
      focusId: proseErrors[0]!.roomId,
      count: proseErrors.length,
      autoFixable: true,
      message: `${proseErrors.length} blocking theme prose error(s) (banned terms, empty desc, or byte overflow).`,
    });
  }
  const proseWarnings = proseLint.findings.filter((f) => f.severity === "warning");
  if (proseWarnings.length > 0) {
    const shortStubCount = bp.rooms.filter((r) => {
      const d = r.desc.trim();
      return d.length > 0 && d.length < 24;
    }).length;
    findings.push({
      severity: "warning",
      pillar: "prose",
      code: "PROSE_LINT_WARNING",
      focusId: proseWarnings[0]!.roomId,
      count: proseWarnings.length,
      autoFixable: shortStubCount > 0,
      message: `${proseWarnings.length} theme prose style warning(s) across station rooms.`,
    });
  }

  // 4. Examine Details Readiness
  const detailErrorCount =
    detailReadiness.missingRoomProseCount +
    detailReadiness.emptyKeywordCount +
    detailReadiness.overflowDetailCount;
  if (detailErrorCount > 0) {
    const firstErr = detailReadiness.audit.findings.find((f) => f.severity === "error");
    findings.push({
      severity: "error",
      pillar: "details",
      code: "DETAIL_READINESS_ERROR",
      focusId: firstErr?.roomId ?? "",
      count: detailErrorCount,
      autoFixable: true,
      message: `${detailErrorCount} room prose/detail error(s) (missing prose, blank keywords, or byte overflow).`,
    });
  }
  const detailWarningCount =
    detailReadiness.emptyRoomCount +
    detailReadiness.shortProseCount +
    detailReadiness.intraRoomDuplicateCount +
    detailReadiness.crossRoomDuplicateCount +
    detailReadiness.storefrontDetailGapCount;
  if (detailWarningCount > 0) {
    const firstWarn = detailReadiness.audit.findings.find((f) => f.severity === "warning");
    const focusId = firstWarn?.roomId ?? detailReadiness.crossRoomDuplicateRoomIds[0] ?? "";
    findings.push({
      severity: "warning",
      pillar: "details",
      code: "DETAIL_READINESS_WARNING",
      focusId,
      count: detailWarningCount,
      autoFixable: true,
      message: `${detailWarningCount} examine detail coverage/uniqueness warning(s) across station rooms.`,
    });
  }

  // 5. Port Binding & Access Readiness (when matched to a lane port)
  if (portAccess.matchedPort) {
    const portErrorCount =
      portAccess.audit.errorCount + (portAccess.galleryReachableFromArrivals ? 0 : 1);
    if (portErrorCount > 0) {
      const firstErr = portAccess.audit.findings.find((f) => f.severity === "error");
      findings.push({
        severity: "error",
        pillar: "port",
        code: "PORT_BINDING_ERROR",
        focusId: firstErr?.roomId ?? portAccess.audit.galleryRoomId,
        count: portErrorCount,
        autoFixable: true,
        message: `${portErrorCount} port binding/berth access error(s) for "${portAccess.audit.matchedPortId}".`,
      });
    }
    const portWarningCount =
      portAccess.audit.warningCount +
      portAccess.extraDockMarkerRoomIds.length +
      portAccess.crossDeckDoorExitIds.length;
    if (portWarningCount > 0) {
      const firstWarn = portAccess.audit.findings.find((f) => f.severity === "warning");
      const focusId =
        firstWarn?.roomId ??
        portAccess.extraDockMarkerRoomIds[0] ??
        portAccess.crossDeckDoorExitIds[0] ??
        "";
      findings.push({
        severity: "warning",
        pillar: "port",
        code: "PORT_ACCESS_WARNING",
        focusId,
        count: portWarningCount,
        autoFixable: true,
        message: `${portWarningCount} port access warning(s) (stray dock markers, unreachable role, or horizontal cross-deck portal).`,
      });
    }
  }

  // 6. Structural Resilience Advisory (non-blocking)
  if (resilience.articulationPoints.length > 0 && resilience.resilienceScore < 60) {
    findings.push({
      severity: "warning",
      pillar: "resilience",
      code: "STRUCTURAL_CHOKE_ADVISORY",
      focusId: resilience.articulationPoints[0]!.roomId,
      count: resilience.articulationPoints.length,
      autoFixable: false,
      message: `${resilience.articulationPoints.length} bulkhead choke room(s) reduce structural resilience to ${resilience.resilienceScore}%.`,
    });
  }

  const layoutScore = Math.max(0, 100 - layoutSchemaErrors.length * 20);
  const walkabilityScore = walkability.walkabilityScore;
  const evacuationScore = evacuation.safetyScore;
  const topologyScore = Math.floor((walkabilityScore + evacuationScore + 1) / 2);
  const proseScore = proseLint.proseScore;
  const detailScore = detailReadiness.readinessScore;
  const portAccessScore = portAccess.matchedPort ? portAccess.readinessScore : 100;

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;

  const rawWeighted =
    layoutScore * 25 +
    topologyScore * 25 +
    proseScore * 15 +
    detailScore * 15 +
    portAccessScore * 20;
  let readinessScore = Math.floor((rawWeighted + 50) / 100);
  if (errorCount > 0 && readinessScore > 89) {
    readinessScore = 89;
  }
  const grade = gradeForScore(readinessScore);
  const readyForRelease = errorCount === 0 && readinessScore >= 75;

  return {
    packId: bp.packId,
    stationName: bp.name,
    category: bp.category,
    roomCount: bp.rooms.length,
    deckCount: bp.decks.length,
    exitCount: bp.exits.length,
    itemCount: bp.items.length,
    matchedPortId: portAccess.audit.matchedPortId,
    layoutScore,
    walkabilityScore,
    evacuationScore,
    topologyScore,
    proseScore,
    detailScore,
    portAccessScore,
    resilienceScore: resilience.resilienceScore,
    resilienceGrade: resilience.resilienceGrade,
    layoutErrorCount: layoutSchemaErrors.length,
    errorCount,
    warningCount,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction: resolveNextPriorityAction(findings),
    findings,
    walkability,
    evacuation,
    resilience,
    proseLint,
    detailReadiness,
    portAccess,
  };
}

function bootstrapStarterStationRoom(doc: JsonValue): { doc: JsonValue; bootstrapped: boolean } {
  const bp = extractStationBlueprint(doc);
  if (!bp || bp.rooms.length > 0) return { doc, bootstrapped: false };
  const root =
    doc && typeof doc === "object" && !Array.isArray(doc)
      ? (JSON.parse(JSON.stringify(doc)) as Record<string, unknown>)
      : ({} as Record<string, unknown>);
  const entries = asObj(root.entries) ?? {};
  root.entries = entries;

  const stationLabel = bp.name.trim() || "Station";
  const def: Record<string, unknown> = {
    name: "Berth Concourse",
    short_desc: `Pressurized arrival berth concourse serving ${stationLabel}.`,
    desc: `Bolted deck plates and cargo guide rails span the ${stationLabel} berth concourse beside the main docking seal and customs desk.`,
    kind: bp.primaryStructureId ? "indoor" : "outdoor",
    access: "public",
    surface: bp.primaryStructureId ? { floor: [bp.primaryStructureId, 0] } : "ground",
    footprint: {
      rect: [
        [100, 100],
        [130, 125],
      ],
    },
    markers: ["port.dock"],
    details: {
      "berth manifest": `Stamped cargo chits and arrival timestamps pinned beside the ${stationLabel} docking pressure seal.`,
    },
  };
  if (bp.primarySiteId) def.site = bp.primarySiteId;
  entries["room.berth_concourse"] = { kind: "room", def };
  return { doc: root as JsonValue, bootstrapped: true };
}

function repairStationLayoutSchema(doc: JsonValue): { doc: JsonValue; fixedCount: number } {
  const bp0 = extractStationBlueprint(doc);
  if (!bp0 || !doc || typeof doc !== "object" || Array.isArray(doc)) {
    return { doc, fixedCount: 0 };
  }
  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asObj(cloned.entries);
  if (!entries) return { doc, fixedCount: 0 };

  let fixedCount = 0;

  // A. Room schema repairs (deterministic ordinal room ID order)
  const roomsSorted = [...bp0.rooms].sort((a, b) => cmpOrdinal(a.id, b.id));
  for (const r of roomsSorted) {
    const rawEntry = asObj(entries[r.id]);
    const def = asObj(rawEntry?.def);
    if (!def) continue;

    if (r.rect[2] <= r.rect[0] || r.rect[3] <= r.rect[1]) {
      const x0 = Math.min(r.rect[0], r.rect[2]);
      const y0 = Math.min(r.rect[1], r.rect[3]);
      const hiX = Math.max(r.rect[0], r.rect[2]);
      const hiY = Math.max(r.rect[1], r.rect[3]);
      const x1 = hiX > x0 ? hiX : x0 + 20;
      const y1 = hiY > y0 ? hiY : y0 + 20;
      const fp = asObj(def.footprint) ?? {};
      fp.rect = [
        [x0, y0],
        [x1, y1],
      ];
      def.footprint = fp;
      fixedCount++;
    }

    if (!VALID_ROOM_KINDS.has(r.kind)) {
      def.kind = bp0.primaryStructureId ? "indoor" : "outdoor";
      fixedCount++;
    }

    if (r.access && !VALID_ROOM_ACCESS.has(r.access)) {
      def.access = r.access.trim().toLowerCase() === "staff" ? "restricted" : "public";
      fixedCount++;
    }

    if (!r.hasSurface) {
      def.surface = bp0.primaryStructureId
        ? { floor: [bp0.primaryStructureId, r.floorIndex] }
        : "ground";
      fixedCount++;
    }

    if (utf8Bytes(r.name) > MAX_ATLAS_NAME_BYTES) {
      def.name = truncateUtf8(r.name, MAX_ATLAS_NAME_BYTES);
      fixedCount++;
    }

    if (r.markers.length > 0) {
      const cleaned: string[] = [];
      let markerDirty = false;
      for (const m of r.markers) {
        if (m !== "port.dock") {
          markerDirty = true;
          continue;
        }
        if (cleaned.includes(m)) {
          markerDirty = true;
          continue;
        }
        cleaned.push(m);
      }
      if (markerDirty) {
        if (cleaned.length === 0) delete def.markers;
        else def.markers = cleaned;
        fixedCount++;
      }
    }
  }

  // Re-extract after room repairs so rect/surface changes inform exit repairs
  const bp1 = extractStationBlueprint(cloned as JsonValue);
  if (!bp1) return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };

  const roomById = new Map<string, StationRoomNode>();
  for (const r of bp1.rooms) roomById.set(r.id, r);
  const deckZByIndex = new Map<number, number>();
  for (const d of bp1.decks) deckZByIndex.set(d.index, d.zOffsetM);

  // B. Exit schema & portal geometry repairs
  const exitsSorted = [...bp1.exits].sort((a, b) => cmpOrdinal(a.id, b.id));
  for (const ex of exitsSorted) {
    const rawEntry = asObj(entries[ex.id]);
    const def = asObj(rawEntry?.def);
    if (!def) continue;

    if (ex.from === ex.to) {
      delete entries[ex.id];
      fixedCount++;
      continue;
    }

    const validNames = ex.names.map((n) => n.trim()).filter((n) => n.length > 0);
    if (ex.from === "limbo") {
      if (!roomById.has(ex.to)) {
        delete entries[ex.id];
        fixedCount++;
        continue;
      }
      if (validNames.length === 0 || ex.names.length > 2) {
        def.names = validNames.length === 0 ? ["enter", "out"] : validNames.slice(0, 2);
        fixedCount++;
      }
      continue;
    }

    const hasFrom = roomById.has(ex.from);
    const hasTo = roomById.has(ex.to);
    const fromCross = !hasFrom && isCrossPackRoomRef(ex.from, bp1.packId);
    const toCross = !hasTo && isCrossPackRoomRef(ex.to, bp1.packId);
    if ((fromCross && hasTo) || (toCross && hasFrom)) {
      if (validNames.length === 0 || ex.names.length > 2) {
        def.names = validNames.length === 0 ? ["passage", "back"] : validNames.slice(0, 2);
        fixedCount++;
      }
      continue;
    }

    if (!hasFrom || !hasTo) {
      delete entries[ex.id];
      fixedCount++;
      continue;
    }

    if (validNames.length === 0 || ex.names.length > 2) {
      def.names = validNames.length === 0 ? ["passage", "back"] : validNames.slice(0, 2);
      fixedCount++;
    }

    const rA = roomById.get(ex.from)!;
    const rB = roomById.get(ex.to)!;
    const sameSurface = rA.structureId === rB.structureId && rA.floorIndex === rB.floorIndex;
    if (!ex.hasPortalAt) {
      if (!sameSurface) {
        const portal = asObj(def.portal) ?? {};
        const ox0 = Math.max(rA.rect[0], rB.rect[0]);
        const ox1 = Math.min(rA.rect[2], rB.rect[2]);
        const oy0 = Math.max(rA.rect[1], rB.rect[1]);
        const oy1 = Math.min(rA.rect[3], rB.rect[3]);
        const px =
          ox1 > ox0
            ? (ox0 + ox1) / 2
            : (rA.rect[0] + rA.rect[2] + rB.rect[0] + rB.rect[2]) / 4;
        const py =
          oy1 > oy0
            ? (oy0 + oy1) / 2
            : (rA.rect[1] + rA.rect[3] + rB.rect[1] + rB.rect[3]) / 4;
        const zFrom = deckZByIndex.get(rA.floorIndex) ?? 0;
        const zTo = deckZByIndex.get(rB.floorIndex) ?? 0;
        portal.at = [
          [round1(px), round1(py), round1(zFrom)],
          [round1(px), round1(py), round1(zTo)],
        ];
        if (portal.mode === undefined || portal.mode === null || String(portal.mode).trim() === "") {
          portal.mode = "stair";
        }
        def.portal = portal;
        fixedCount++;
      } else if (
        rA.hasRect &&
        rB.hasRect &&
        !rectsShareEdge(rA.rect, rB.rect) &&
        (ex.distanceM === null || ex.distanceM === undefined)
      ) {
        const portal = asObj(def.portal) ?? {};
        portal.distance_m = Math.max(1, roundAwayFromZero(rectEdgeDistanceM(rA.rect, rB.rect)));
        if (portal.mode === undefined || portal.mode === null || String(portal.mode).trim() === "") {
          portal.mode = "door";
        }
        def.portal = portal;
        fixedCount++;
      }
    }
  }

  // C. Storefront item dangling room rebinding
  const fallbackRoom =
    roomsSorted.find((r) => r.markers.includes("port.dock"))?.id ??
    roomsSorted[0]?.id ??
    "";
  if (fallbackRoom) {
    const itemsSorted = [...bp1.items].sort((a, b) => cmpOrdinal(a.id, b.id));
    for (const it of itemsSorted) {
      if (roomById.has(it.room)) continue;
      const rawEntry = asObj(entries[it.id]);
      const def = asObj(rawEntry?.def);
      if (!def) continue;
      def.room = fallbackRoom;
      fixedCount++;
    }
  }

  return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };
}

/**
 * 1-click deterministic, strictly idempotent 5-stage full station healer:
 * Stage 1: Empty station bootstrap & layout schema pre-repair
 * Stage 2: Port binding & berth access optimization (when matched to a lane port)
 * Stage 3: Walkability repair (asymmetric exits, orphans, overlaps) & trapped evacuation hatches
 * Stage 4: Post-topology layout schema & portal geometry polish (access, portal.at, distance_m)
 * Stage 5: Theme prose sanitization & examine detail polish
 */
export function healStationReleaseGateFull(
  doc: JsonValue,
  catalog: CatalogData | null = null,
): StationReleaseGateHealResult {
  const reportBefore = analyzeStationReleaseGate(doc, catalog);
  let curDoc = doc;
  let bootstrappedEmptyStation = false;
  let layoutSchemaFixes = 0;
  let portAccessFixes = 0;
  let walkabilityFixes = 0;
  let emergencyHatchesAdded = 0;
  let proseFixes = 0;
  let detailFixes = 0;

  // Stage 1: Bootstrap empty station + layout schema pre-repair
  const bootRes = bootstrapStarterStationRoom(curDoc);
  if (bootRes.bootstrapped) {
    curDoc = bootRes.doc;
    bootstrappedEmptyStation = true;
  }
  const preSchema = repairStationLayoutSchema(curDoc);
  if (preSchema.fixedCount > 0) {
    curDoc = preSchema.doc;
    layoutSchemaFixes += preSchema.fixedCount;
  }

  // Stage 2: Port binding & berth access optimization
  const bpStage2 = extractStationBlueprint(curDoc);
  if (bpStage2 && catalog) {
    const portRes = optimizeStationPortAccess(curDoc, bpStage2, catalog);
    if (portRes.totalFixes > 0) {
      curDoc = portRes.doc;
      portAccessFixes += portRes.totalFixes;
    }
  }

  // Stage 3: Walkability repair + emergency hatches for any remaining trapped public rooms
  const walkRes = repairAllWalkabilityIssues(curDoc);
  if (walkRes.fixedCount > 0) {
    curDoc = walkRes.doc;
    walkabilityFixes += walkRes.fixedCount;
  }
  const bpEvac = extractStationBlueprint(curDoc);
  if (bpEvac) {
    const initialTrapped = analyzeStationEvacuation(bpEvac).trappedRoomIds.length;
    for (let iter = 0; iter < initialTrapped; iter++) {
      const curBp = extractStationBlueprint(curDoc);
      const curEvac = analyzeStationEvacuation(curBp);
      if (curEvac.trappedRoomIds.length === 0) break;
      const hatch = addEmergencyBulkheadEscape(curDoc, curEvac.trappedRoomIds[0]);
      if (!hatch.exitId) break;
      curDoc = hatch.doc;
      emergencyHatchesAdded++;
    }
  }

  // Stage 4: Post-topology schema & portal geometry polish (catches exits/rooms added in Stages 2–3)
  const postSchema = repairStationLayoutSchema(curDoc);
  if (postSchema.fixedCount > 0) {
    curDoc = postSchema.doc;
    layoutSchemaFixes += postSchema.fixedCount;
  }
  // If Stage 3 added any cross-deck horizontal portal on a matched port, upgrade it once
  const bpPortPost = extractStationBlueprint(curDoc);
  if (bpPortPost && catalog) {
    const postPort = optimizeStationPortAccess(curDoc, bpPortPost, catalog);
    if (postPort.totalFixes > 0) {
      curDoc = postPort.doc;
      portAccessFixes += postPort.totalFixes;
    }
  }

  // Stage 5: Theme prose sanitization + examine details polish
  const proseRes = autoSanitizeStationProse(curDoc);
  if (proseRes.totalFixes > 0) {
    curDoc = proseRes.doc;
    proseFixes += proseRes.totalFixes;
  }
  const bpDetails = extractStationBlueprint(curDoc);
  if (bpDetails) {
    const detRes = healStationDetails(curDoc, bpDetails);
    if (detRes.totalFixes > 0) {
      curDoc = detRes.doc;
      detailFixes += detRes.totalFixes;
    }
  }

  const totalActions =
    (bootstrappedEmptyStation ? 1 : 0) +
    layoutSchemaFixes +
    portAccessFixes +
    walkabilityFixes +
    emergencyHatchesAdded +
    proseFixes +
    detailFixes;

  const reportAfter =
    totalActions > 0 ? analyzeStationReleaseGate(curDoc, catalog) : reportBefore;

  if (totalActions === 0) {
    return {
      doc,
      healed: false,
      bootstrappedEmptyStation: false,
      layoutSchemaFixes: 0,
      portAccessFixes: 0,
      walkabilityFixes: 0,
      emergencyHatchesAdded: 0,
      proseFixes: 0,
      detailFixes: 0,
      totalActions: 0,
      scoreBefore: reportBefore.readinessScore,
      scoreAfter: reportBefore.readinessScore,
      gradeBefore: reportBefore.grade,
      gradeAfter: reportBefore.grade,
      reportBefore,
      reportAfter,
      summary: `Station "${reportBefore.stationName}" already passes all automated release-gate checks (Grade ${reportBefore.grade} ${reportBefore.readinessScore}%).`,
    };
  }

  const parts: string[] = [];
  if (bootstrappedEmptyStation) parts.push("bootstrapped starter berth");
  if (layoutSchemaFixes > 0) parts.push(`${layoutSchemaFixes} layout/portal fix(es)`);
  if (portAccessFixes > 0) parts.push(`${portAccessFixes} port access fix(es)`);
  if (walkabilityFixes > 0) parts.push(`${walkabilityFixes} walkability fix(es)`);
  if (emergencyHatchesAdded > 0) parts.push(`${emergencyHatchesAdded} escape hatch(es)`);
  if (proseFixes > 0) parts.push(`${proseFixes} prose fix(es)`);
  if (detailFixes > 0) parts.push(`${detailFixes} detail fix(es)`);

  return {
    doc: curDoc,
    healed: true,
    bootstrappedEmptyStation,
    layoutSchemaFixes,
    portAccessFixes,
    walkabilityFixes,
    emergencyHatchesAdded,
    proseFixes,
    detailFixes,
    totalActions,
    scoreBefore: reportBefore.readinessScore,
    scoreAfter: reportAfter.readinessScore,
    gradeBefore: reportBefore.grade,
    gradeAfter: reportAfter.grade,
    reportBefore,
    reportAfter,
    summary: `Healed station "${reportAfter.stationName}" (${totalActions} action(s): ${parts.join(", ")}) — Grade ${reportBefore.grade} (${reportBefore.readinessScore}%) -> Grade ${reportAfter.grade} (${reportAfter.readinessScore}%).`,
  };
}
