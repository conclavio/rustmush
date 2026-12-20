// Pure DOM-free Studio-Wide Executive Health Dashboard aggregating live scores
// across Stations, Cast & Quests, Fleet Units & Looks, Economy/Components,
// Solar Corridor, and Workspace PR Readiness (Content Studio PR 50).
import type { CatalogData } from "./store";
import type { StagedWorkspaceFile } from "./workspace-pr";
import { evaluateProjectAudit } from "./integrity-audit";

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
