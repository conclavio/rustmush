// Cross-Workspace Multi-Pack Content Quality Rollup & 1-Click Batch Studio Healer
// (Content Studio PR 218/220/221 — 30-Domain Full Content Studio Coverage).
// Classifies staged workspace documents across all 30 Content Studio domains, dispatches
// each pack to its unified readiness scorecard and 1-click idempotent healer, and
// produces a release-ready multi-pack scorecard + PR markdown summary.
import type { JsonValue } from "../proto";
import type {
  CatalogData,
  GoodCatalogEntry,
  PackSummary,
  UnitCatalogEntry,
} from "./store";
import type { PreflightContentPrResponse, StagedWorkspaceFile } from "./workspace-pr";
import {
  analyzePrReleaseImpact,
  analyzeWorkspaceReleasePrep,
  composeStructuredPrBody,
  prepareWorkspaceForPr,
  suggestPrMetadata,
  type PrReleaseImpactReport,
  type WorkspaceReleasePrepReport,
} from "./pr-readiness";
import {
  analyzeStationReleaseGate,
  auditCatalogStationPortfolioMatrix,
  healStationReleaseGateFull,
  isCastPackDoc,
  isStationPackDoc,
} from "./station-release-gate";
import {
  analyzeUnitReleaseGate,
  auditCatalogUnitFleetMatrix,
  healUnitReleaseGateFull,
  isUnitPackDoc,
} from "./unit-release-gate";
import { extractQuestModels } from "./quest-editor";
import {
  analyzeQuestPackCampaignReadiness,
  auditCatalogQuestCoverage,
  healQuestPackIntegrity,
  type QuestCoveragePackInput,
} from "./quest-integrity-audit";
import {
  analyzeLookVisualReadiness,
  healLookVisualQuality,
} from "./look-silhouette-audit";
import {
  analyzeSpaceFitPackReadiness,
  auditCatalogSpaceOrdnanceSuite,
  healSpaceFitPack,
  isSpaceFitPackDoc,
  isSpaceMountPackDoc,
} from "./space-fit-audit";
import {
  analyzeGovernedHardwarePackReadiness,
  auditCatalogRelayHardwareEcosystem,
  healGovernedHardwarePack,
  isRelayHardwareEcosystemPackDoc,
} from "./hardware-relay-studio";
import {
  analyzeMiningToolReadiness,
  analyzeResourceTableReadiness,
  auditCatalogFieldOpsSuite,
  healMiningTool,
  healResourceTable,
  isFieldOpsSuitePackDoc,
} from "./resource-tool-audit";
import {
  analyzeEncounterSuiteReadiness,
  analyzePicketCast,
  auditEncounterCatalogMatrix,
  detectEncounterSuiteKind,
  doctrineSourcesOf,
  healEncounterSuite,
  type DoctrineSources,
} from "./encounter-studio";
import {
  analyzeMindSuiteReadiness,
  auditMindDoctrineFleetMatrix,
  healMindSuite,
  type MindDoctrineBundleInput,
} from "./mind-envelope-studio";
import {
  analyzeCorridorServiceReadiness,
  healCorridorNetworkServices,
} from "./corridor-network-audit";
import {
  analyzeGoodsCatalogReadiness,
  healGoodsCatalogFull,
} from "./goods-catalog-audit";
import {
  analyzeIndustryPackReadiness,
  healIndustryPackFull,
} from "./industry-facility-audit";
import { hullUnitsCatalog } from "./staged-catalog-overlay";
import {
  analyzeHullLayupReadiness,
  healHullLayupFleetPack,
} from "./hull-layup-audit";
import {
  analyzeCharterPackReadiness,
  auditCatalogCharterPortfolio,
  healCharterPackFull,
  isCharterPortfolioPackDoc,
} from "./charter-contract-audit";
import {
  analyzeRelayConductSuiteReadiness,
  healRelayConductSuite,
} from "./relay-conduct-studio";
import {
  analyzeArenaReadiness,
  benchmarkArenaSuite,
  healArenaFull,
} from "./arena-route-audit";
import {
  analyzeOuterBodiesReadiness,
  healOuterBodiesPack,
} from "./outer-bodies-studio";
import {
  analyzeGroundWeaponPackReadiness,
  auditCatalogWeaponArsenal,
  healGroundWeaponPack,
  isGroundWeaponPackDoc,
} from "./ground-weapon-audit";
import {
  analyzeSpaceMountPackReadiness,
  healSpaceMountPack,
} from "./space-mount-ballistics";
import {
  analyzeSensorEwPackReadiness,
  auditCatalogSensorEwSuite,
  healSensorEwPack,
  isSensorEwPackDoc,
} from "./sensor-ew-matrix";
import {
  analyzeBallisticsPowerPackReadiness,
  auditCatalogBallisticsPowerSuite,
  healBallisticsPowerPack,
  isBallisticsPowerPackDoc,
} from "./ballistics-power-studio";
import {
  auditCatalogEconomyNetwork,
  isGoodsTableDoc,
  isRecipePackDoc,
} from "./supply-chain-graph";
import {
  analyzeCabTemplatesReadiness,
  analyzeWorkshopTariffReadiness,
  healCabTemplatesFull,
  healWorkshopTariffCompliance,
} from "./workshop-cab-audit";
import {
  analyzeCastPackReleaseGate,
  healCastPackFull,
} from "./cast-pack-audit";
import {
  analyzeRegionBiomeReadiness,
  auditCatalogRegionAtlas,
  healRegionBiomePack,
  isRegionBiomePackDoc,
} from "./region-biome-audit";
import {
  analyzeRelayCoverageReadiness,
  extractRelayNetworkEntry,
  healRelayNetworkPack,
} from "./relay-coverage-audit";
import { studioGunCatalog, type GunCatalog } from "./shipped-guns";

export type WorkspaceQualityGrade = "A" | "B" | "C" | "D" | "F";

export type WorkspaceQualityDomain =
  | "station"
  | "unit"
  | "quest"
  | "look"
  | "space_fit"
  | "governed_hardware"
  | "corridor"
  | "goods"
  | "industry"
  | "hull_layup"
  | "charter"
  | "cast"
  | "region"
  | "relay_network"
  | "relay_service"
  | "proving_conduct"
  | "arena"
  | "outer_bodies"
  | "ground_weapon"
  | "space_mount"
  | "sensor_ew"
  | "ballistics_power"
  | "workshop_tariff"
  | "cab_templates"
  | "resource_table"
  | "mining_tool"
  | "raiders_table"
  | "proving_scenarios"
  | "picket_cast"
  | "mind_envelope"
  | "mind_manifest"
  | "unsupported";

export interface WorkspaceQualityFileInput {
  id: string;
  repoPath: string;
  currentDoc: JsonValue;
  /** What the base branch holds. With it, a unit that this file no longer has leaves the hull audit. */
  baselineDoc?: JsonValue | null;
}

export interface WorkspaceFileQualityRow {
  id: string;
  repoPath: string;
  domain: WorkspaceQualityDomain;
  supported: boolean;
  readinessScore: number;
  grade: WorkspaceQualityGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  nextAction: string;
}

export interface WorkspaceQualityRollupReport {
  totalFiles: number;
  auditedFiles: number;
  unsupportedFiles: number;
  passingFiles: number;
  blockedFiles: number;
  healableFiles: number;
  totalErrors: number;
  totalWarnings: number;
  totalAutoFixable: number;
  lowestScore: number;
  averageScore: number;
  overallScore: number;
  overallGrade: WorkspaceQualityGrade;
  readyForRelease: boolean;
  worstFileId: string;
  rows: WorkspaceFileQualityRow[];
  markdownSummary: string;
}

export interface WorkspaceBatchHealFileSummary {
  id: string;
  repoPath: string;
  domain: WorkspaceQualityDomain;
  actionsCount: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: WorkspaceQualityGrade;
  gradeAfter: WorkspaceQualityGrade;
  nextDoc: JsonValue;
}

export interface WorkspaceBatchHealResult {
  healed: boolean;
  healedFilesCount: number;
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: WorkspaceQualityGrade;
  gradeAfter: WorkspaceQualityGrade;
  healedFiles: WorkspaceBatchHealFileSummary[];
  reportBefore: WorkspaceQualityRollupReport;
  reportAfter: WorkspaceQualityRollupReport;
  summary: string;
}

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isObj(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function roundAwayFromZero(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

function gradeForScore(score: number): WorkspaceQualityGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function normalizeGrade(raw: string, fallbackScore: number): WorkspaceQualityGrade {
  if (raw === "A" || raw === "B" || raw === "C" || raw === "D" || raw === "F") {
    return raw;
  }
  return gradeForScore(fallbackScore);
}

/**
 * Deterministically classify a staged workspace document into one of 16
 * supported Content Studio quality domains (or `"unsupported"`).
 */
export function detectWorkspacePackDomain(
  doc: JsonValue,
  repoPath = "",
): WorkspaceQualityDomain {
  if (!isObj(doc)) return "unsupported";
  const pathLower = repoPath.trim().toLowerCase().replace(/\\/g, "/");
  if (pathLower.endsWith(".rhai") || doc.kind === "mind_script") {
    return "unsupported";
  }

  const kinds = new Set<string>();
  if (isObj(doc.entries)) {
    for (const raw of Object.values(doc.entries)) {
      if (isObj(raw) && typeof raw.kind === "string" && raw.kind.trim()) {
        kinds.add(raw.kind.trim());
      }
    }
  }

  // Entry-kind packs (ordered from most specific to general)
  if (kinds.has("room") || kinds.has("neighborhood") || pathLower.includes("neighborhood.")) {
    return "station";
  }
  if (kinds.has("unit") || pathLower.includes("units/")) {
    return "unit";
  }
  if (kinds.has("quest") || pathLower.includes("quests/")) {
    return "quest";
  }
  if (kinds.has("space_fit") || pathLower.includes("space/fits")) {
    return "space_fit";
  }
  if (
    kinds.has("hardware_catalogue") ||
    kinds.has("hardware_recipe") ||
    pathLower.includes("governed_hardware")
  ) {
    return "governed_hardware";
  }
  if (kinds.has("arena") || pathLower.includes("arenas/")) {
    return "arena";
  }
  if (kinds.has("hull_layup") || pathLower.includes("industry/hulls")) {
    return "hull_layup";
  }
  if (
    kinds.has("recipe") ||
    pathLower.includes("industry/recipes") ||
    pathLower.includes("relays/manufacture")
  ) {
    return "industry";
  }
  if (
    kinds.has("crew_contract") ||
    kinds.has("passenger_contract") ||
    kinds.has("crew_offer") ||
    kinds.has("passenger") ||
    pathLower.includes("charters/") ||
    pathLower.includes("crew/") ||
    pathLower.includes("passengers/")
  ) {
    return "charter";
  }
  if (kinds.has("relay_network") || pathLower.includes("relays/luna")) {
    return "relay_network";
  }
  if (kinds.has("npc") || kinds.has("lore") || pathLower.includes("cast/")) {
    return "cast";
  }
  if (kinds.has("port") || kinds.has("route") || pathLower.includes("lane/")) {
    return "corridor";
  }
  if (kinds.has("region") || kinds.has("locality") || pathLower.includes("atlas/region.")) {
    return "region";
  }
  if (kinds.has("weapon")) {
    return "ground_weapon";
  }
  if (kinds.has("space_mount")) {
    return "space_mount";
  }
  if (kinds.has("sensor") || kinds.has("ecm")) {
    return "sensor_ew";
  }
  if (
    kinds.has("ammunition") ||
    kinds.has("core") ||
    kinds.has("plant") ||
    kinds.has("resolution")
  ) {
    return "ballistics_power";
  }
  if (kinds.has("body") || Array.isArray(doc.bodies) || pathLower.includes("outer_bodies")) {
    return "outer_bodies";
  }
  if (kinds.has("look") || isObj(doc.doll) || isObj(doc.sprites) || pathLower.includes("looks/")) {
    return "look";
  }

  // Top-level table / singleton packs
  if (Array.isArray(doc.goods) || pathLower.includes("goods/") || pathLower.includes("market/goods")) {
    return "goods";
  }
  if (Array.isArray(doc.resources) || pathLower.endsWith("resources.json")) {
    return "resource_table";
  }
  if ((isObj(doc.role) && typeof doc.id === "string") || pathLower.includes("tools/")) {
    return "mining_tool";
  }
  if (Array.isArray(doc.raiders) || pathLower.includes("raiders.json")) {
    return "raiders_table";
  }
  if (Array.isArray(doc.scenarios) || pathLower.includes("proving/scenarios")) {
    return "proving_scenarios";
  }
  if ((isObj(doc.corvette) && isObj(doc.raider)) || pathLower.includes("picket_cast")) {
    return "picket_cast";
  }
  if ((isObj(doc.policy) && isObj(doc.billing)) || pathLower.includes("relays/service")) {
    return "relay_service";
  }
  if (
    (Array.isArray(doc.cases) &&
      (Array.isArray(doc.escort_cases) ||
        Array.isArray(doc.transit_cases) ||
        typeof doc.ground === "string")) ||
    pathLower.includes("proving/conduct")
  ) {
    return "proving_conduct";
  }
  if (
    (isObj(doc.schema) && Array.isArray(doc.schema.sections)) ||
    pathLower.endsWith(".envelope.json")
  ) {
    return "mind_envelope";
  }
  if (
    (typeof doc.rated_class === "string" && typeof doc.ops_ceiling === "number") ||
    typeof doc.mind_abi === "string" ||
    (pathLower.includes("minds/") && pathLower.endsWith(".json"))
  ) {
    return "mind_manifest";
  }
  if (
    isObj(doc.templates) ||
    Array.isArray(doc.templates) ||
    pathLower.includes("cab_templates")
  ) {
    return "cab_templates";
  }
  if (isObj(doc.tariff) || pathLower.includes("workshop_tariff")) {
    return "workshop_tariff";
  }

  return "unsupported";
}

/** The hull audit's units, with `files` and the staged packs beside them laid over the server's. */
function hullUnitsFor(
  catalog: CatalogData | null,
  files: ReadonlyArray<WorkspaceQualityFileInput>,
  otherStagedDocs: ReadonlyArray<JsonValue> = [],
): ReadonlyArray<UnitCatalogEntry> {
  return hullUnitsCatalog(
    [
      ...otherStagedDocs.map((doc) => ({ id: "", repoPath: "", baselineDoc: null, currentDoc: doc })),
      ...files.map((f) => ({ ...f, baselineDoc: f.baselineDoc ?? null })),
    ],
    catalog,
  );
}

function evaluateSingleWorkspaceFile(
  file: WorkspaceQualityFileInput,
  catalog: CatalogData | null,
  guns: GunCatalog,
  hullUnits: ReadonlyArray<UnitCatalogEntry>,
  doctrineSources: DoctrineSources,
): WorkspaceFileQualityRow {
  const domain = detectWorkspacePackDomain(file.currentDoc, file.repoPath);
  const goods = catalog?.goods ?? [];
  const units = catalog?.units ?? [];
  const ports = catalog?.ports ?? [];

  switch (domain) {
    case "station": {
      const r = analyzeStationReleaseGate(file.currentDoc, catalog);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.errorCount,
        warningCount: r.warningCount,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "unit": {
      const r = analyzeUnitReleaseGate(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.errorCount,
        warningCount: r.warningCount,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "quest": {
      const quests = extractQuestModels(file.currentDoc);
      const r = analyzeQuestPackCampaignReadiness(quests, catalog, file.id);
      const autoFix = r.needsHealing ? Math.max(1, r.audit.errorCount) : 0;
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.campaignReadinessScore,
        grade: normalizeGrade(r.campaignReadinessGrade, r.campaignReadinessScore),
        readyForRelease: r.audit.errorCount === 0 && r.campaignReadinessScore >= 75,
        errorCount: r.audit.errorCount,
        warningCount: r.audit.warningCount,
        autoFixableCount: autoFix,
        nextAction: r.needsHealing
          ? "Repair quest prerequisite graph, broken refs, and prose bounds"
          : "Quest campaign integrity passed",
      };
    }
    case "look": {
      const r = analyzeLookVisualReadiness(file.currentDoc, catalog?.models ?? []);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.audit.errorCount,
        warningCount: r.audit.warnCount,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "space_fit": {
      const r = analyzeSpaceFitPackReadiness(file.currentDoc, units, guns);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "governed_hardware": {
      const r = analyzeGovernedHardwarePackReadiness(file.currentDoc, goods);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction:
          r.findings.length > 0
            ? r.findings[0]!.message
            : "Governed hardware pack readiness passed",
      };
    }
    case "resource_table": {
      const r = analyzeResourceTableReadiness(file.currentDoc, goods);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "mining_tool": {
      const r = analyzeMiningToolReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "raiders_table":
    case "proving_scenarios":
    case "picket_cast": {
      const r = analyzeEncounterSuiteReadiness(file.currentDoc, domain, catalog, doctrineSources);
      const cast = domain === "picket_cast" ? analyzePicketCast(file.currentDoc, doctrineSources) : null;
      const pinUnchecked =
        cast !== null &&
        [...cast.actors.map((a) => a.digestState), cast.droneDigestState].includes("unchecked");
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction:
          r.findings.length > 0
            ? r.findings[0]!.message
            : pinUnchecked
              ? "Doctrine digest not checked: its script is not staged"
              : "Encounter suite readiness passed",
      };
    }
    case "mind_envelope":
    case "mind_manifest": {
      const r = analyzeMindSuiteReadiness(file.currentDoc, domain);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction:
          r.findings.length > 0
            ? r.findings[0]!.message
            : "Mind suite readiness passed",
      };
    }
    case "corridor": {
      const r = analyzeCorridorServiceReadiness(file.currentDoc);
      const warnCount =
        r.oneWayLegs.length +
        r.hubsMissingPropellant.length +
        r.hubsMissingProvisions.length +
        r.thinCapitalHubs.length +
        r.asymmetricPairCount;
      const autoFix = r.needsHealing ? Math.max(1, warnCount) : 0;
      const ready = r.networkErrorCount === 0 && r.readinessScore >= 75;
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.readinessGrade, r.readinessScore),
        readyForRelease: ready,
        errorCount: r.networkErrorCount,
        warningCount: warnCount,
        autoFixableCount: autoFix,
        nextAction: r.needsHealing
          ? "Heal corridor return legs, supplies, and hub capital"
          : "Corridor service readiness passed",
      };
    }
    case "goods": {
      const r = analyzeGoodsCatalogReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction:
          r.findings.length > 0
            ? r.findings[0]!.message
            : "Goods catalog readiness passed",
      };
    }
    case "industry": {
      const r = analyzeIndustryPackReadiness(file.currentDoc, goods);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "hull_layup": {
      const r = analyzeHullLayupReadiness(file.currentDoc, hullUnits, goods);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.audit.errorCount,
        warningCount:
          r.audit.warningCount +
          r.uncoveredUnitIds.length +
          r.orphanHullEntryIds.length,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "charter": {
      const r = analyzeCharterPackReadiness(file.currentDoc, ports);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "relay_service": {
      const r = analyzeRelayConductSuiteReadiness(file.currentDoc, "relay_service", catalog);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "proving_conduct": {
      const r = analyzeRelayConductSuiteReadiness(file.currentDoc, "proving_conduct", catalog);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "arena": {
      const r = analyzeArenaReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction:
          r.findings.length > 0
            ? r.findings[0]!.message
            : "Arena combat readiness passed",
      };
    }
    case "outer_bodies": {
      const r = analyzeOuterBodiesReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.readinessGrade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrorCount,
        warningCount: r.totalWarningCount,
        autoFixableCount: r.autoFixableCount,
        nextAction:
          r.findings.length > 0
            ? r.findings[0]!.message
            : "Outer bodies readiness passed",
      };
    }
    case "ground_weapon": {
      const r = analyzeGroundWeaponPackReadiness(file.currentDoc, [], guns);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.weaponErrorCount,
        warningCount:
          r.weaponWarningCount +
          r.unknownAmmoWeaponIds.length +
          r.missingAmmoPackRequires.length +
          r.overheatingWeaponIds.length,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "space_mount": {
      const r = analyzeSpaceMountPackReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "sensor_ew": {
      const r = analyzeSensorEwPackReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "ballistics_power": {
      const r = analyzeBallisticsPowerPackReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.totalErrors,
        warningCount: r.totalWarnings,
        autoFixableCount: r.autoFixableCount,
        nextAction:
          r.findings.length > 0
            ? r.findings[0]!.message
            : "Ballistics & power readiness passed",
      };
    }
    case "workshop_tariff": {
      const r = analyzeWorkshopTariffReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount:
          r.audit.errorCount + (r.versionValid ? 0 : 1) + r.missingFieldKeys.length,
        warningCount: r.audit.warnCount,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "cab_templates": {
      const r = analyzeCabTemplatesReadiness(file.currentDoc, units);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount:
          r.audit.errorCount +
          (r.versionValid ? 0 : 1) +
          r.unknownTemplateClasses.length,
        warningCount:
          r.audit.warnCount +
          r.misclassifiedUnits.length +
          r.emptyRoomTemplates.length,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "cast": {
      const r = analyzeCastPackReleaseGate(file.currentDoc, catalog);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.errorCount,
        warningCount: r.warningCount,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "region": {
      const r = analyzeRegionBiomeReadiness(file.currentDoc);
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.grade, r.readinessScore),
        readyForRelease: r.readyForRelease,
        errorCount: r.errorCount,
        warningCount: r.warningCount,
        autoFixableCount: r.autoFixableCount,
        nextAction: r.nextPriorityAction,
      };
    }
    case "relay_network": {
      const found = extractRelayNetworkEntry(file.currentDoc);
      if (!found) {
        return {
          id: file.id,
          repoPath: file.repoPath,
          domain,
          supported: true,
          readinessScore: 100,
          grade: "A",
          readyForRelease: true,
          errorCount: 0,
          warningCount: 0,
          autoFixableCount: 0,
          nextAction: "No relay_network entry found in document",
        };
      }
      const r = analyzeRelayCoverageReadiness(found.def, catalog?.stations ?? []);
      const autoFix = r.needsHealing
        ? Math.max(1, r.audit.errorCount + r.audit.warningCount)
        : 0;
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain,
        supported: true,
        readinessScore: r.readinessScore,
        grade: normalizeGrade(r.readinessGrade, r.readinessScore),
        readyForRelease: r.audit.errorCount === 0 && r.readinessScore >= 75,
        errorCount: r.audit.errorCount,
        warningCount: r.audit.warningCount,
        autoFixableCount: autoFix,
        nextAction: r.needsHealing
          ? "Repair relay host anchors, orphan refs, duplicates, and station coverage"
          : "Relay network station coverage passed",
      };
    }
    default:
      return {
        id: file.id,
        repoPath: file.repoPath,
        domain: "unsupported",
        supported: false,
        readinessScore: 100,
        grade: "A",
        readyForRelease: true,
        errorCount: 0,
        warningCount: 0,
        autoFixableCount: 0,
        nextAction: "Checked via server dry-run & schema validator",
      };
  }
}

function healSingleWorkspaceFile(
  file: WorkspaceQualityFileInput,
  domain: WorkspaceQualityDomain,
  catalog: CatalogData | null,
  guns: GunCatalog,
  hullUnits: ReadonlyArray<UnitCatalogEntry>,
  doctrineSources: DoctrineSources,
): { doc: JsonValue; healed: boolean; actionsCount: number } {
  const goods = catalog?.goods ?? [];
  const units = catalog?.units ?? [];
  const ports = catalog?.ports ?? [];

  switch (domain) {
    case "station": {
      const r = healStationReleaseGateFull(file.currentDoc, catalog);
      return { doc: r.doc, healed: r.healed, actionsCount: r.totalActions };
    }
    case "unit": {
      const r = healUnitReleaseGateFull(file.currentDoc);
      return { doc: r.doc, healed: r.healed, actionsCount: r.totalActions };
    }
    case "quest": {
      const r = healQuestPackIntegrity(file.currentDoc, catalog, file.id);
      return { doc: r.doc, healed: r.healed && r.totalFixes > 0, actionsCount: r.totalFixes };
    }
    case "look": {
      const r = healLookVisualQuality(file.currentDoc, catalog?.models ?? []);
      return { doc: r.doc, healed: r.changed && r.totalFixes > 0, actionsCount: r.totalFixes };
    }
    case "space_fit": {
      const r = healSpaceFitPack(file.currentDoc, units, guns);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "governed_hardware": {
      const r = healGovernedHardwarePack(file.currentDoc, goods);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "resource_table": {
      const r = healResourceTable(file.currentDoc, goods);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "mining_tool": {
      const r = healMiningTool(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "raiders_table":
    case "proving_scenarios":
    case "picket_cast": {
      const r = healEncounterSuite(file.currentDoc, domain, catalog, doctrineSources);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "mind_envelope":
    case "mind_manifest": {
      const r = healMindSuite(file.currentDoc, domain);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "corridor": {
      const r = healCorridorNetworkServices(file.currentDoc);
      const actions =
        r.returnRoutesAdded +
        r.essentialSuppliesAdded +
        r.hubsRecapitalized +
        r.asymmetricFixed;
      return { doc: r.doc, healed: r.healed && actions > 0, actionsCount: actions };
    }
    case "goods": {
      const r = healGoodsCatalogFull(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "industry": {
      const r = healIndustryPackFull(file.currentDoc, goods);
      return { doc: r.doc, healed: r.changed && r.totalFixes > 0, actionsCount: r.totalFixes };
    }
    case "hull_layup": {
      const r = healHullLayupFleetPack(file.currentDoc, hullUnits, goods);
      return { doc: r.doc, healed: r.changed && r.totalFixes > 0, actionsCount: r.totalFixes };
    }
    case "charter": {
      const r = healCharterPackFull(file.currentDoc, ports);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "relay_service": {
      const r = healRelayConductSuite(file.currentDoc, "relay_service", catalog);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "proving_conduct": {
      const r = healRelayConductSuite(file.currentDoc, "proving_conduct", catalog);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "arena": {
      const r = healArenaFull(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "outer_bodies": {
      const r = healOuterBodiesPack(file.currentDoc);
      return { doc: r.doc, healed: r.totalChanges > 0, actionsCount: r.totalChanges };
    }
    case "ground_weapon": {
      const r = healGroundWeaponPack(file.currentDoc, [], guns);
      return { doc: r.doc, healed: r.changed && r.totalFixes > 0, actionsCount: r.totalFixes };
    }
    case "space_mount": {
      const r = healSpaceMountPack(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "sensor_ew": {
      const r = healSensorEwPack(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "ballistics_power": {
      const r = healBallisticsPowerPack(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "workshop_tariff": {
      const r = healWorkshopTariffCompliance(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalFixes > 0, actionsCount: r.totalFixes };
    }
    case "cab_templates": {
      const r = healCabTemplatesFull(file.currentDoc, units);
      return { doc: r.doc, healed: r.changed && r.totalFixes > 0, actionsCount: r.totalFixes };
    }
    case "cast": {
      const r = healCastPackFull(file.currentDoc, catalog);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "region": {
      const r = healRegionBiomePack(file.currentDoc);
      return { doc: r.doc, healed: r.changed && r.totalActions > 0, actionsCount: r.totalActions };
    }
    case "relay_network": {
      const r = healRelayNetworkPack(file.currentDoc, catalog?.stations ?? []);
      return {
        doc: r.doc,
        healed: r.result.healed && r.result.totalFixes > 0,
        actionsCount: r.result.totalFixes,
      };
    }
    default:
      return { doc: file.currentDoc, healed: false, actionsCount: 0 };
  }
}

function buildRollupMarkdown(
  overallGrade: WorkspaceQualityGrade,
  overallScore: number,
  readyForRelease: boolean,
  auditedFiles: number,
  passingFiles: number,
  blockedFiles: number,
  totalErrors: number,
  totalWarnings: number,
  rows: readonly WorkspaceFileQualityRow[],
): string {
  const lines: string[] = [
    `## Workspace Content Quality Rollup`,
    `- **Overall Grade**: ${overallGrade} (${overallScore}% — ${readyForRelease ? "Ready for PR" : "Blocked"})`,
    `- **Audited Packs**: ${auditedFiles} (${passingFiles} passing, ${blockedFiles} blocked · ${totalErrors} err, ${totalWarnings} warn)`,
  ];
  if (rows.length > 0) {
    lines.push("", "| Pack | Domain | Grade | Score | Status | Issues |");
    lines.push("| --- | --- | --- | --- | --- | --- |");
    for (const r of rows) {
      const status = !r.supported
        ? "Generic"
        : r.readyForRelease
          ? "Ready"
          : "Blocked";
      lines.push(
        `| \`${r.id}\` | ${r.domain} | ${r.grade} | ${r.readinessScore}% | ${status} | ${r.errorCount}e/${r.warningCount}w |`,
      );
    }
  }
  return lines.join("\n");
}

/**
 * Evaluate every staged workspace file across all 16 Content Studio quality
 * domains and aggregate a single release-gate scorecard. `otherStagedDocs` are the
 * staged packs beside `stagedFiles`: a reference may lead to them, but they get no score.
 */
export function analyzeWorkspaceQualityRollup(
  stagedFiles: ReadonlyArray<WorkspaceQualityFileInput>,
  catalog: CatalogData | null = null,
  otherStagedDocs: ReadonlyArray<JsonValue> = [],
): WorkspaceQualityRollupReport {
  const sortedInputs = [...stagedFiles].sort((a, b) => cmpOrdinal(a.id, b.id));
  const doctrineSources = doctrineSourcesOf([...otherStagedDocs, ...sortedInputs.map((f) => f.currentDoc)]);
  const guns = studioGunCatalog(catalog, [...otherStagedDocs, ...sortedInputs.map((f) => f.currentDoc)]);
  const hullUnits = hullUnitsFor(catalog, sortedInputs, otherStagedDocs);
  const rows: WorkspaceFileQualityRow[] = sortedInputs.map((f) =>
    evaluateSingleWorkspaceFile(f, catalog, guns, hullUnits, doctrineSources),
  );

  let auditedFiles = 0;
  let unsupportedFiles = 0;
  let passingFiles = 0;
  let blockedFiles = 0;
  let healableFiles = 0;
  let totalErrors = 0;
  let totalWarnings = 0;
  let totalAutoFixable = 0;
  let sumScore = 0;
  let lowestScore = 100;

  for (const r of rows) {
    if (!r.supported) {
      unsupportedFiles++;
      continue;
    }
    auditedFiles++;
    sumScore += r.readinessScore;
    if (r.readinessScore < lowestScore) lowestScore = r.readinessScore;
    if (r.readyForRelease) passingFiles++;
    else blockedFiles++;
    if (r.autoFixableCount > 0) healableFiles++;
    totalErrors += r.errorCount;
    totalWarnings += r.warningCount;
    totalAutoFixable += r.autoFixableCount;
  }

  // Deterministic triage ordering: supported blocked first, then lowest score, then highest errors, then ordinal id
  rows.sort((a, b) => {
    if (a.supported !== b.supported) return a.supported ? -1 : 1;
    if (a.readyForRelease !== b.readyForRelease) return a.readyForRelease ? 1 : -1;
    if (a.readinessScore !== b.readinessScore) return a.readinessScore - b.readinessScore;
    if (a.errorCount !== b.errorCount) return b.errorCount - a.errorCount;
    return cmpOrdinal(a.id, b.id);
  });

  const averageScore =
    auditedFiles > 0 ? roundAwayFromZero(sumScore / auditedFiles) : 100;
  const effectiveLowest = auditedFiles > 0 ? lowestScore : 100;
  let overallScore =
    auditedFiles > 0
      ? Math.floor((averageScore * 70 + effectiveLowest * 30 + 50) / 100)
      : 100;
  if ((blockedFiles > 0 || totalErrors > 0) && overallScore > 89) {
    overallScore = 89;
  }
  const overallGrade = gradeForScore(overallScore);
  const readyForRelease = blockedFiles === 0 && totalErrors === 0;
  const worstFileId = auditedFiles > 0 ? (rows[0]?.id ?? "") : "";

  const markdownSummary = buildRollupMarkdown(
    overallGrade,
    overallScore,
    readyForRelease,
    auditedFiles,
    passingFiles,
    blockedFiles,
    totalErrors,
    totalWarnings,
    rows,
  );

  return {
    totalFiles: stagedFiles.length,
    auditedFiles,
    unsupportedFiles,
    passingFiles,
    blockedFiles,
    healableFiles,
    totalErrors,
    totalWarnings,
    totalAutoFixable,
    lowestScore: effectiveLowest,
    averageScore,
    overallScore,
    overallGrade,
    readyForRelease,
    worstFileId,
    rows,
    markdownSummary,
  };
}

/**
 * 1-click deterministic, idempotent multi-pack workspace healer: dispatches
 * every healable staged document to its domain's full healer and returns the
 * batch document updates plus before/after rollup scorecards. `otherStagedDocs` are the
 * staged packs beside `stagedFiles`: a reference may lead to them, but they are not healed.
 */
export function healWorkspaceStagedPacks(
  stagedFiles: ReadonlyArray<WorkspaceQualityFileInput>,
  catalog: CatalogData | null = null,
  otherStagedDocs: ReadonlyArray<JsonValue> = [],
): WorkspaceBatchHealResult {
  const reportBefore = analyzeWorkspaceQualityRollup(stagedFiles, catalog, otherStagedDocs);
  const beforeRowById = new Map(reportBefore.rows.map((r) => [r.id, r]));

  const sortedInputs = [...stagedFiles].sort((a, b) => cmpOrdinal(a.id, b.id));
  const doctrineSources = doctrineSourcesOf([...otherStagedDocs, ...sortedInputs.map((f) => f.currentDoc)]);
  const guns = studioGunCatalog(catalog, [...otherStagedDocs, ...sortedInputs.map((f) => f.currentDoc)]);
  const hullUnits = hullUnitsFor(catalog, sortedInputs, otherStagedDocs);
  const nextInputs: WorkspaceQualityFileInput[] = [];
  const healedFiles: WorkspaceBatchHealFileSummary[] = [];
  let totalActions = 0;

  for (const f of sortedInputs) {
    const beforeRow = beforeRowById.get(f.id);
    if (!beforeRow || !beforeRow.supported || (beforeRow.autoFixableCount === 0 && beforeRow.readyForRelease)) {
      nextInputs.push(f);
      continue;
    }

    const res = healSingleWorkspaceFile(f, beforeRow.domain, catalog, guns, hullUnits, doctrineSources);
    if (res.healed && res.actionsCount > 0) {
      const nextFile: WorkspaceQualityFileInput = { ...f, currentDoc: res.doc };
      const afterRow = evaluateSingleWorkspaceFile(nextFile, catalog, guns, hullUnits, doctrineSources);
      healedFiles.push({
        id: f.id,
        repoPath: f.repoPath,
        domain: beforeRow.domain,
        actionsCount: res.actionsCount,
        scoreBefore: beforeRow.readinessScore,
        scoreAfter: afterRow.readinessScore,
        gradeBefore: beforeRow.grade,
        gradeAfter: afterRow.grade,
        nextDoc: res.doc,
      });
      totalActions += res.actionsCount;
      nextInputs.push(nextFile);
    } else {
      nextInputs.push(f);
    }
  }

  const reportAfter =
    healedFiles.length > 0
      ? analyzeWorkspaceQualityRollup(nextInputs, catalog, otherStagedDocs)
      : reportBefore;

  if (healedFiles.length === 0) {
    return {
      healed: false,
      healedFilesCount: 0,
      totalActions: 0,
      scoreBefore: reportBefore.overallScore,
      scoreAfter: reportBefore.overallScore,
      gradeBefore: reportBefore.overallGrade,
      gradeAfter: reportBefore.overallGrade,
      healedFiles: [],
      reportBefore,
      reportAfter,
      summary: `All ${reportBefore.auditedFiles} audited workspace pack(s) already pass automated checks (Grade ${reportBefore.overallGrade} ${reportBefore.overallScore}%).`,
    };
  }

  return {
    healed: true,
    healedFilesCount: healedFiles.length,
    totalActions,
    scoreBefore: reportBefore.overallScore,
    scoreAfter: reportAfter.overallScore,
    gradeBefore: reportBefore.overallGrade,
    gradeAfter: reportAfter.overallGrade,
    healedFiles,
    reportBefore,
    reportAfter,
    summary: `Healed ${healedFiles.length} workspace pack(s) (${totalActions} total action(s)) — Workspace Grade ${reportBefore.overallGrade} (${reportBefore.overallScore}%) -> Grade ${reportAfter.overallGrade} (${reportAfter.overallScore}%).`,
  };
}

// ---------------------------------------------------------------------------
// Baseline-vs-Staged Quality Delta Diff & Unified 1-Click PR Release Pipeline
// (Content Studio PR 222 — Engine #104)
// ---------------------------------------------------------------------------

export type WorkspaceQualityTrend =
  | "regressed"
  | "new"
  | "improved"
  | "unchanged"
  | "generic";

export interface WorkspaceFileQualityDeltaRow {
  id: string;
  repoPath: string;
  domain: WorkspaceQualityDomain;
  supported: boolean;
  hasBaseline: boolean;
  baselineScore: number;
  currentScore: number;
  scoreDelta: number;
  baselineGrade: WorkspaceQualityGrade;
  currentGrade: WorkspaceQualityGrade;
  baselineErrors: number;
  currentErrors: number;
  errorDelta: number;
  baselineWarnings: number;
  currentWarnings: number;
  warningDelta: number;
  baselineReady: boolean;
  currentReady: boolean;
  trend: WorkspaceQualityTrend;
}

export interface WorkspaceQualityDeltaReport {
  totalFiles: number;
  comparedFiles: number;
  newFiles: number;
  improvedCount: number;
  regressedCount: number;
  unchangedCount: number;
  netScoreDelta: number;
  netErrorDelta: number;
  netWarningDelta: number;
  hasRegressions: boolean;
  regressedFileIds: string[];
  rows: WorkspaceFileQualityDeltaRow[];
  markdownTable: string;
}

export interface WorkspaceReleasePipelineResult {
  changed: boolean;
  qualityActionsCount: number;
  prepActionsCount: number;
  totalActions: number;
  files: StagedWorkspaceFile[];
  updatedDocs: Array<{ id: string; nextDoc: JsonValue }>;
  healedFileIds: string[];
  prunedIds: string[];
  snapshotsEnabledIds: string[];
  bumpedVersionCount: number;
  pinsSyncedCount: number;
  qualityScoreBefore: number;
  qualityScoreAfter: number;
  qualityGradeBefore: WorkspaceQualityGrade;
  qualityGradeAfter: WorkspaceQualityGrade;
  prepScoreBefore: number;
  prepScoreAfter: number;
  regressionsBefore: number;
  regressionsAfter: number;
  readyForPr: boolean;
  suggestedTitle: string;
  suggestedBranchSlug: string;
  qualityMarkdown: string;
  composedPrBody: string;
  rollupBefore: WorkspaceQualityRollupReport;
  rollupAfter: WorkspaceQualityRollupReport;
  deltaBefore: WorkspaceQualityDeltaReport;
  deltaAfter: WorkspaceQualityDeltaReport;
  prepBefore: WorkspaceReleasePrepReport;
  prepAfter: WorkspaceReleasePrepReport;
  impactAfter: PrReleaseImpactReport;
  summary: string;
}

function trendSortRank(trend: WorkspaceQualityTrend): number {
  switch (trend) {
    case "regressed":
      return 0;
    case "new":
      return 1;
    case "improved":
      return 2;
    case "unchanged":
      return 3;
    case "generic":
      return 4;
  }
}

function formatSignedInt(n: number): string {
  return n > 0 ? `+${n}` : `${n}`;
}

function trendLabel(trend: WorkspaceQualityTrend): string {
  switch (trend) {
    case "regressed":
      return "Regressed";
    case "new":
      return "New";
    case "improved":
      return "Improved";
    case "unchanged":
      return "Unchanged";
    case "generic":
      return "Generic";
  }
}

function buildQualityDeltaMarkdownTable(rows: readonly WorkspaceFileQualityDeltaRow[]): string {
  if (rows.length === 0) return "";
  const lines: string[] = [
    "| Pack | Domain | Baseline -> Staged | Delta | Issues | Trend |",
    "| --- | --- | --- | --- | --- | --- |",
  ];
  for (const r of rows) {
    if (!r.supported) {
      lines.push(`| \`${r.id}\` | ${r.domain} | Generic | 0 | 0e/0w | Generic |`);
    } else if (!r.hasBaseline) {
      lines.push(
        `| \`${r.id}\` | ${r.domain} | New -> ${r.currentGrade} (${r.currentScore}%) | ${formatSignedInt(r.scoreDelta)} | ${r.currentErrors}e/${r.currentWarnings}w | New |`,
      );
    } else {
      lines.push(
        `| \`${r.id}\` | ${r.domain} | ${r.baselineGrade} (${r.baselineScore}%) -> ${r.currentGrade} (${r.currentScore}%) | ${formatSignedInt(r.scoreDelta)} | ${r.currentErrors}e/${r.currentWarnings}w | ${trendLabel(r.trend)} |`,
      );
    }
  }
  return lines.join("\n");
}

/**
 * Compare baseline vs. staged quality across all 30 Content Studio domains to surface
 * net quality improvements, newly introduced regressions, and reviewer-ready delta tables.
 */
export function analyzeWorkspaceQualityDelta(
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "baselineDoc" | "currentDoc">>,
  catalog: CatalogData | null = null,
): WorkspaceQualityDeltaReport {
  const sorted = [...stagedFiles].sort((a, b) => cmpOrdinal(a.id, b.id));
  const guns = studioGunCatalog(catalog, sorted.map((f) => f.currentDoc));
  const baselineGuns = studioGunCatalog(catalog, sorted.map((f) => f.baselineDoc));
  const hullUnits = hullUnitsFor(catalog, sorted);
  const baselineHullUnits = hullUnitsFor(
    catalog,
    sorted.map((f) => ({ id: f.id, repoPath: f.repoPath, currentDoc: f.baselineDoc })),
  );
  const rows: WorkspaceFileQualityDeltaRow[] = [];
  const currentSources = doctrineSourcesOf(sorted.map((f) => f.currentDoc));
  const baselineSources = doctrineSourcesOf(sorted.map((f) => f.baselineDoc));

  let comparedFiles = 0;
  let newFiles = 0;
  let improvedCount = 0;
  let regressedCount = 0;
  let unchangedCount = 0;
  let netScoreDelta = 0;
  let netErrorDelta = 0;
  let netWarningDelta = 0;
  const regressedFileIds: string[] = [];

  for (const f of sorted) {
    const cur = evaluateSingleWorkspaceFile(
      { id: f.id, repoPath: f.repoPath, currentDoc: f.currentDoc },
      catalog,
      guns,
      hullUnits,
      currentSources,
    );
    if (!cur.supported) {
      rows.push({
        id: f.id,
        repoPath: f.repoPath,
        domain: cur.domain,
        supported: false,
        hasBaseline: f.baselineDoc !== null,
        baselineScore: 100,
        currentScore: 100,
        scoreDelta: 0,
        baselineGrade: "A",
        currentGrade: "A",
        baselineErrors: 0,
        currentErrors: 0,
        errorDelta: 0,
        baselineWarnings: 0,
        currentWarnings: 0,
        warningDelta: 0,
        baselineReady: true,
        currentReady: true,
        trend: "generic",
      });
      continue;
    }

    if (f.baselineDoc === null) {
      newFiles += 1;
      rows.push({
        id: f.id,
        repoPath: f.repoPath,
        domain: cur.domain,
        supported: true,
        hasBaseline: false,
        baselineScore: 0,
        currentScore: cur.readinessScore,
        scoreDelta: cur.readinessScore,
        baselineGrade: "F",
        currentGrade: cur.grade,
        baselineErrors: 0,
        currentErrors: cur.errorCount,
        errorDelta: cur.errorCount,
        baselineWarnings: 0,
        currentWarnings: cur.warningCount,
        warningDelta: cur.warningCount,
        baselineReady: false,
        currentReady: cur.readyForRelease,
        trend: "new",
      });
      continue;
    }

    comparedFiles += 1;
    const base = evaluateSingleWorkspaceFile(
      { id: f.id, repoPath: f.repoPath, currentDoc: f.baselineDoc },
      catalog,
      baselineGuns,
      baselineHullUnits,
      baselineSources,
    );
    const scoreDelta = cur.readinessScore - base.readinessScore;
    const errorDelta = cur.errorCount - base.errorCount;
    const warningDelta = cur.warningCount - base.warningCount;
    const regressed =
      scoreDelta < 0 ||
      errorDelta > 0 ||
      (base.readyForRelease && !cur.readyForRelease);
    const improved =
      !regressed &&
      (scoreDelta > 0 ||
        errorDelta < 0 ||
        warningDelta < 0 ||
        (!base.readyForRelease && cur.readyForRelease));
    const trend: WorkspaceQualityTrend = regressed
      ? "regressed"
      : improved
        ? "improved"
        : "unchanged";

    if (trend === "regressed") {
      regressedCount += 1;
      regressedFileIds.push(f.id);
    } else if (trend === "improved") {
      improvedCount += 1;
    } else {
      unchangedCount += 1;
    }

    netScoreDelta += scoreDelta;
    netErrorDelta += errorDelta;
    netWarningDelta += warningDelta;

    rows.push({
      id: f.id,
      repoPath: f.repoPath,
      domain: cur.domain,
      supported: true,
      hasBaseline: true,
      baselineScore: base.readinessScore,
      currentScore: cur.readinessScore,
      scoreDelta,
      baselineGrade: base.grade,
      currentGrade: cur.grade,
      baselineErrors: base.errorCount,
      currentErrors: cur.errorCount,
      errorDelta,
      baselineWarnings: base.warningCount,
      currentWarnings: cur.warningCount,
      warningDelta,
      baselineReady: base.readyForRelease,
      currentReady: cur.readyForRelease,
      trend,
    });
  }

  regressedFileIds.sort(cmpOrdinal);
  rows.sort(
    (a, b) =>
      trendSortRank(a.trend) - trendSortRank(b.trend) ||
      a.scoreDelta - b.scoreDelta ||
      cmpOrdinal(a.id, b.id),
  );

  return {
    totalFiles: stagedFiles.length,
    comparedFiles,
    newFiles,
    improvedCount,
    regressedCount,
    unchangedCount,
    netScoreDelta,
    netErrorDelta,
    netWarningDelta,
    hasRegressions: regressedCount > 0,
    regressedFileIds,
    rows,
    markdownTable: buildQualityDeltaMarkdownTable(rows),
  };
}

/**
 * Format the reviewer-ready 30-domain Quality Gate & Baseline-vs-Staged Delta section
 * embedded inside GitHub Pull Request descriptions composed from Content Studio.
 */
export function buildPrQualitySectionMarkdown(
  rollup: WorkspaceQualityRollupReport,
  delta: WorkspaceQualityDeltaReport | null = null,
): string {
  const lines: string[] = [
    "### Content Studio Quality Gate (30 Domains)",
    "",
    `- **Overall Grade:** ${rollup.overallGrade} (${rollup.overallScore}% — ${rollup.readyForRelease ? "Ready for PR" : "Blocked"})`,
    `- **Audited Packs:** ${rollup.auditedFiles} (${rollup.passingFiles} passing, ${rollup.blockedFiles} blocked · ${rollup.totalErrors} err, ${rollup.totalWarnings} warn)`,
  ];
  if (delta && (delta.comparedFiles > 0 || delta.newFiles > 0)) {
    lines.push(
      `- **Quality Delta vs. Baseline:** ${delta.improvedCount} improved, ${delta.regressedCount} regressed, ${delta.newFiles} new (net score ${formatSignedInt(delta.netScoreDelta)}, net errors ${formatSignedInt(delta.netErrorDelta)})`,
    );
  }
  if (delta && delta.markdownTable) {
    lines.push("", delta.markdownTable);
  } else if (rollup.rows.length > 0) {
    lines.push("", "| Pack | Domain | Grade | Score | Status | Issues |");
    lines.push("| --- | --- | --- | --- | --- | --- |");
    for (const r of rollup.rows) {
      const status = !r.supported ? "Generic" : r.readyForRelease ? "Ready" : "Blocked";
      lines.push(
        `| \`${r.id}\` | ${r.domain} | ${r.grade} | ${r.readinessScore}% | ${status} | ${r.errorCount}e/${r.warningCount}w |`,
      );
    }
  }
  return lines.join("\n");
}

/**
 * Unified 1-click idempotent Workspace PR Release Pipeline:
 * 1) Heals content quality across all 30 Content Studio domains
 * 2) Prunes unchanged noise files, auto-bumps edited latched packs (+1), enables `-vN` snapshots,
 *    and cascades `manifest.requires` version pins
 * 3) Computes final quality rollup, baseline-vs-staged quality delta, PR release impact,
 *    suggested title/branch metadata, and a reviewer-ready PR body with embedded quality scorecard
 */
export function runWorkspaceReleasePipeline(
  stagedFiles: ReadonlyArray<StagedWorkspaceFile>,
  catalog: CatalogData | null = null,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
  codeBoundIds: ReadonlyArray<string> = [],
  preflight: PreflightContentPrResponse | null = null,
): WorkspaceReleasePipelineResult {
  const rollupBefore = analyzeWorkspaceQualityRollup(stagedFiles, catalog);
  const deltaBefore = analyzeWorkspaceQualityDelta(stagedFiles, catalog);
  const prepBefore = analyzeWorkspaceReleasePrep(stagedFiles, catalogPacks);

  // Stage 1: 30-domain content quality heal
  const healResult = healWorkspaceStagedPacks(stagedFiles, catalog);
  const healedDocById = new Map<string, JsonValue>(
    healResult.healedFiles.map((f) => [f.id, f.nextDoc]),
  );
  const healedFileIds = healResult.healedFiles.map((f) => f.id).sort(cmpOrdinal);

  const afterHealFiles: StagedWorkspaceFile[] = stagedFiles.map((f) => {
    const healedDoc = healedDocById.get(f.id);
    if (!healedDoc) return { ...f };
    return {
      ...f,
      currentDoc: healedDoc,
      checked: false,
      digest: null,
    };
  });

  // Stage 2: Source-tree PR release prep (prune unchanged, bump latched, enable snapshots, cascade requires)
  const prepResult = prepareWorkspaceForPr(afterHealFiles, catalogPacks);
  const finalFiles = prepResult.files;

  const mutatedIds = new Set<string>(healedFileIds);
  for (const u of prepResult.updatedDocs) {
    mutatedIds.add(u.id);
  }
  const finalById = new Map(finalFiles.map((f) => [f.id, f]));
  const updatedDocs: Array<{ id: string; nextDoc: JsonValue }> = [];
  for (const id of Array.from(mutatedIds).sort(cmpOrdinal)) {
    const surviving = finalById.get(id);
    if (surviving) {
      updatedDocs.push({ id, nextDoc: surviving.currentDoc });
    }
  }

  // Stage 3: Final verification & structured PR composition
  const rollupAfter = analyzeWorkspaceQualityRollup(finalFiles, catalog);
  const deltaAfter = analyzeWorkspaceQualityDelta(finalFiles, catalog);
  const prepAfter = analyzeWorkspaceReleasePrep(finalFiles, catalogPacks);
  const impactAfter = analyzePrReleaseImpact(finalFiles, catalogPacks, codeBoundIds, preflight);
  const suggested = suggestPrMetadata(finalFiles);
  const qualityMarkdown = buildPrQualitySectionMarkdown(rollupAfter, deltaAfter);
  const composedPrBody = composeStructuredPrBody(
    finalFiles,
    impactAfter.readiness,
    impactAfter,
    qualityMarkdown,
  );

  const qualityActionsCount = healResult.totalActions;
  const prepActionsCount = prepResult.totalActions;
  const totalActions = qualityActionsCount + prepActionsCount;
  const changed = totalActions > 0;
  const readyForPr =
    finalFiles.length > 0 &&
    rollupAfter.readyForRelease &&
    !prepAfter.needsAutoPrep &&
    !deltaAfter.hasRegressions;

  const summary = changed
    ? `Release pipeline completed (${totalActions} action(s): ${qualityActionsCount} quality, ${prepActionsCount} PR prep) — Quality ${rollupBefore.overallGrade} (${rollupBefore.overallScore}%) -> ${rollupAfter.overallGrade} (${rollupAfter.overallScore}%), Prep ${prepBefore.prepScore}% -> ${prepAfter.prepScore}%.`
    : `Workspace is already healed and PR-prepared (Quality ${rollupAfter.overallGrade} ${rollupAfter.overallScore}%, Prep ${prepAfter.prepScore}%).`;

  return {
    changed,
    qualityActionsCount,
    prepActionsCount,
    totalActions,
    files: finalFiles,
    updatedDocs,
    healedFileIds,
    prunedIds: [...prepResult.prunedIds],
    snapshotsEnabledIds: [...prepResult.snapshotsEnabledIds],
    bumpedVersionCount: prepResult.bumpedVersions.length,
    pinsSyncedCount: prepResult.pinsSyncedCount,
    qualityScoreBefore: rollupBefore.overallScore,
    qualityScoreAfter: rollupAfter.overallScore,
    qualityGradeBefore: rollupBefore.overallGrade,
    qualityGradeAfter: rollupAfter.overallGrade,
    prepScoreBefore: prepBefore.prepScore,
    prepScoreAfter: prepAfter.prepScore,
    regressionsBefore: deltaBefore.regressedCount,
    regressionsAfter: deltaAfter.regressedCount,
    readyForPr,
    suggestedTitle: suggested.title,
    suggestedBranchSlug: suggested.branchSlug,
    qualityMarkdown,
    composedPrBody,
    rollupBefore,
    rollupAfter,
    deltaBefore,
    deltaAfter,
    prepBefore,
    prepAfter,
    impactAfter,
    summary,
  };
}

// ---------------------------------------------------------------------------
// Unified 15-Domain Cross-Pack Executive Catalog Matrix, Release Dossier &
// Prioritized Cross-Domain Remediation Plan (Engines #160 / #161 — PR 278/279)
// ---------------------------------------------------------------------------

export const EXECUTIVE_MATRIX_TOTAL_DOMAINS = 15;

export type ExecutiveMatrixDomainId =
  | "ground_weapons"
  | "sensor_ew"
  | "unit_fleet"
  | "space_ordnance"
  | "economy_supply"
  | "stations_casts"
  | "ground_support"
  | "relay_hardware"
  | "charter_corridor"
  | "field_ops"
  | "quest_campaign"
  | "region_atlas"
  | "mind_doctrines"
  | "encounters_proving"
  | "arena_playlist";

export type ExecutiveDomainStatus = "ready" | "warn" | "blocked";

export type ExecutiveReleaseVerdict =
  | "NO_MATRIX_DOMAINS"
  | "BLOCKED"
  | "CONDITIONAL"
  | "RELEASE_READY";

export type ExecutiveRemediationPriority = "critical" | "high" | "medium";

export interface ExecutiveDomainScoreRow {
  domainId: ExecutiveMatrixDomainId;
  label: string;
  packCount: number;
  score: number;
  grade: WorkspaceQualityGrade;
  errorCount: number;
  warningCount: number;
  status: ExecutiveDomainStatus;
  summary: string;
}

export interface ExecutiveBlockerRow {
  domainId: ExecutiveMatrixDomainId;
  domainLabel: string;
  severity: "error" | "warning";
  code: string;
  targetId: string;
  message: string;
}

export interface ExecutiveRemediationAction {
  priority: ExecutiveRemediationPriority;
  domainId: ExecutiveMatrixDomainId;
  domainLabel: string;
  targetId: string;
  code: string;
  autoHealable: boolean;
  recommendedStep: string;
}

export interface WorkspaceCatalogExecutiveMatrixReport {
  totalSupportedDomains: number;
  totalStagedFiles: number;
  evaluatedDomainCount: number;
  passingDomainCount: number;
  warningDomainCount: number;
  blockedDomainCount: number;
  totalErrors: number;
  totalWarnings: number;
  averageDomainScore: number;
  lowestDomainScore: number;
  executiveScore: number;
  grade: WorkspaceQualityGrade;
  verdict: ExecutiveReleaseVerdict;
  domains: ExecutiveDomainScoreRow[];
  topBlockers: ExecutiveBlockerRow[];
  remediationPlan: ExecutiveRemediationAction[];
  autoHealableActionCount: number;
  manualActionCount: number;
  summary: string;
  markdownDossier: string;
}

function isArenaPackDocForMatrix(doc: JsonValue | null | undefined): boolean {
  if (!isObj(doc) || !isObj(doc.entries)) return false;
  for (const val of Object.values(doc.entries)) {
    if (isObj(val) && val.kind === "arena" && isObj(val.def)) return true;
  }
  return false;
}

function classifyMindFileRoleForMatrix(
  doc: JsonValue,
  repoPath: string,
): "manifest" | "envelope" | "script" | null {
  const pathLower = (repoPath ?? "").trim().toLowerCase().replace(/\\/g, "/");
  if (pathLower.endsWith(".rhai") || (isObj(doc) && doc.kind === "mind_script")) {
    return "script";
  }
  const dom = detectWorkspacePackDomain(doc, repoPath);
  if (dom === "mind_envelope") return "envelope";
  if (dom === "mind_manifest") return "manifest";
  return null;
}

function normalizeMindBundleStemForMatrix(raw: string): string {
  const norm = (raw ?? "").trim().replace(/\\/g, "/");
  const lastSlash = norm.lastIndexOf("/");
  let base = lastSlash >= 0 ? norm.slice(lastSlash + 1) : norm;
  const lower = base.toLowerCase();
  if (lower.endsWith(".manifest.json")) base = base.slice(0, base.length - ".manifest.json".length);
  else if (lower.endsWith(".envelope.json")) base = base.slice(0, base.length - ".envelope.json".length);
  else if (lower.endsWith(".rhai")) base = base.slice(0, base.length - ".rhai".length);
  else if (lower.endsWith(".json")) base = base.slice(0, base.length - ".json".length);
  return base.trim() || "doctrine";
}

function isExecutiveFindingAutoHealable(code: string): boolean {
  const c = (code ?? "").trim();
  if (!c) return false;
  if (c.endsWith("_NOT_READY")) return true;
  return (
    c === "ABI_DRIFT" ||
    c === "MIND_ABI_DRIFT" ||
    c === "THEME_VIOLATION" ||
    c === "PROSE_THEME_VIOLATION" ||
    c === "MISSING_FALLBACK"
  );
}

function buildRecommendedRemediationStep(
  domainLabel: string,
  code: string,
  targetId: string,
  autoHealable: boolean,
  message: string,
): string {
  if (autoHealable) {
    return `Run 1-click Workspace Heal on '${targetId}' (${domainLabel}) to auto-repair ${code}.`;
  }
  if (code.startsWith("DUPLICATE_")) {
    return `Deduplicate conflicting ID '${targetId}' across staged ${domainLabel} packs (${code}).`;
  }
  if (
    code.startsWith("MISSING_") ||
    code.startsWith("UNCOVERED_") ||
    code.startsWith("NARROW_")
  ) {
    return `Author or stage missing ${domainLabel} coverage for '${targetId}' (${code}).`;
  }
  return `Resolve cross-pack ${domainLabel} finding ${code} on '${targetId}': ${message}`;
}

function executiveStatusFor(
  score: number,
  errorCount: number,
  warningCount: number,
): ExecutiveDomainStatus {
  if (errorCount > 0 || score < 60) return "blocked";
  if (warningCount > 0 || score < 85) return "warn";
  return "ready";
}

function executiveStatusRank(status: ExecutiveDomainStatus): number {
  if (status === "blocked") return 0;
  if (status === "warn") return 1;
  return 2;
}

function executiveStatusLabel(status: ExecutiveDomainStatus): string {
  if (status === "blocked") return "Blocked";
  if (status === "warn") return "Warn";
  return "Ready";
}

function executiveVerdictLabel(verdict: ExecutiveReleaseVerdict): string {
  if (verdict === "RELEASE_READY") return "Release Ready";
  if (verdict === "CONDITIONAL") return "Conditional";
  if (verdict === "BLOCKED") return "Blocked";
  return "No Matrix Domains";
}

function collectEffectiveGoodsForMatrix(
  stagedFiles: ReadonlyArray<WorkspaceQualityFileInput>,
  catalog: CatalogData | null,
): GoodCatalogEntry[] {
  const byId = new Map<string, GoodCatalogEntry>();
  if (catalog?.goods) {
    for (const g of catalog.goods) {
      if (g && g.id) byId.set(g.id, g);
    }
  }
  for (const f of stagedFiles) {
    if (!f || !isGoodsTableDoc(f.currentDoc)) continue;
    const root = f.currentDoc as Record<string, unknown>;
    const goodsArr = Array.isArray(root.goods) ? root.goods : [];
    for (const raw of goodsArr) {
      if (!isObj(raw)) continue;
      const id = typeof raw.id === "string" ? raw.id.trim() : "";
      if (!id) continue;
      const label = typeof raw.label === "string" && raw.label.trim() ? raw.label.trim() : id;
      const family = typeof raw.family === "string" && raw.family.trim() ? raw.family.trim() : null;
      const goodClass = typeof raw.class === "string" ? raw.class.trim() : "";
      const ledgerUnit = typeof raw.ledger_unit === "string" ? raw.ledger_unit.trim() : "";
      const quoteUnit = typeof raw.quote_unit === "string" ? raw.quote_unit.trim() : "";
      const stowage =
        typeof raw.stowage === "string" && raw.stowage.trim() ? raw.stowage.trim() : "stow.bulk";
      const refMajor =
        typeof raw.reference_major === "number" && Number.isFinite(raw.reference_major)
          ? raw.reference_major
          : 0;
      byId.set(id, {
        id,
        label,
        family,
        class: goodClass,
        ledger_unit: ledgerUnit,
        quote_unit: quoteUnit,
        stowage,
        measures: {},
        reference_major: refMajor,
      });
    }
  }
  return Array.from(byId.keys())
    .sort(cmpOrdinal)
    .map((id) => byId.get(id)!);
}

/**
 * Aggregates cross-pack portfolio matrices across all 10 Content Studio multi-pack
 * domains (`ground_weapons`, `sensor_ew`, `unit_fleet`, `space_ordnance`,
 * `economy_supply`, `stations_casts`, `ground_support`, `relay_hardware`,
 * `charter_corridor`, `field_ops`) into a single executive scorecard and Markdown
 * release dossier.
 */
function evaluateExecutiveMatrixInternal(
  stagedFiles: ReadonlyArray<WorkspaceQualityFileInput>,
  catalog: CatalogData | null = null,
): {
  report: WorkspaceCatalogExecutiveMatrixReport;
  codesByDomain: Map<ExecutiveMatrixDomainId, Set<string>>;
} {
  const validFiles = stagedFiles.filter((f) => Boolean(f) && f.currentDoc !== undefined && f.currentDoc !== null);
  const packInputs = validFiles.map((f) => ({ packId: f.id, doc: f.currentDoc }));
  const guns = studioGunCatalog(catalog, validFiles.map((f) => f.currentDoc));

  const effectiveGoods = collectEffectiveGoodsForMatrix(validFiles, catalog);
  const effectiveUnitsById = new Map<string, UnitCatalogEntry>();
  if (catalog?.units) {
    for (const u of catalog.units) {
      if (u && u.unit_id) effectiveUnitsById.set(u.unit_id, u);
    }
  }

  const domains: ExecutiveDomainScoreRow[] = [];
  const allBlockers: ExecutiveBlockerRow[] = [];
  const codesByDomain = new Map<ExecutiveMatrixDomainId, Set<string>>();

  const pushDomain = (
    domainId: ExecutiveMatrixDomainId,
    label: string,
    packCount: number,
    score: number,
    rawGrade: string,
    errorCount: number,
    warningCount: number,
    summary: string,
    findings: ReadonlyArray<{
      severity: string;
      code: string;
      targetId: string;
      message: string;
    }>,
  ): void => {
    const clampedScore = Math.max(0, Math.min(100, score));
    const grade = normalizeGrade(rawGrade, clampedScore);
    const status = executiveStatusFor(clampedScore, errorCount, warningCount);
    domains.push({
      domainId,
      label,
      packCount,
      score: clampedScore,
      grade,
      errorCount,
      warningCount,
      status,
      summary,
    });
    const codeSet = codesByDomain.get(domainId) ?? new Set<string>();
    for (const f of findings) {
      if (f.code) codeSet.add(f.code);
      allBlockers.push({
        domainId,
        domainLabel: label,
        severity: f.severity === "error" ? "error" : "warning",
        code: f.code,
        targetId: f.targetId,
        message: f.message,
      });
    }
    codesByDomain.set(domainId, codeSet);
  };

  // 1. Ground Weapons Arsenal
  if (validFiles.some((f) => isGroundWeaponPackDoc(f.currentDoc))) {
    const rep = auditCatalogWeaponArsenal(packInputs, [], guns);
    pushDomain(
      "ground_weapons",
      "Ground Weapons Arsenal",
      rep.totalPacks,
      rep.arsenalScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 2. Sensor & EW Suite
  if (validFiles.some((f) => isSensorEwPackDoc(f.currentDoc))) {
    const rep = auditCatalogSensorEwSuite(packInputs);
    pushDomain(
      "sensor_ew",
      "Sensor & EW Suite",
      rep.totalPacks,
      rep.suiteScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 3. Unit Fleet Matrix
  if (validFiles.some((f) => isUnitPackDoc(f.currentDoc))) {
    const rep = auditCatalogUnitFleetMatrix(packInputs, "inner_corridor");
    pushDomain(
      "unit_fleet",
      "Unit Fleet Matrix",
      rep.totalPacks,
      rep.fleetScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
    for (const u of rep.units) {
      if (!u.unitId) continue;
      effectiveUnitsById.set(u.unitId, {
        pack_id: u.packId,
        repo_path: "",
        unit_id: u.unitId,
        label: u.label || u.unitId,
        class: u.unitClass,
        is_ship: u.isShip,
        total_armor: u.totalArmor,
        total_internals: u.totalInternals,
        section_count: 0,
        weapon_count: u.hardpointCount,
        interior_room_count: 0,
        dry_mass_t: 0,
      });
    }
  }

  // 4. Space Ordnance & Fits
  if (validFiles.some((f) => isSpaceFitPackDoc(f.currentDoc) || isSpaceMountPackDoc(f.currentDoc))) {
    const rep = auditCatalogSpaceOrdnanceSuite(packInputs, guns);
    pushDomain(
      "space_ordnance",
      "Space Ordnance & Fits",
      rep.totalPacks,
      rep.suiteScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 5. Economy & Supply Network
  if (validFiles.some((f) => isGoodsTableDoc(f.currentDoc) || isRecipePackDoc(f.currentDoc))) {
    const rep = auditCatalogEconomyNetwork(packInputs, catalog?.goods ?? []);
    pushDomain(
      "economy_supply",
      "Economy & Supply Network",
      rep.totalPacks,
      rep.networkScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 6. Stations & Cast Portfolio
  if (validFiles.some((f) => isStationPackDoc(f.currentDoc) || isCastPackDoc(f.currentDoc))) {
    const rep = auditCatalogStationPortfolioMatrix(packInputs, catalog);
    pushDomain(
      "stations_casts",
      "Stations & Cast Portfolio",
      rep.totalPacks,
      rep.portfolioScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 7. Ground Support & Power Suite
  if (validFiles.some((f) => isBallisticsPowerPackDoc(f.currentDoc))) {
    const rep = auditCatalogBallisticsPowerSuite(packInputs);
    pushDomain(
      "ground_support",
      "Ground Support & Power Suite",
      rep.totalSupportPacks,
      rep.suiteScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 8. Relay & Hardware Ecosystem
  if (validFiles.some((f) => isRelayHardwareEcosystemPackDoc(f.currentDoc))) {
    const rep = auditCatalogRelayHardwareEcosystem(packInputs, effectiveGoods);
    pushDomain(
      "relay_hardware",
      "Relay & Hardware Ecosystem",
      rep.totalEcosystemPacks,
      rep.ecosystemScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 9. Charter & Corridor Portfolio
  if (validFiles.some((f) => isCharterPortfolioPackDoc(f.currentDoc))) {
    const rep = auditCatalogCharterPortfolio(packInputs, catalog?.ports ?? []);
    pushDomain(
      "charter_corridor",
      "Charter & Corridor Portfolio",
      rep.totalCharterPacks,
      rep.portfolioScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 10. Surface Mining & Field-Ops Suite
  if (validFiles.some((f) => isFieldOpsSuitePackDoc(f.currentDoc))) {
    const effectiveUnits = Array.from(effectiveUnitsById.keys())
      .sort(cmpOrdinal)
      .map((id) => effectiveUnitsById.get(id)!);
    const rep = auditCatalogFieldOpsSuite(packInputs, effectiveGoods, effectiveUnits);
    pushDomain(
      "field_ops",
      "Surface Mining & Field-Ops Suite",
      rep.totalFieldOpsPacks,
      rep.suiteScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 11. Quest Campaign & Port Coverage
  const questPacks: QuestCoveragePackInput[] = [];
  for (const f of validFiles) {
    const qs = extractQuestModels(f.currentDoc);
    if (qs.length > 0) {
      questPacks.push({ packId: f.id, quests: qs });
    }
  }
  if (questPacks.length > 0) {
    const rep = auditCatalogQuestCoverage(questPacks, catalog);
    pushDomain(
      "quest_campaign",
      "Quest Campaign & Port Coverage",
      rep.packCount,
      rep.score,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 12. Region & Biome Atlas
  if (validFiles.some((f) => isRegionBiomePackDoc(f.currentDoc))) {
    const rep = auditCatalogRegionAtlas(packInputs);
    pushDomain(
      "region_atlas",
      "Region & Biome Atlas",
      rep.totalPacks,
      rep.atlasScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 13. Mind Doctrines & ABI Fleet
  const mindBundlesByStem = new Map<string, MindDoctrineBundleInput>();
  for (const f of validFiles) {
    const role = classifyMindFileRoleForMatrix(f.currentDoc, f.repoPath);
    if (!role) continue;
    const stem = normalizeMindBundleStemForMatrix(f.repoPath || f.id);
    const existing = mindBundlesByStem.get(stem) ?? { id: stem };
    if (role === "manifest" && !existing.manifestDoc) {
      existing.manifestDoc = f.currentDoc;
    } else if (role === "envelope" && !existing.envelopeDoc) {
      existing.envelopeDoc = f.currentDoc;
    } else if (role === "script" && !existing.scriptSource) {
      const src = isObj(f.currentDoc) && typeof f.currentDoc.source === "string" ? f.currentDoc.source : null;
      if (src !== null) existing.scriptSource = src;
    }
    mindBundlesByStem.set(stem, existing);
  }
  if (mindBundlesByStem.size > 0) {
    const mindBundles = Array.from(mindBundlesByStem.keys())
      .sort(cmpOrdinal)
      .map((stem) => mindBundlesByStem.get(stem)!);
    const rep = auditMindDoctrineFleetMatrix(mindBundles);
    pushDomain(
      "mind_doctrines",
      "Mind Doctrines & ABI Fleet",
      rep.totalDoctrines,
      rep.fleetScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings.map((mf) => ({
        severity: mf.severity,
        code: mf.code,
        targetId: mf.doctrineId,
        message: mf.message,
      })),
    );
  }

  // 14. Encounters & Proving Suite
  if (validFiles.some((f) => detectEncounterSuiteKind(f.currentDoc) !== "unknown")) {
    const rep = auditEncounterCatalogMatrix(
      packInputs,
      catalog,
      doctrineSourcesOf(validFiles.map((f) => f.currentDoc)),
    );
    pushDomain(
      "encounters_proving",
      "Encounters & Proving Suite",
      rep.totalPacks,
      rep.portfolioScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings,
    );
  }

  // 15. Tactical Arena Playlist
  if (validFiles.some((f) => isArenaPackDocForMatrix(f.currentDoc))) {
    const rep = benchmarkArenaSuite(packInputs);
    pushDomain(
      "arena_playlist",
      "Tactical Arena Playlist",
      rep.totalMaps,
      rep.playlistScore,
      rep.grade,
      rep.errorCount,
      rep.warningCount,
      rep.summary,
      rep.findings.map((af) => ({
        severity: af.severity,
        code: af.code,
        targetId: af.arenaId,
        message: af.message,
      })),
    );
  }

  domains.sort(
    (a, b) =>
      executiveStatusRank(a.status) - executiveStatusRank(b.status) ||
      a.score - b.score ||
      b.errorCount - a.errorCount ||
      b.warningCount - a.warningCount ||
      cmpOrdinal(a.domainId, b.domainId),
  );

  allBlockers.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      cmpOrdinal(a.domainId, b.domainId) ||
      cmpOrdinal(a.code, b.code) ||
      cmpOrdinal(a.targetId, b.targetId) ||
      cmpOrdinal(a.message, b.message),
  );
  const topBlockers = allBlockers.slice(0, 12);

  const domainStatusById = new Map<ExecutiveMatrixDomainId, ExecutiveDomainStatus>();
  for (const d of domains) domainStatusById.set(d.domainId, d.status);

  const remediationPlan: ExecutiveRemediationAction[] = [];
  const seenRemediationKeys = new Set<string>();
  let autoHealableActionCount = 0;
  let manualActionCount = 0;
  for (const b of allBlockers) {
    if (remediationPlan.length >= 15) break;
    const dedupKey = `${b.domainId}|${b.targetId}|${b.code}`;
    if (seenRemediationKeys.has(dedupKey)) continue;
    seenRemediationKeys.add(dedupKey);
    const domStatus = domainStatusById.get(b.domainId) ?? "warn";
    const priority: ExecutiveRemediationPriority =
      b.severity === "error" ? "critical" : domStatus === "blocked" ? "high" : "medium";
    const autoHealable = isExecutiveFindingAutoHealable(b.code);
    if (autoHealable) autoHealableActionCount += 1;
    else manualActionCount += 1;
    remediationPlan.push({
      priority,
      domainId: b.domainId,
      domainLabel: b.domainLabel,
      targetId: b.targetId,
      code: b.code,
      autoHealable,
      recommendedStep: buildRecommendedRemediationStep(
        b.domainLabel,
        b.code,
        b.targetId,
        autoHealable,
        b.message,
      ),
    });
  }

  const evaluatedDomainCount = domains.length;
  let passingDomainCount = 0;
  let warningDomainCount = 0;
  let blockedDomainCount = 0;
  let totalErrors = 0;
  let totalWarnings = 0;
  let scoreSum = 0;
  let lowestDomainScore = evaluatedDomainCount > 0 ? 100 : 0;

  for (const d of domains) {
    if (d.status === "ready") passingDomainCount += 1;
    else if (d.status === "warn") warningDomainCount += 1;
    else blockedDomainCount += 1;
    totalErrors += d.errorCount;
    totalWarnings += d.warningCount;
    scoreSum += d.score;
    if (d.score < lowestDomainScore) lowestDomainScore = d.score;
  }

  const averageDomainScore =
    evaluatedDomainCount > 0 ? roundAwayFromZero(scoreSum / evaluatedDomainCount) : 0;
  let executiveScore = 0;
  if (evaluatedDomainCount > 0) {
    const raw = roundAwayFromZero(averageDomainScore * 0.7 + lowestDomainScore * 0.3);
    const capped = totalErrors > 0 || blockedDomainCount > 0 ? Math.min(raw, 89) : raw;
    executiveScore = Math.max(0, Math.min(100, capped));
  }
  const grade = gradeForScore(executiveScore);
  const verdict: ExecutiveReleaseVerdict =
    evaluatedDomainCount === 0
      ? "NO_MATRIX_DOMAINS"
      : totalErrors > 0 || blockedDomainCount > 0
        ? "BLOCKED"
        : totalWarnings > 0
          ? "CONDITIONAL"
          : "RELEASE_READY";

  const vLabel = executiveVerdictLabel(verdict);
  const summary =
    evaluatedDomainCount === 0
      ? `Executive Catalog Matrix: 0/${EXECUTIVE_MATRIX_TOTAL_DOMAINS} domain matrices matched across ${validFiles.length} staged pack(s).`
      : `Executive Catalog Matrix: Grade ${grade} (${executiveScore}% · ${vLabel}) — ${evaluatedDomainCount}/${EXECUTIVE_MATRIX_TOTAL_DOMAINS} domains (${passingDomainCount} ready, ${warningDomainCount} warn, ${blockedDomainCount} blocked · ${totalErrors}e/${totalWarnings}w).`;

  const mdLines: string[] = [
    "## Content Studio Executive Catalog Matrix Dossier",
    "",
    `- **Verdict:** ${vLabel} (Grade ${grade} · ${executiveScore}%)`,
    `- **Domains Evaluated:** ${evaluatedDomainCount}/${EXECUTIVE_MATRIX_TOTAL_DOMAINS} (${passingDomainCount} ready, ${warningDomainCount} warn, ${blockedDomainCount} blocked) across ${validFiles.length} staged pack(s)`,
    `- **Cross-Pack Findings:** ${totalErrors} error(s), ${totalWarnings} warning(s)`,
    `- **Score Profile:** average ${averageDomainScore}%, lowest ${lowestDomainScore}%`,
  ];

  if (domains.length > 0) {
    mdLines.push(
      "",
      "### Domain Matrix Scorecard",
      "",
      "| Domain | Packs | Score | Grade | Status | Issues | Summary |",
      "| --- | --- | --- | --- | --- | --- | --- |",
    );
    for (const d of domains) {
      const safeSummary = d.summary.replace(/\|/g, "\\|");
      mdLines.push(
        `| ${d.label} | ${d.packCount} | ${d.score}% | ${d.grade} | ${executiveStatusLabel(d.status)} | ${d.errorCount}e/${d.warningCount}w | ${safeSummary} |`,
      );
    }
  }

  if (topBlockers.length > 0) {
    mdLines.push("", `### Priority Cross-Pack Findings (Top ${topBlockers.length})`, "");
    for (const b of topBlockers) {
      mdLines.push(
        `- **[${b.severity}] \`${b.domainId}\` / \`${b.code}\` (\`${b.targetId}\`):** ${b.message}`,
      );
    }
  }

  if (remediationPlan.length > 0) {
    mdLines.push(
      "",
      `### Prioritized Remediation Plan (${remediationPlan.length} action(s): ${autoHealableActionCount} auto-healable, ${manualActionCount} manual)`,
      "",
    );
    for (const a of remediationPlan) {
      mdLines.push(
        `- **[${a.priority} · ${a.autoHealable ? "auto-heal" : "manual"}] \`${a.domainId}\` (\`${a.targetId}\`):** ${a.recommendedStep}`,
      );
    }
  }

  const report: WorkspaceCatalogExecutiveMatrixReport = {
    totalSupportedDomains: EXECUTIVE_MATRIX_TOTAL_DOMAINS,
    totalStagedFiles: validFiles.length,
    evaluatedDomainCount,
    passingDomainCount,
    warningDomainCount,
    blockedDomainCount,
    totalErrors,
    totalWarnings,
    averageDomainScore,
    lowestDomainScore,
    executiveScore,
    grade,
    verdict,
    domains,
    topBlockers,
    remediationPlan,
    autoHealableActionCount,
    manualActionCount,
    summary,
    markdownDossier: mdLines.join("\n"),
  };
  return { report, codesByDomain };
}

export function auditWorkspaceCatalogExecutiveMatrix(
  stagedFiles: ReadonlyArray<WorkspaceQualityFileInput>,
  catalog: CatalogData | null = null,
): WorkspaceCatalogExecutiveMatrixReport {
  return evaluateExecutiveMatrixInternal(stagedFiles, catalog).report;
}

// ---------------------------------------------------------------------------
// Baseline-vs-Staged Cross-Domain Executive Matrix Regression Gate
// (Engine #162 — Content Studio PR 280)
// ---------------------------------------------------------------------------

export interface WorkspaceExecutiveDeltaFileInput {
  id: string;
  repoPath: string;
  baselineDoc: JsonValue | null;
  currentDoc: JsonValue;
}

export type ExecutiveMatrixDeltaTrend =
  | "regressed"
  | "improved"
  | "unchanged"
  | "new"
  | "removed";

export type ExecutiveMatrixGateVerdict =
  | "PASS_IMPROVED"
  | "PASS_NEUTRAL"
  | "WARN_NEW_FINDINGS"
  | "FAIL_REGRESSION"
  | "NO_COMPARISON";

export interface ExecutiveMatrixDomainDeltaRow {
  domainId: ExecutiveMatrixDomainId;
  label: string;
  hadBaseline: boolean;
  baselineScore: number;
  currentScore: number;
  scoreDelta: number;
  baselineGrade: WorkspaceQualityGrade;
  currentGrade: WorkspaceQualityGrade;
  baselineErrors: number;
  currentErrors: number;
  errorDelta: number;
  baselineWarnings: number;
  currentWarnings: number;
  warningDelta: number;
  baselineStatus: ExecutiveDomainStatus | "none";
  currentStatus: ExecutiveDomainStatus | "none";
  trend: ExecutiveMatrixDeltaTrend;
  newlyIntroducedCodes: string[];
  resolvedCodes: string[];
}

export interface WorkspaceExecutiveMatrixDeltaReport {
  hasBaselineDomains: boolean;
  baselineEvaluatedDomains: number;
  currentEvaluatedDomains: number;
  baselineExecutiveScore: number;
  currentExecutiveScore: number;
  executiveScoreDelta: number;
  baselineVerdict: ExecutiveReleaseVerdict;
  currentVerdict: ExecutiveReleaseVerdict;
  regressedDomainCount: number;
  improvedDomainCount: number;
  unchangedDomainCount: number;
  newDomainCount: number;
  removedDomainCount: number;
  netErrorDelta: number;
  netWarningDelta: number;
  newDomainErrorCount: number;
  newlyIntroducedCodeCount: number;
  resolvedCodeCount: number;
  hasRegressions: boolean;
  regressedDomainIds: ExecutiveMatrixDomainId[];
  improvedDomainIds: ExecutiveMatrixDomainId[];
  gateVerdict: ExecutiveMatrixGateVerdict;
  rows: ExecutiveMatrixDomainDeltaRow[];
  summary: string;
  markdownDeltaReport: string;
}

function executiveDeltaTrendRank(trend: ExecutiveMatrixDeltaTrend): number {
  if (trend === "regressed") return 0;
  if (trend === "new") return 1;
  if (trend === "removed") return 2;
  if (trend === "improved") return 3;
  return 4;
}

function executiveDeltaTrendLabel(trend: ExecutiveMatrixDeltaTrend): string {
  if (trend === "regressed") return "Regressed";
  if (trend === "improved") return "Improved";
  if (trend === "new") return "New";
  if (trend === "removed") return "Removed";
  return "Unchanged";
}

function executiveGateVerdictLabel(verdict: ExecutiveMatrixGateVerdict): string {
  if (verdict === "PASS_IMPROVED") return "Pass (Improved)";
  if (verdict === "PASS_NEUTRAL") return "Pass (Neutral)";
  if (verdict === "WARN_NEW_FINDINGS") return "Warn (New Findings)";
  if (verdict === "FAIL_REGRESSION") return "Fail (Regression)";
  return "No Comparison";
}

/**
 * Evaluates the 15-domain Executive Catalog Matrix on both the workspace baseline
 * documents and current staged documents to detect cross-pack ripple regressions,
 * score/error deltas, and newly introduced or resolved cross-domain finding codes.
 */
export function auditWorkspaceExecutiveMatrixDelta(
  stagedFiles: ReadonlyArray<WorkspaceExecutiveDeltaFileInput>,
  catalog: CatalogData | null = null,
): WorkspaceExecutiveMatrixDeltaReport {
  const baselineInputs: WorkspaceQualityFileInput[] = [];
  const currentInputs: WorkspaceQualityFileInput[] = [];

  for (const f of stagedFiles) {
    if (!f) continue;
    if (f.baselineDoc !== null && f.baselineDoc !== undefined) {
      baselineInputs.push({
        id: f.id,
        repoPath: f.repoPath,
        currentDoc: f.baselineDoc,
      });
    }
    if (f.currentDoc !== null && f.currentDoc !== undefined) {
      currentInputs.push({
        id: f.id,
        repoPath: f.repoPath,
        currentDoc: f.currentDoc,
      });
    }
  }

  const baseEval = evaluateExecutiveMatrixInternal(baselineInputs, catalog);
  const curEval = evaluateExecutiveMatrixInternal(currentInputs, catalog);
  const baseRep = baseEval.report;
  const curRep = curEval.report;

  const baseDomainById = new Map<ExecutiveMatrixDomainId, ExecutiveDomainScoreRow>();
  for (const d of baseRep.domains) baseDomainById.set(d.domainId, d);
  const curDomainById = new Map<ExecutiveMatrixDomainId, ExecutiveDomainScoreRow>();
  for (const d of curRep.domains) curDomainById.set(d.domainId, d);

  const allDomainIds = new Set<ExecutiveMatrixDomainId>([
    ...baseDomainById.keys(),
    ...curDomainById.keys(),
  ]);

  const rows: ExecutiveMatrixDomainDeltaRow[] = [];
  let regressedDomainCount = 0;
  let improvedDomainCount = 0;
  let unchangedDomainCount = 0;
  let newDomainCount = 0;
  let removedDomainCount = 0;
  let netErrorDelta = 0;
  let netWarningDelta = 0;
  let newDomainErrorCount = 0;
  let newlyIntroducedCodeCount = 0;
  let resolvedCodeCount = 0;
  const regressedDomainIds: ExecutiveMatrixDomainId[] = [];
  const improvedDomainIds: ExecutiveMatrixDomainId[] = [];

  for (const domainId of Array.from(allDomainIds).sort(cmpOrdinal)) {
    const bRow = baseDomainById.get(domainId) ?? null;
    const cRow = curDomainById.get(domainId) ?? null;
    const bCodes = baseEval.codesByDomain.get(domainId) ?? new Set<string>();
    const cCodes = curEval.codesByDomain.get(domainId) ?? new Set<string>();

    const newlyIntroducedCodes = Array.from(cCodes)
      .filter((c) => !bCodes.has(c))
      .sort(cmpOrdinal);
    const resolvedCodes = Array.from(bCodes)
      .filter((c) => !cCodes.has(c))
      .sort(cmpOrdinal);

    if (!bRow && cRow) {
      newDomainCount += 1;
      newDomainErrorCount += cRow.errorCount;
      newlyIntroducedCodeCount += newlyIntroducedCodes.length;
      rows.push({
        domainId,
        label: cRow.label,
        hadBaseline: false,
        baselineScore: 0,
        currentScore: cRow.score,
        scoreDelta: 0,
        baselineGrade: "F",
        currentGrade: cRow.grade,
        baselineErrors: 0,
        currentErrors: cRow.errorCount,
        errorDelta: cRow.errorCount,
        baselineWarnings: 0,
        currentWarnings: cRow.warningCount,
        warningDelta: cRow.warningCount,
        baselineStatus: "none",
        currentStatus: cRow.status,
        trend: "new",
        newlyIntroducedCodes,
        resolvedCodes: [],
      });
      continue;
    }

    if (bRow && !cRow) {
      removedDomainCount += 1;
      rows.push({
        domainId,
        label: bRow.label,
        hadBaseline: true,
        baselineScore: bRow.score,
        currentScore: 0,
        scoreDelta: -bRow.score,
        baselineGrade: bRow.grade,
        currentGrade: "F",
        baselineErrors: bRow.errorCount,
        currentErrors: 0,
        errorDelta: -bRow.errorCount,
        baselineWarnings: bRow.warningCount,
        currentWarnings: 0,
        warningDelta: -bRow.warningCount,
        baselineStatus: bRow.status,
        currentStatus: "none",
        trend: "removed",
        newlyIntroducedCodes: [],
        resolvedCodes,
      });
      continue;
    }

    if (bRow && cRow) {
      const scoreDelta = cRow.score - bRow.score;
      const errorDelta = cRow.errorCount - bRow.errorCount;
      const warningDelta = cRow.warningCount - bRow.warningCount;
      const statusWorse = executiveStatusRank(cRow.status) < executiveStatusRank(bRow.status);
      const statusBetter = executiveStatusRank(cRow.status) > executiveStatusRank(bRow.status);

      const regressed = scoreDelta < 0 || errorDelta > 0 || statusWorse;
      const improved =
        !regressed && (scoreDelta > 0 || errorDelta < 0 || warningDelta < 0 || statusBetter);
      const trend: ExecutiveMatrixDeltaTrend = regressed
        ? "regressed"
        : improved
          ? "improved"
          : "unchanged";

      if (trend === "regressed") {
        regressedDomainCount += 1;
        regressedDomainIds.push(domainId);
      } else if (trend === "improved") {
        improvedDomainCount += 1;
        improvedDomainIds.push(domainId);
      } else {
        unchangedDomainCount += 1;
      }

      netErrorDelta += errorDelta;
      netWarningDelta += warningDelta;
      newlyIntroducedCodeCount += newlyIntroducedCodes.length;
      resolvedCodeCount += resolvedCodes.length;

      rows.push({
        domainId,
        label: cRow.label,
        hadBaseline: true,
        baselineScore: bRow.score,
        currentScore: cRow.score,
        scoreDelta,
        baselineGrade: bRow.grade,
        currentGrade: cRow.grade,
        baselineErrors: bRow.errorCount,
        currentErrors: cRow.errorCount,
        errorDelta,
        baselineWarnings: bRow.warningCount,
        currentWarnings: cRow.warningCount,
        warningDelta,
        baselineStatus: bRow.status,
        currentStatus: cRow.status,
        trend,
        newlyIntroducedCodes,
        resolvedCodes,
      });
    }
  }

  regressedDomainIds.sort(cmpOrdinal);
  improvedDomainIds.sort(cmpOrdinal);
  rows.sort(
    (a, b) =>
      executiveDeltaTrendRank(a.trend) - executiveDeltaTrendRank(b.trend) ||
      a.scoreDelta - b.scoreDelta ||
      b.errorDelta - a.errorDelta ||
      cmpOrdinal(a.domainId, b.domainId),
  );

  const hasBaselineDomains = baseRep.evaluatedDomainCount > 0;
  const baselineEvaluatedDomains = baseRep.evaluatedDomainCount;
  const currentEvaluatedDomains = curRep.evaluatedDomainCount;
  const executiveScoreDelta =
    hasBaselineDomains && currentEvaluatedDomains > 0
      ? curRep.executiveScore - baseRep.executiveScore
      : 0;

  const hasRegressions = regressedDomainCount > 0 || netErrorDelta > 0;

  const gateVerdict: ExecutiveMatrixGateVerdict =
    !hasBaselineDomains && currentEvaluatedDomains === 0
      ? "NO_COMPARISON"
      : hasRegressions || newDomainErrorCount > 0
        ? "FAIL_REGRESSION"
        : newlyIntroducedCodeCount > 0 || netWarningDelta > 0
          ? "WARN_NEW_FINDINGS"
          : improvedDomainCount > 0 || executiveScoreDelta > 0 || resolvedCodeCount > 0
            ? "PASS_IMPROVED"
            : "PASS_NEUTRAL";

  const gLabel = executiveGateVerdictLabel(gateVerdict);
  const summary =
    gateVerdict === "NO_COMPARISON"
      ? "Cross-Domain Matrix Gate: No matrix domains to compare across baseline and staged workspace."
      : `Cross-Domain Matrix Gate [${gLabel}]: ${baseRep.grade} (${baseRep.executiveScore}%) -> ${curRep.grade} (${curRep.executiveScore}%, ${formatSignedInt(executiveScoreDelta)}) · ${regressedDomainCount} regressed, ${improvedDomainCount} improved, ${newDomainCount} new · net ${formatSignedInt(netErrorDelta)}e/${formatSignedInt(netWarningDelta)}w.`;

  const mdLines: string[] = [
    "## Cross-Domain Executive Matrix Regression Gate",
    "",
    `- **Gate Verdict:** ${gLabel}`,
    `- **Executive Score:** Grade ${baseRep.grade} (${baseRep.executiveScore}%) -> Grade ${curRep.grade} (${curRep.executiveScore}%, ${formatSignedInt(executiveScoreDelta)}) across ${currentEvaluatedDomains}/${EXECUTIVE_MATRIX_TOTAL_DOMAINS} domain(s)`,
    `- **Domain Trends:** ${regressedDomainCount} regressed, ${improvedDomainCount} improved, ${unchangedDomainCount} unchanged, ${newDomainCount} new, ${removedDomainCount} removed`,
    `- **Net Cross-Pack Delta:** ${formatSignedInt(netErrorDelta)} error(s), ${formatSignedInt(netWarningDelta)} warning(s) · ${newlyIntroducedCodeCount} newly introduced code(s), ${resolvedCodeCount} resolved`,
  ];

  if (rows.length > 0) {
    mdLines.push(
      "",
      "| Domain | Baseline -> Staged | Score Delta | Issues Delta | Trend | Findings Shift |",
      "| --- | --- | --- | --- | --- | --- |",
    );
    for (const r of rows) {
      const transition = !r.hadBaseline
        ? `New -> ${r.currentGrade} (${r.currentScore}%)`
        : r.currentStatus === "none"
          ? `${r.baselineGrade} (${r.baselineScore}%) -> Removed`
          : `${r.baselineGrade} (${r.baselineScore}%) -> ${r.currentGrade} (${r.currentScore}%)`;
      const shifts: string[] = [];
      for (const c of r.newlyIntroducedCodes) shifts.push(`+${c}`);
      for (const c of r.resolvedCodes) shifts.push(`-${c}`);
      const shiftCell = shifts.length > 0 ? shifts.join(", ") : "None";
      mdLines.push(
        `| ${r.label} | ${transition} | ${formatSignedInt(r.scoreDelta)} | ${formatSignedInt(r.errorDelta)}e/${formatSignedInt(r.warningDelta)}w | ${executiveDeltaTrendLabel(r.trend)} | ${shiftCell} |`,
      );
    }
  }

  return {
    hasBaselineDomains,
    baselineEvaluatedDomains,
    currentEvaluatedDomains,
    baselineExecutiveScore: baseRep.executiveScore,
    currentExecutiveScore: curRep.executiveScore,
    executiveScoreDelta,
    baselineVerdict: baseRep.verdict,
    currentVerdict: curRep.verdict,
    regressedDomainCount,
    improvedDomainCount,
    unchangedDomainCount,
    newDomainCount,
    removedDomainCount,
    netErrorDelta,
    netWarningDelta,
    newDomainErrorCount,
    newlyIntroducedCodeCount,
    resolvedCodeCount,
    hasRegressions,
    regressedDomainIds,
    improvedDomainIds,
    gateVerdict,
    rows,
    summary,
    markdownDeltaReport: mdLines.join("\n"),
  };
}
