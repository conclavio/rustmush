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
