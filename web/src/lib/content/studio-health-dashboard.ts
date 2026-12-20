// Pure DOM-free Studio-Wide Executive Health Dashboard aggregating live scores
// across Stations, Cast & Quests, Fleet Units & Looks, Economy/Components,
// Solar Corridor, and Workspace PR Readiness (Content Studio PR 50 & PR 226).
import type { JsonValue } from "../proto";
import type { CatalogData } from "./store";
import type { StagedWorkspaceFile } from "./workspace-pr";
import { evaluateProjectAudit } from "./integrity-audit";
import {
  analyzeWorkspaceQualityDelta,
  analyzeWorkspaceQualityRollup,
  healWorkspaceStagedPacks,
  type WorkspaceQualityDeltaReport,
  type WorkspaceQualityGrade,
  type WorkspaceQualityRollupReport,
} from "./workspace-quality-rollup";
import {
  auditWorkspaceCrossPackRefs,
  syncWorkspaceCrossPackRefs,
  type WorkspaceCrossPackAuditReport,
} from "./staged-catalog-overlay";

export type HealthPillarId =
  | "stations"
  | "cast"
  | "units"
  | "economy"
  | "corridor"
  | "workspace";

export type HealthGrade = "healthy" | "watch" | "critical";

export interface StudioHealthPillarCard {
  id: HealthPillarId;
  label: string;
  score: number;
  grade: HealthGrade;
  headlineMetric: string;
  errorCount: number;
  warningCount: number;
  focusPackId: string | null;
  topIssue: string | null;
}

export interface StudioExecutiveDashboardReport {
  overallScore: number;
  overallGrade: HealthGrade;
  totalPacks: number;
  totalStations: number;
  stationHubCount: number;
  relayCompoundCount: number;
  surfaceSiteCount: number;
  totalNpcs: number;
  totalUnits: number;
  groundUnitCount: number;
  shipCount: number;
  totalLooks: number;
  totalPorts: number;
  totalGoods: number;
  uncoveredLookUnits: string[];
  emptyDetailRoomCount: number;
  pillars: StudioHealthPillarCard[];
  topPriorityPackId: string | null;
  topPriorityReason: string | null;
}

function gradeForScore(score: number): HealthGrade {
  if (score >= 90) return "healthy";
  if (score >= 70) return "watch";
  return "critical";
}

function clampScore(raw: number): number {
  return Math.max(0, Math.min(100, Math.round(raw)));
}

/**
 * Compute the 6-pillar Content Studio Executive Health Dashboard from the live
 * server catalog, cross-pack audit report, and local Workspace staged drafts.
 */
export function buildStudioExecutiveDashboard(
  catalog: CatalogData | null,
  stagedFiles: readonly StagedWorkspaceFile[] = [],
): StudioExecutiveDashboardReport {
  const audit = evaluateProjectAudit(catalog, stagedFiles);
  const stations = catalog?.stations ?? [];
  const npcs = catalog?.npcs ?? [];
  const lorePools = catalog?.lore_pools ?? [];
  const units = catalog?.units ?? [];
  const looks = catalog?.looks ?? [];
  const ports = catalog?.ports ?? [];
  const goods = catalog?.goods ?? [];
  const packs = catalog?.packs ?? [];

  const stationFindings = audit.findings.filter((f) => f.category === "station");
  const castFindings = audit.findings.filter(
    (f) => f.category === "npc" || f.category === "quest" || f.category === "cast",
  );
  const unitFindings = audit.findings.filter(
    (f) =>
      f.category === "unit" ||
      f.category === "look" ||
      f.category === "arena" ||
      f.category === "encounter" ||
      f.category === "doctrine" ||
      f.category === "mind",
  );
  const econFindings = audit.findings.filter(
    (f) =>
      f.category === "industry" ||
      f.category === "component" ||
      f.category === "goods" ||
      f.category === "economy",
  );
  const corridorFindings = audit.findings.filter(
    (f) => f.category === "corridor" || f.category === "port" || f.category === "relay",
  );
  const workspaceFindings = audit.findings.filter((f) => f.category === "workspace");

  // 1. Stations & Decks
  let totalRooms = 0;
  let emptyDetailRoomCount = 0;
  let stationHubCount = 0;
  let relayCompoundCount = 0;
  let surfaceSiteCount = 0;
  let worstEmptyStationPack: string | null = null;
  let worstStationEmpty = 0;
  for (const st of stations) {
    if (st.category === "relay_compound") relayCompoundCount++;
    else if (st.category === "surface_site") surfaceSiteCount++;
    else stationHubCount++;
    let stEmpty = 0;
    for (const r of st.rooms) {
      totalRooms++;
      if (!r.details || r.details.length === 0) {
        emptyDetailRoomCount++;
        stEmpty++;
      }
    }
    if (stEmpty > worstStationEmpty) {
      worstStationEmpty = stEmpty;
      worstEmptyStationPack = st.pack_id;
    }
  }
  const worstStationPack: string | null =
    stationFindings[0]?.pack_id ?? worstEmptyStationPack;
  const stErrors = stationFindings.filter((f) => f.severity === "error").length;
  const stWarns =
    stationFindings.filter((f) => f.severity !== "error").length +
    (emptyDetailRoomCount > 0 ? 1 : 0);
  const stScore = clampScore(100 - stErrors * 18 - stWarns * 6);
  const stationHeadline =
    relayCompoundCount > 0 || surfaceSiteCount > 0
      ? `${stationHubCount} hubs · ${relayCompoundCount} relays · ${surfaceSiteCount} sites · ${totalRooms} rooms`
      : `${stations.length} stations · ${totalRooms} rooms`;
  const stationPillar: StudioHealthPillarCard = {
    id: "stations",
    label: "Stations & Decks",
    score: stScore,
    grade: gradeForScore(stScore),
    headlineMetric: stationHeadline,
    errorCount: stErrors,
    warningCount: stWarns,
    focusPackId: worstStationPack ?? stations[0]?.pack_id ?? null,
    topIssue:
      stationFindings[0]?.message ??
      (emptyDetailRoomCount > 0
        ? `${emptyDetailRoomCount} room(s) have no examine details authored.`
        : null),
  };

  // 2. Cast & Quests
  const castErrors = castFindings.filter((f) => f.severity === "error").length;
  const castWarns = castFindings.filter((f) => f.severity !== "error").length;
  const castScore = clampScore(100 - castErrors * 18 - castWarns * 6);
  const castPillar: StudioHealthPillarCard = {
    id: "cast",
    label: "Cast & Quests",
    score: castScore,
    grade: gradeForScore(castScore),
    headlineMetric: `${npcs.length} cast · ${lorePools.length} lore pools`,
    errorCount: castErrors,
    warningCount: castWarns,
    focusPackId: castFindings[0]?.pack_id ?? npcs[0]?.pack_id ?? null,
    topIssue: castFindings[0]?.message ?? null,
  };

  // 3. Fleet Units & Looks (ships use space_fit.pixel_model, not ground unit looks — matches Rust audit_unit_looks)
  const coveredUnitIds = new Set<string>();
  for (const lk of looks) {
    for (const uid of lk.units ?? []) coveredUnitIds.add(uid);
  }
  const serverLookReportedEntries = new Set<string>(
    unitFindings
      .filter((f) => f.category === "look" && f.severity !== "error")
      .map((f) => f.entry_id),
  );
  let groundUnitCount = 0;
  let shipCount = 0;
  const uncoveredLookUnits: string[] = [];
  let firstUncoveredPack: string | null = null;
  for (const u of units) {
    if (u.is_ship) {
      shipCount++;
      continue;
    }
    groundUnitCount++;
    if (looks.length > 0 && !coveredUnitIds.has(u.unit_id)) {
      uncoveredLookUnits.push(u.unit_id);
      if (!firstUncoveredPack) firstUncoveredPack = u.pack_id;
    }
  }
  const extraUncoveredCount = uncoveredLookUnits.filter(
    (uid) => !serverLookReportedEntries.has(uid),
  ).length;
  const unitErrors = unitFindings.filter((f) => f.severity === "error").length;
  const unitWarns =
    unitFindings.filter((f) => f.severity !== "error").length +
    extraUncoveredCount;
  const unitScore = clampScore(100 - unitErrors * 18 - unitWarns * 5);
  const unitHeadline =
    shipCount > 0
      ? `${groundUnitCount} ground · ${shipCount} ships · ${looks.length} looks`
      : `${units.length} units · ${looks.length} looks`;
  const unitPillar: StudioHealthPillarCard = {
    id: "units",
    label: "Fleet Units & Looks",
    score: unitScore,
    grade: gradeForScore(unitScore),
    headlineMetric: unitHeadline,
    errorCount: unitErrors,
    warningCount: unitWarns,
    focusPackId:
      unitFindings[0]?.pack_id ?? firstUncoveredPack ?? units[0]?.pack_id ?? null,
    topIssue:
      unitFindings[0]?.message ??
      (uncoveredLookUnits.length > 0
        ? `${uncoveredLookUnits.length} ground unit(s) missing a look binding (e.g. ${uncoveredLookUnits[0]}).`
        : null),
  };

  // 4. Components & Economy
  const isComponentPack = (family: string): boolean =>
    family === "component" || family === "components";
  const componentPacks = packs.filter((p) => isComponentPack(p.family));
  const invalidPriceGoods = goods.filter((g) => (g.reference_major ?? 0) <= 0);
  const econErrors =
    econFindings.filter((f) => f.severity === "error").length +
    invalidPriceGoods.length;
  const econWarns = econFindings.filter((f) => f.severity !== "error").length;
  const econScore = clampScore(100 - econErrors * 18 - econWarns * 6);
  const econPillar: StudioHealthPillarCard = {
    id: "economy",
    label: "Components & Economy",
    score: econScore,
    grade: gradeForScore(econScore),
    headlineMetric: `${goods.length} goods · ${componentPacks.length} packs`,
    errorCount: econErrors,
    warningCount: econWarns,
    focusPackId:
      econFindings[0]?.pack_id ??
      (invalidPriceGoods.length > 0 ? "market/goods.json" : null) ??
      componentPacks[0]?.id ??
      null,
    topIssue:
      econFindings[0]?.message ??
      (invalidPriceGoods.length > 0
        ? `${invalidPriceGoods.length} market good(s) have non-positive reference price.`
        : null),
  };

  // 5. Solar Corridor & Ports
  const totalVendors = ports.reduce((acc, p) => acc + (p.vendors?.length ?? 0), 0);
  const corrErrors = corridorFindings.filter((f) => f.severity === "error").length;
  const corrWarns = corridorFindings.filter((f) => f.severity !== "error").length;
  const corrScore = clampScore(100 - corrErrors * 18 - corrWarns * 6);
  const corridorPillar: StudioHealthPillarCard = {
    id: "corridor",
    label: "Solar Corridor",
    score: corrScore,
    grade: gradeForScore(corrScore),
    headlineMetric: `${ports.length} ports · ${totalVendors} vendors`,
    errorCount: corrErrors,
    warningCount: corrWarns,
    focusPackId:
      corridorFindings[0]?.pack_id ??
      (ports.length > 0 ? "tacsim.lane.ceres_phobos" : null),
    topIssue: corridorFindings[0]?.message ?? null,
  };

  // 6. Workspace & Live Drift
  const verifiedStaged = stagedFiles.filter(
    (f) => f.checked && f.refusals.length === 0,
  ).length;
  const wsErrors = workspaceFindings.filter((f) => f.severity === "error").length;
  const wsWarns =
    workspaceFindings.filter((f) => f.severity !== "error").length +
    audit.driftCount;
  const wsScore = clampScore(100 - wsErrors * 20 - wsWarns * 6);
  const firstProblemStaged = stagedFiles.find(
    (f) => f.refusals.length > 0 || !f.checked,
  );
  const workspacePillar: StudioHealthPillarCard = {
    id: "workspace",
    label: "Workspace & Drift",
    score: wsScore,
    grade: gradeForScore(wsScore),
    headlineMetric:
      stagedFiles.length > 0
        ? `${verifiedStaged}/${stagedFiles.length} staged signed · ${audit.driftCount} drift`
        : `${audit.driftCount} live drift · Clean workspace`,
    errorCount: wsErrors,
    warningCount: wsWarns,
    focusPackId:
      firstProblemStaged?.id ?? audit.drift[0]?.pack_id ?? null,
    topIssue:
      workspaceFindings[0]?.message ??
      (audit.drift[0] ? `${audit.drift[0].pack_id}: ${audit.drift[0].detail}` : null),
  };

  const pillars: StudioHealthPillarCard[] = [
    stationPillar,
    castPillar,
    unitPillar,
    econPillar,
    corridorPillar,
    workspacePillar,
  ];

  const overallScore = clampScore(
    pillars.reduce((acc, p) => acc + p.score, 0) / pillars.length,
  );

  // Pick single highest-urgency pack across all pillars
  const sortedByUrgency = [...pillars]
    .filter((p) => p.score < 100 && p.focusPackId)
    .sort(
      (a, b) =>
        b.errorCount - a.errorCount ||
        a.score - b.score ||
        b.warningCount - a.warningCount,
    );
  const topPillar = sortedByUrgency[0] ?? null;

  return {
    overallScore,
    overallGrade: gradeForScore(overallScore),
    totalPacks: packs.length,
    totalStations: stations.length,
    stationHubCount,
    relayCompoundCount,
    surfaceSiteCount,
    totalNpcs: npcs.length,
    totalUnits: units.length,
    groundUnitCount,
    shipCount,
    totalLooks: looks.length,
    totalPorts: ports.length,
    totalGoods: goods.length,
    uncoveredLookUnits,
    emptyDetailRoomCount,
    pillars,
    topPriorityPackId: topPillar?.focusPackId ?? null,
    topPriorityReason: topPillar
      ? `${topPillar.label}: ${topPillar.topIssue ?? `${topPillar.score}% health`}`
      : null,
  };
}

export type TriageSeverityTier = "blocker" | "high" | "medium" | "low";
export type ReleaseGateStatus = "ship_ready" | "needs_triage" | "blocked";

export interface StudioPackTriageItem {
  packId: string;
  pillarId: HealthPillarId;
  errorCount: number;
  warningCount: number;
  driftCount: number;
  issueCount: number;
  urgencyScore: number;
  severityTier: TriageSeverityTier;
  topMessage: string;
}

export interface StudioReleaseScorecard {
  dashboard: StudioExecutiveDashboardReport;
  hotspots: StudioPackTriageItem[];
  blockerPackCount: number;
  totalTrackedIssues: number;
  releaseGateStatus: ReleaseGateStatus;
  estimatedTriageMinutes: number;
  markdownSummary: string;
}

function categoryToPillar(cat: string): HealthPillarId {
  switch (cat) {
    case "station":
      return "stations";
    case "npc":
    case "quest":
    case "cast":
      return "cast";
    case "unit":
    case "look":
    case "arena":
    case "encounter":
    case "doctrine":
    case "mind":
      return "units";
    case "industry":
    case "component":
    case "goods":
    case "economy":
      return "economy";
    case "corridor":
    case "port":
    case "relay":
      return "corridor";
    default:
      return "workspace";
  }
}

function roundIntAwayHealth(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Aggregate every project audit finding, live-world drift entry, empty-detail station,
 * uncovered ground unit look, and invalid-price market good into a pack-grouped
 * hotspot triage queue and release readiness scorecard.
 */
export function buildStudioTriageQueue(
  catalog: CatalogData | null,
  stagedFiles: readonly StagedWorkspaceFile[] = [],
): StudioReleaseScorecard {
  const audit = evaluateProjectAudit(catalog, stagedFiles);
  const dashboard = buildStudioExecutiveDashboard(catalog, stagedFiles);

  interface Bucket {
    packId: string;
    pillarId: HealthPillarId;
    errorCount: number;
    warningCount: number;
    driftCount: number;
    topMessage: string;
    topIsError: boolean;
  }

  const buckets = new Map<string, Bucket>();
  const touch = (
    packId: string,
    pillar: HealthPillarId,
    kind: "error" | "warning" | "drift",
    message: string,
  ): void => {
    const id = packId.trim() || "workspace";
    let b = buckets.get(id);
    if (!b) {
      b = {
        packId: id,
        pillarId: pillar,
        errorCount: 0,
        warningCount: 0,
        driftCount: 0,
        topMessage: "",
        topIsError: false,
      };
      buckets.set(id, b);
    }
    if (kind === "error") {
      b.errorCount++;
      if (!b.topIsError) {
        b.topIsError = true;
        b.topMessage = message;
        b.pillarId = pillar;
      }
    } else if (kind === "warning") {
      b.warningCount++;
      if (!b.topMessage) b.topMessage = message;
    } else {
      b.driftCount++;
      if (!b.topMessage) b.topMessage = message;
    }
  };

  const serverLookReportedEntries = new Set<string>();
  for (const f of audit.findings) {
    const pillar = categoryToPillar(f.category);
    if (f.category === "look" && f.severity !== "error") {
      serverLookReportedEntries.add(f.entry_id);
    }
    touch(f.pack_id, pillar, f.severity === "error" ? "error" : "warning", f.message);
  }

  for (const d of audit.drift) {
    touch(d.pack_id || d.repo_path, "workspace", "drift", d.detail);
  }

  // Client-side executive dashboard gaps
  for (const st of catalog?.stations ?? []) {
    let emptyRooms = 0;
    for (const r of st.rooms) {
      if (!r.details || r.details.length === 0) emptyRooms++;
    }
    if (emptyRooms > 0) {
      touch(
        st.pack_id,
        "stations",
        "warning",
        `${emptyRooms} room(s) have no examine details authored.`,
      );
    }
  }

  const looks = catalog?.looks ?? [];
  if (looks.length > 0) {
    const coveredUnitIds = new Set<string>();
    for (const lk of looks) {
      for (const uid of lk.units ?? []) coveredUnitIds.add(uid);
    }
    for (const u of catalog?.units ?? []) {
      if (u.is_ship) continue;
      if (!coveredUnitIds.has(u.unit_id) && !serverLookReportedEntries.has(u.unit_id)) {
        touch(u.pack_id, "units", "warning", `Ground unit '${u.unit_id}' is missing a look binding.`);
      }
    }
  }

  for (const g of catalog?.goods ?? []) {
    if ((g.reference_major ?? 0) <= 0) {
      touch(
        "market/goods.json",
        "economy",
        "error",
        `Good '${g.id}' has non-positive reference price.`,
      );
    }
  }

  const hotspots: StudioPackTriageItem[] = [];
  let blockerPackCount = 0;
  let totalTrackedIssues = 0;
  let totalErrors = 0;
  let totalWarnings = 0;
  let totalDrifts = 0;

  for (const b of buckets.values()) {
    const issueCount = b.errorCount + b.warningCount + b.driftCount;
    const urgencyScore = b.errorCount * 30 + b.warningCount * 10 + b.driftCount * 15;
    const severityTier: TriageSeverityTier =
      b.errorCount > 0
        ? "blocker"
        : b.driftCount > 0 || urgencyScore >= 30
          ? "high"
          : urgencyScore >= 15
            ? "medium"
            : "low";
    if (severityTier === "blocker") blockerPackCount++;
    totalTrackedIssues += issueCount;
    totalErrors += b.errorCount;
    totalWarnings += b.warningCount;
    totalDrifts += b.driftCount;

    hotspots.push({
      packId: b.packId,
      pillarId: b.pillarId,
      errorCount: b.errorCount,
      warningCount: b.warningCount,
      driftCount: b.driftCount,
      issueCount,
      urgencyScore,
      severityTier,
      topMessage: b.topMessage,
    });
  }

  hotspots.sort((a, b) => {
    if (b.urgencyScore !== a.urgencyScore) return b.urgencyScore - a.urgencyScore;
    if (b.errorCount !== a.errorCount) return b.errorCount - a.errorCount;
    if (b.warningCount !== a.warningCount) return b.warningCount - a.warningCount;
    return a.packId < b.packId ? -1 : a.packId > b.packId ? 1 : 0;
  });

  const releaseGateStatus: ReleaseGateStatus =
    blockerPackCount > 0 ? "blocked" : hotspots.length > 0 ? "needs_triage" : "ship_ready";
  const estimatedTriageMinutes = roundIntAwayHealth(
    totalErrors * 4 + totalWarnings * 1.5 + totalDrifts * 3,
  );

  const gateLabel =
    releaseGateStatus === "ship_ready"
      ? "Ship Ready"
      : releaseGateStatus === "blocked"
        ? "Blocked"
        : "Needs Triage";
  const mdLines: string[] = [
    "## Content Studio Release Triage Scorecard",
    "",
    `- **Release Gate:** ${gateLabel}`,
    `- **Executive Health:** ${dashboard.overallScore}% (${dashboard.overallGrade})`,
    `- **Hotspot Packs:** ${hotspots.length} (${blockerPackCount} blocker)`,
    `- **Tracked Issues:** ${totalTrackedIssues} (~${estimatedTriageMinutes} min triage estimate)`,
  ];
  if (hotspots.length > 0) {
    mdLines.push(
      "",
      "| Pack | Pillar | Tier | E / W / D | Top Issue |",
      "| :--- | :--- | :---: | :---: | :--- |",
    );
    for (const h of hotspots) {
      mdLines.push(
        `| \`${h.packId}\` | ${h.pillarId} | ${h.severityTier} | ${h.errorCount} / ${h.warningCount} / ${h.driftCount} | ${h.topMessage.replace(/\|/g, "/")} |`,
      );
    }
  }

  return {
    dashboard,
    hotspots,
    blockerPackCount,
    totalTrackedIssues,
    releaseGateStatus,
    estimatedTriageMinutes,
    markdownSummary: mdLines.join("\n"),
  };
}

export type LiveStudioRemediationAction = "heal_pack" | "sync_cross_pack" | "inspect_pack";
export type LiveStudioVerdict = "ship_ready" | "auto_healable" | "needs_triage" | "blocked";

export interface LiveStudioHotspot {
  packId: string;
  domain: string;
  pillarId: HealthPillarId;
  catalogErrorCount: number;
  catalogWarningCount: number;
  driftCount: number;
  stagedErrorCount: number;
  stagedWarningCount: number;
  stagedScore: number;
  regressed: boolean;
  scoreDelta: number;
  crossPackBreakCount: number;
  autoFixableCount: number;
  recommendedAction: LiveStudioRemediationAction;
  urgencyScore: number;
  severityTier: TriageSeverityTier;
  topMessage: string;
}

export interface LiveStudioCommandCenterReport {
  scorecard: StudioReleaseScorecard;
  workspaceRollup: WorkspaceQualityRollupReport;
  workspaceDelta: WorkspaceQualityDeltaReport;
  crossPackAudit: WorkspaceCrossPackAuditReport;
  liveHotspots: LiveStudioHotspot[];
  stagedPackCount: number;
  auditedStagedCount: number;
  regressedPackCount: number;
  improvedPackCount: number;
  crossPackBrokenCount: number;
  autoFixableTotal: number;
  blockerCount: number;
  liveReadinessScore: number;
  liveGrade: WorkspaceQualityGrade;
  releaseVerdict: LiveStudioVerdict;
  oneClickFixAvailable: boolean;
  oneClickFixSummary: string;
  markdownReport: string;
}

export interface LiveStudioOneClickFixResult {
  applied: boolean;
  healedDomainFilesCount: number;
  healedDomainActions: number;
  syncedCrossPackFilesCount: number;
  syncedCrossPackLinks: number;
  updatedDocs: Array<{ id: string; nextDoc: JsonValue }>;
  beforeScore: number;
  afterScore: number;
  beforeGrade: WorkspaceQualityGrade;
  afterGrade: WorkspaceQualityGrade;
  beforeVerdict: LiveStudioVerdict;
  afterVerdict: LiveStudioVerdict;
  beforeReport: LiveStudioCommandCenterReport;
  afterReport: LiveStudioCommandCenterReport;
  summary: string;
}

function cmpOrdinalHealth(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function qualityGradeForScore(score: number): WorkspaceQualityGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function domainToPillar(domain: string): HealthPillarId {
  switch (domain) {
    case "station":
    case "region":
      return "stations";
    case "cast":
    case "quest":
    case "charter":
      return "cast";
    case "unit":
    case "look":
    case "arena":
    case "encounter":
    case "mind":
    case "ship_interior":
    case "ship_logistics":
    case "shipyard":
    case "space_fit":
    case "space_mount":
    case "weapon":
    case "sensor":
    case "ballistics":
    case "proving":
    case "workshop":
      return "units";
    case "goods":
    case "industry":
    case "storefront":
    case "resource":
    case "tool":
    case "hardware":
    case "recipe":
      return "economy";
    case "corridor":
    case "relay":
    case "relay_network":
    case "outer_body":
      return "corridor";
    default:
      return "workspace";
  }
}

/**
 * Unified Live Studio Command Center combining server catalog health/triage,
 * all 31 staged Content Studio domain quality gates, baseline-vs-staged quality
 * delta regressions, and cross-pack staged reference consistency (Engine #108).
 */
export function buildLiveStudioCommandCenter(
  catalog: CatalogData | null,
  stagedFiles: readonly StagedWorkspaceFile[] = [],
): LiveStudioCommandCenterReport {
  const scorecard = buildStudioTriageQueue(catalog, stagedFiles);
  const workspaceRollup = analyzeWorkspaceQualityRollup(stagedFiles, catalog);
  const workspaceDelta = analyzeWorkspaceQualityDelta(stagedFiles, catalog);
  const crossPackAudit = auditWorkspaceCrossPackRefs(stagedFiles, catalog);

  interface LiveBucket {
    packId: string;
    domain: string;
    pillarId: HealthPillarId;
    catalogErrorCount: number;
    catalogWarningCount: number;
    driftCount: number;
    stagedErrorCount: number;
    stagedWarningCount: number;
    stagedScore: number;
    regressed: boolean;
    scoreDelta: number;
    crossPackBreakCount: number;
    crossPackAutoSyncCount: number;
    stagedAutoFixCount: number;
    crossPackMessage: string;
    stagedErrorMessage: string;
    catalogMessage: string;
    stagedWarnMessage: string;
  }

  const buckets = new Map<string, LiveBucket>();
  const ensure = (packId: string, pillar: HealthPillarId, domain = "catalog"): LiveBucket => {
    const id = packId.trim() || "workspace";
    let b = buckets.get(id);
    if (!b) {
      b = {
        packId: id,
        domain,
        pillarId: pillar,
        catalogErrorCount: 0,
        catalogWarningCount: 0,
        driftCount: 0,
        stagedErrorCount: 0,
        stagedWarningCount: 0,
        stagedScore: 100,
        regressed: false,
        scoreDelta: 0,
        crossPackBreakCount: 0,
        crossPackAutoSyncCount: 0,
        stagedAutoFixCount: 0,
        crossPackMessage: "",
        stagedErrorMessage: "",
        catalogMessage: "",
        stagedWarnMessage: "",
      };
      buckets.set(id, b);
    }
    return b;
  };

  for (const h of scorecard.hotspots) {
    const b = ensure(h.packId, h.pillarId, "catalog");
    b.catalogErrorCount += h.errorCount;
    b.catalogWarningCount += h.warningCount;
    b.driftCount += h.driftCount;
    if (!b.catalogMessage) b.catalogMessage = h.topMessage;
  }

  const deltaById = new Map(workspaceDelta.rows.map((r) => [r.id, r]));
  for (const row of workspaceRollup.rows) {
    const delta = deltaById.get(row.id);
    const isRegressed = delta?.trend === "regressed";
    const hasIssue =
      row.errorCount > 0 || row.warningCount > 0 || row.autoFixableCount > 0 || isRegressed;
    if (!hasIssue && !buckets.has(row.id)) continue;

    const b = ensure(row.id, domainToPillar(row.domain), row.domain);
    b.domain = row.domain;
    b.pillarId = domainToPillar(row.domain);
    b.stagedErrorCount = row.errorCount;
    b.stagedWarningCount = row.warningCount;
    b.stagedScore = row.readinessScore;
    b.stagedAutoFixCount = row.autoFixableCount;
    if (delta) {
      b.regressed = isRegressed;
      b.scoreDelta = delta.scoreDelta;
    }
    if (row.errorCount > 0 && row.nextAction) b.stagedErrorMessage = row.nextAction;
    else if (row.warningCount > 0 && row.nextAction) b.stagedWarnMessage = row.nextAction;
  }

  for (const f of crossPackAudit.findings) {
    const existing = buckets.get(f.sourceFileId);
    const b = ensure(
      f.sourceFileId,
      existing ? existing.pillarId : "workspace",
      existing ? existing.domain : "catalog",
    );
    b.crossPackBreakCount += 1;
    if (f.autoSyncable) b.crossPackAutoSyncCount += 1;
    if (!b.crossPackMessage) b.crossPackMessage = f.message;
  }

  const liveHotspots: LiveStudioHotspot[] = [];
  let blockerCount = 0;
  for (const b of buckets.values()) {
    const totalErrs = b.catalogErrorCount + b.stagedErrorCount + b.crossPackBreakCount;
    const totalWarns = b.catalogWarningCount + b.stagedWarningCount;
    const autoFixableCount = b.stagedAutoFixCount + b.crossPackAutoSyncCount;
    if (totalErrs === 0 && totalWarns === 0 && b.driftCount === 0 && !b.regressed) continue;

    const urgencyScore =
      totalErrs * 30 + totalWarns * 10 + b.driftCount * 15 + (b.regressed ? 25 : 0);
    const severityTier: TriageSeverityTier =
      totalErrs > 0
        ? "blocker"
        : b.regressed || b.driftCount > 0 || urgencyScore >= 30
          ? "high"
          : urgencyScore >= 15
            ? "medium"
            : "low";
    if (severityTier === "blocker") blockerCount += 1;

    const recommendedAction: LiveStudioRemediationAction =
      b.stagedAutoFixCount > 0
        ? "heal_pack"
        : b.crossPackAutoSyncCount > 0
          ? "sync_cross_pack"
          : "inspect_pack";

    const topMessage =
      b.crossPackMessage ||
      b.stagedErrorMessage ||
      b.catalogMessage ||
      b.stagedWarnMessage ||
      `${b.packId} requires review.`;

    liveHotspots.push({
      packId: b.packId,
      domain: b.domain,
      pillarId: b.pillarId,
      catalogErrorCount: b.catalogErrorCount,
      catalogWarningCount: b.catalogWarningCount,
      driftCount: b.driftCount,
      stagedErrorCount: b.stagedErrorCount,
      stagedWarningCount: b.stagedWarningCount,
      stagedScore: b.stagedScore,
      regressed: b.regressed,
      scoreDelta: b.scoreDelta,
      crossPackBreakCount: b.crossPackBreakCount,
      autoFixableCount,
      recommendedAction,
      urgencyScore,
      severityTier,
      topMessage,
    });
  }

  liveHotspots.sort(
    (a, b) =>
      b.urgencyScore - a.urgencyScore ||
      b.catalogErrorCount +
        b.stagedErrorCount +
        b.crossPackBreakCount -
        (a.catalogErrorCount + a.stagedErrorCount + a.crossPackBreakCount) ||
      b.crossPackBreakCount - a.crossPackBreakCount ||
      cmpOrdinalHealth(a.packId, b.packId),
  );

  const stagedPackCount = stagedFiles.length;
  const auditedStagedCount = workspaceRollup.auditedFiles;
  const regressedPackCount = workspaceDelta.regressedCount;
  const improvedPackCount = workspaceDelta.improvedCount;
  const crossPackBrokenCount = crossPackAudit.brokenLinksCount;
  const autoFixableTotal = workspaceRollup.totalAutoFixable + crossPackAudit.autoSyncableCount;

  let liveReadinessScore: number;
  if (stagedPackCount === 0) {
    liveReadinessScore = scorecard.dashboard.overallScore;
  } else {
    const weighted = roundIntAwayHealth(
      scorecard.dashboard.overallScore * 0.4 +
        workspaceRollup.overallScore * 0.4 +
        crossPackAudit.consistencyScore * 0.2,
    );
    const penalized = Math.max(0, Math.min(100, weighted - regressedPackCount * 5));
    const hasHardBlocker =
      workspaceRollup.totalErrors > 0 ||
      crossPackBrokenCount > 0 ||
      scorecard.blockerPackCount > 0;
    liveReadinessScore = hasHardBlocker ? Math.min(penalized, 74) : penalized;
  }

  const liveGrade = qualityGradeForScore(liveReadinessScore);
  const releaseVerdict: LiveStudioVerdict =
    liveHotspots.length === 0 && workspaceRollup.totalErrors === 0 && crossPackBrokenCount === 0
      ? "ship_ready"
      : (workspaceRollup.totalErrors > 0 || crossPackBrokenCount > 0 || regressedPackCount > 0) &&
          autoFixableTotal > 0 &&
          scorecard.blockerPackCount === 0
        ? "auto_healable"
        : blockerCount > 0
          ? "blocked"
          : "needs_triage";

  const oneClickFixAvailable = autoFixableTotal > 0;
  const oneClickFixSummary = oneClickFixAvailable
    ? `Fix ${autoFixableTotal} auto-healable issue(s) (${workspaceRollup.totalAutoFixable} domain heal + ${crossPackAudit.autoSyncableCount} cross-pack sync)`
    : "No automated workspace fixes pending.";

  const verdictLabel =
    releaseVerdict === "ship_ready"
      ? "Ship Ready"
      : releaseVerdict === "auto_healable"
        ? "Auto-Healable"
        : releaseVerdict === "blocked"
          ? "Blocked"
          : "Needs Triage";
  const md: string[] = [
    "## Live Content Studio Command Center",
    "",
    `- **Live Readiness:** Grade ${liveGrade} (${liveReadinessScore}%) · **Verdict:** ${verdictLabel}`,
    `- **Workspace 31-Domain Gate:** Grade ${workspaceRollup.overallGrade} (${workspaceRollup.overallScore}% across ${auditedStagedCount}/${stagedPackCount} staged)`,
    `- **Quality Delta:** ${improvedPackCount} improved · ${regressedPackCount} regressed`,
    `- **Cross-Pack Consistency:** Grade ${crossPackAudit.grade} (${crossPackAudit.consistencyScore}% · ${crossPackBrokenCount} broken link(s))`,
    `- **1-Click Remediation:** ${oneClickFixSummary}`,
  ];

  return {
    scorecard,
    workspaceRollup,
    workspaceDelta,
    crossPackAudit,
    liveHotspots,
    stagedPackCount,
    auditedStagedCount,
    regressedPackCount,
    improvedPackCount,
    crossPackBrokenCount,
    autoFixableTotal,
    blockerCount,
    liveReadinessScore,
    liveGrade,
    releaseVerdict,
    oneClickFixAvailable,
    oneClickFixSummary,
    markdownReport: md.join("\n"),
  };
}

/**
 * 1-Click Unified Command Center Remediation: runs 31-domain batch quality heal
 * followed by cross-pack staged reference sync, and returns merged updated docs
 * along with before-vs-after Live Command Center reports.
 */
export function executeLiveStudioOneClickFix(
  catalog: CatalogData | null,
  stagedFiles: readonly StagedWorkspaceFile[] = [],
): LiveStudioOneClickFixResult {
  const beforeReport = buildLiveStudioCommandCenter(catalog, stagedFiles);
  if (stagedFiles.length === 0 || !beforeReport.oneClickFixAvailable) {
    return {
      applied: false,
      healedDomainFilesCount: 0,
      healedDomainActions: 0,
      syncedCrossPackFilesCount: 0,
      syncedCrossPackLinks: 0,
      updatedDocs: [],
      beforeScore: beforeReport.liveReadinessScore,
      afterScore: beforeReport.liveReadinessScore,
      beforeGrade: beforeReport.liveGrade,
      afterGrade: beforeReport.liveGrade,
      beforeVerdict: beforeReport.releaseVerdict,
      afterVerdict: beforeReport.releaseVerdict,
      beforeReport,
      afterReport: beforeReport,
      summary: "No automated workspace fixes needed.",
    };
  }

  const updatedMap = new Map<string, JsonValue>();

  // Pass 1: 31-domain batch quality heal
  const healRes = healWorkspaceStagedPacks(stagedFiles, catalog);
  for (const hf of healRes.healedFiles) {
    updatedMap.set(hf.id, hf.nextDoc);
  }
  const afterHealStaged: StagedWorkspaceFile[] = stagedFiles.map((f) => {
    const nextDoc = updatedMap.get(f.id);
    return nextDoc ? { ...f, currentDoc: nextDoc } : f;
  });

  // Pass 2: Cross-pack staged reference sync
  const syncRes = syncWorkspaceCrossPackRefs(afterHealStaged, catalog);
  for (const u of syncRes.updatedDocs) {
    updatedMap.set(u.id, u.nextDoc);
  }
  const afterSyncStaged: StagedWorkspaceFile[] = afterHealStaged.map((f) => {
    const nextDoc = updatedMap.get(f.id);
    return nextDoc ? { ...f, currentDoc: nextDoc } : f;
  });

  const updatedDocs = [...updatedMap.entries()]
    .sort((a, b) => cmpOrdinalHealth(a[0], b[0]))
    .map(([id, nextDoc]) => ({ id, nextDoc }));

  const applied = updatedDocs.length > 0;
  const afterReport = applied
    ? buildLiveStudioCommandCenter(catalog, afterSyncStaged)
    : beforeReport;

  return {
    applied,
    healedDomainFilesCount: healRes.healedFilesCount,
    healedDomainActions: healRes.totalActions,
    syncedCrossPackFilesCount: syncRes.syncedFilesCount,
    syncedCrossPackLinks: syncRes.linksRepaired,
    updatedDocs,
    beforeScore: beforeReport.liveReadinessScore,
    afterScore: afterReport.liveReadinessScore,
    beforeGrade: beforeReport.liveGrade,
    afterGrade: afterReport.liveGrade,
    beforeVerdict: beforeReport.releaseVerdict,
    afterVerdict: afterReport.releaseVerdict,
    beforeReport,
    afterReport,
    summary: applied
      ? `Command Center fixed ${updatedDocs.length} file(s) (${healRes.totalActions} domain heal + ${syncRes.linksRepaired} cross-pack sync): Grade ${beforeReport.liveGrade} ${beforeReport.liveReadinessScore}% -> Grade ${afterReport.liveGrade} ${afterReport.liveReadinessScore}%.`
      : "No automated workspace fixes needed.",
  };
}
