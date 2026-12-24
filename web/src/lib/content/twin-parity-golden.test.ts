// The web half of the studio's twin tests. `crates/tacsim/tests/support/studio_twin_parity.json` holds
// what follows from the server's rules, and a Rust test reads it too. `studio_advice_parity.json`
// beside the other fixtures holds what only the studio works out. Unity's
// `TacSimTwinParityGoldenTests.cs` reads both files.
import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { analyzeArenaPack, applyArenaScenarioPreset } from "./arena-studio";
import {
  analyzeArenaMatchFairness,
  auditArenaRoutes,
  autoBalanceArenaFairness,
} from "./arena-route-audit";
import {
  analyzeAmmunition,
  analyzeComputeCore,
  analyzePowerPlant,
  analyzeResolution,
  buildAmmunitionPresetPatch,
  buildComputeCorePresetPatch,
  buildPowerPlantPresetPatch,
  buildResolutionPresetPatch,
  evaluateReferenceEngagements,
  type AmmunitionPresetId,
  type ComputeCorePresetId,
  type PowerPlantPresetId,
} from "./ballistics-power-studio";
import { previewBatchBundle } from "./batch-rebalance";
import { auditCatalogCastCoverage } from "./cast-pack-audit";
import {
  analyzeCharterCoverageAndYield,
  analyzeCharterPackReadiness,
} from "./charter-contract-audit";
import { computeEngineHitProbPct, evaluateEngineHitPermille } from "./catalog-editor";
import {
  buildBenchmarkOpponentModel,
  resolveEngineHitDamage,
  sweepDuelAcrossRanges,
} from "./combat-duel-sim";
import { analyzeCorridorServiceReadiness } from "./corridor-network-audit";
import {
  addRaiderWaveFromPreset,
  analyzeEncounterSuiteReadiness,
  analyzeRaidersDoc,
  applyPicketEngagementPreset,
  auditPicketCast,
  auditRaidersEncounter,
  evaluateRaiderPartyBudget,
  healEncounterSuite,
  simulatePicketEngagement,
  type RaiderWavePresetId,
} from "./encounter-studio";
import {
  auditFleetClassTiers,
  buildFleetBalanceReport,
  normalizeUnitToClassBudget,
} from "./fleet-balance";
import {
  analyzeGoodsCatalogReadiness,
  analyzeGoodsValueChain,
  auditGoodsCatalog,
  benchmarkGoodsEconomyDensity,
  planMixedHoldCargo,
  stampGoodPreset,
} from "./goods-catalog-audit";
import { auditCatalogOrphans } from "./global-search";
import {
  analyzeGovernedHardware,
  analyzeHardwareRecipe,
  analyzeRelayNetwork,
  applyGovernedHardwarePreset,
  applyHardwareRecipePreset,
  hardenRelayRedundancy,
  simulateGovernedFabMonth,
  simulateRelayFailover,
} from "./hardware-relay-studio";
import {
  auditHullLayupPack,
  scheduleShipyardQueue,
  stampHullLayupPreset,
} from "./hull-layup-audit";
import {
  analyzeSupplyChainBottlenecks,
  auditIndustryPack,
  stampIndustryRecipePreset,
  type IndustryRecipePresetId,
} from "./industry-facility-audit";
import {
  analyzeDollCoverage,
  buildArchetypeDoll,
  mirrorLeftToRightDoll,
  paintDollCell,
} from "./look-editor";
import { analyzeLookVisualReadiness } from "./look-silhouette-audit";
import {
  analyzeMindSuiteReadiness,
  healMindSuite,
} from "./mind-envelope-studio";
import {
  auditMindCallGraph,
  pruneDeadMindFunctions,
} from "./mind-script-editor";
import {
  assembleNpcPromptPreview,
  createNpcFromRolePreset,
  qualifyBareQuestPrerequisites,
  runCastPackDialogueQa,
  runNpcDialogueBattery,
  simulateQuestCampaign,
} from "./npc-dialogue-sim";
import { extractQuestModels } from "./quest-editor";
import { auditQuestGiverWorkload } from "./quest-npc-graph";
import { auditCatalogQuestCoverage } from "./quest-integrity-audit";
import {
  auditOuterBodiesPack,
  computeOuterTransferMatrix,
  planFrontierMiningCircuit,
  planOuterExpedition,
  stampOuterBodyPreset,
  type OuterBodyPresetId,
} from "./outer-bodies-studio";
import {
  analyzePrReleaseImpact,
  composePrVerificationMarkdown,
} from "./pr-readiness";
import {
  cloneWithFreshEntryIds,
  cloneDocumentWithNewSlug,
  verifyClonedPack,
} from "./pack-cloner";
import { planPackReleaseWaves } from "./pack-dependency-dag";
import { emptyCatalog, type CatalogData, type GoodCatalogEntry, type UnitCatalogEntry } from "./store";
import {
  type LorePoolEditorModel,
  type NpcEditorModel,
} from "./npc-editor";
import {
  analyzeProvingConduct,
  applyStandardConvoy,
  applyRelayServicePreset,
  auditProvingConduct,
  auditRelayServiceSla,
  estimateRelayDailyThroughput,
} from "./relay-conduct-studio";
import { resolveInworldEditContext } from "./inworld-shortcuts";
import { analyzeRelayCoverageReadiness } from "./relay-coverage-audit";
import {
  analyzeMiningToolReadiness,
  analyzeResourceTableReadiness,
  analyzeToolSortie,
  applyMiningToolPreset,
  applyOptimalMiningPreset,
  auditResourceTable,
  benchmarkMiningToolMatrix,
  simulateMiningShift,
  stampResourcePreset,
  type MiningRichness,
} from "./resource-tool-audit";
import {
  analyzeShipMissionEnvelope,
  auditShipLogisticsRail,
  autoSizeShipForMission,
  planMultiLegShipMission,
} from "./ship-logistics-rail-audit";
import {
  analyzeSensorEwMatrix,
  analyzeSensorEwPackReadiness,
  applySensorEwPreset,
  healSensorEwPack,
  simulateSensorDetectionEnvelope,
  type SensorEwPresetId,
} from "./sensor-ew-matrix";
import {
  analyzeSpaceMountBallistics,
  applySpaceMountPreset,
  type SpaceMountPresetId,
} from "./space-mount-ballistics";
import {
  analyzeSpaceFit,
  applySpaceFitPreset,
  simulateSalvoInterception,
  type SpaceFitPresetId,
} from "./space-fit-audit";
import {
  analyzeSpriteContrast,
  applySpriteMaterialLivery,
  auditSpriteFacingConsistency,
  autoAnimateStaticFacings,
  buildStarterSpriteSheet,
  enhanceSpriteContrast,
  upgradeToEightFacings,
  validateSpriteSheet,
  type SpriteSheetModel,
  type SpriteStarterKind,
} from "./sprite-sheet-editor";
import {
  analyzeStorefrontBundleEconomics,
  autoTuneStorefrontBundleSpec,
} from "./storefront-bundle";
import {
  analyzePortStorefrontEconomics,
  simulatePortSolvencyStress,
  stampStorefrontVendorPreset,
  type StorefrontVendorPresetId,
} from "./storefront-economics";
import {
  buildLiveStudioCommandCenter,
  buildStudioTriageQueue,
  executeLiveStudioOneClickFix,
} from "./studio-health-dashboard";
import {
  buildSupplyChainGraph,
  expandSupplyChainBom,
} from "./supply-chain-graph";
import {
  classifyWorkspaceBreakingChanges,
  formatWorkspaceMigrationMarkdown,
} from "./semantic-diff";
import { auditCatalogStationAtmosphere } from "./station-detail-audit";
import { extractStationBlueprint } from "./station-layout-editor";
import { applyOccupancyRebalanceToCastDoc, planOccupancyRebalance } from "./station-occupancy";
import {
  analyzeStationPortAccessReadiness,
  optimizeStationPortAccess,
} from "./station-port-binding-audit";
import { cutLongStationProse, lintStationProse } from "./station-prose-linter";
import {
  addEmergencyBulkheadEscape,
  analyzeStationEvacuation,
  analyzeStationStructuralResilience,
  extractMultiDeckStack,
  findShortestRoomPath,
  linkRedundantBypassCorridor,
} from "./station-walkability";
import {
  analyzeUnitMatchupParity,
  autoTuneUnitDocForMatchup,
} from "./unit-compare";
import {
  applyArmorDistributionProfile,
  extractUnitShipModel,
} from "./unit-ship-editor";
import {
  analyzeCabTemplatesReadiness,
  analyzeWorkshopTariffReadiness,
  applyWorkshopTariffPreset,
  auditCabTemplates,
  auditWorkshopTariff,
  autoAssignUncoveredCabUnits,
  estimateFleetRefitBill,
  type WorkshopTariffPresetId,
} from "./workshop-cab-audit";
import {
  filterUnifiedDiffLines,
  type DiffLine,
  type StagedWorkspaceFile,
} from "./workspace-pr";

const read = (file: string) => JSON.parse(readFileSync(path.resolve(__dirname, file), "utf8"));

const FIXTURE = {
  ...read("../../../../crates/tacsim/tests/support/studio_twin_parity.json"),
  ...read("../fixtures/studio_advice_parity.json"),
};

function toGoodEntry(g: Record<string, unknown>): GoodCatalogEntry {
  return {
    id: String(g.id ?? ""),
    label: String(g.label ?? ""),
    family: null,
    class: String(g.class ?? "trade"),
    ledger_unit: "t",
    quote_unit: "t",
    stowage: String(g.stowage ?? "stow.bulk"),
    measures: (g.measures as Record<string, number>) ?? {},
    reference_major: Number(g.reference_major ?? 0),
  };
}

describe("the studio answers as the shared files say", () => {
  it("matches exact hit curve permille & circular hit probabilities", () => {
    for (const c of FIXTURE.hitCurve.permilleCases) {
      expect(evaluateEngineHitPermille(c.xPermille), `x=${c.xPermille}`).toBe(c.expected);
    }
    for (const c of FIXTURE.hitCurve.probCases) {
      expect(computeEngineHitProbPct(c.rangeM, c.dispersionMrad, c.targetWidthM)).toBe(c.expectedPct);
    }
  });

  it("matches exact beam-vs-armor damage & internal overflow arithmetic", () => {
    for (const c of FIXTURE.beamDamage) {
      expect(resolveEngineHitDamage(c.armor, c.damage, c.isBeam)).toEqual({
        armorSpent: c.armorSpent,
        internalOverflow: c.internalOverflow,
      });
    }
  });

  it("matches exact EW 2-pod floor & attenuation budget", () => {
    const rep = analyzeSensorEwMatrix(FIXTURE.sensorEw.jammerDef as JsonValue);
    expect(rep.burnThroughOnePodRangeM).toBe(FIXTURE.sensorEw.expected.burnThroughSinglePodRangeM);
    expect(rep.burnThroughTwoPodsRangeM).toBe(FIXTURE.sensorEw.expected.burnThroughTwoPodsRangeM);
    expect(rep.scenarios.find((s) => s.id === "jam2_filter")?.lightWoodsPierced).toBe(
      FIXTURE.sensorEw.expected.jam2LightWoodsPierced,
    );
    expect(rep.findings.filter((f) => f.severity === "error")).toHaveLength(
      FIXTURE.sensorEw.expected.errorCount,
    );
  });

  it("matches exact Lorentzian laser ballistics in whole km", () => {
    const rep = analyzeSpaceMountBallistics(FIXTURE.laserBallistics.mountDef as JsonValue);
    for (const pt of FIXTURE.laserBallistics.expectedPoints) {
      const actual = rep.envelope.find((e) => e.rangeKm === pt.rangeKm);
      expect(actual?.numericValue, `rangeKm=${pt.rangeKm}`).toBe(pt.damage);
    }
  });

  it("matches exact relay service SLA strict tariff & policy checks", () => {
    const rep = auditRelayServiceSla(FIXTURE.relayServiceSla.doc as JsonValue);
    expect(rep.findings.filter((f) => f.severity === "error")).toHaveLength(
      FIXTURE.relayServiceSla.expected.errorCount,
    );
  });

  it("matches the server's price of a refit at the highest rate", () => {
    const rep = auditWorkshopTariff(FIXTURE.workshopTariff.doc as JsonValue);
    expect(rep.exceedsBayCeiling).toBe(FIXTURE.workshopTariff.expected.exceedsBayCeiling);
    expect(rep.refitMaxCr).toBe(FIXTURE.workshopTariff.expected.refitMaxCr);
  });

  it("matches exact governed hardware floor integration fee", () => {
    const hwGoods = FIXTURE.governedHardware.goods.map(toGoodEntry);
    const hwRep = analyzeGovernedHardware(FIXTURE.governedHardware.catalogueDef, hwGoods);
    expect(hwRep.warnings).toHaveLength(0);
    expect(hwRep.tiers[0]!.integrationFeeCr).toBe(FIXTURE.governedHardware.expected.tier0IntegrationFeeCr);
    expect(hwRep.tiers[0]!.materialCostCr).toBe(FIXTURE.governedHardware.expected.tier0MaterialCostCr);
    expect(hwRep.tiers[0]!.grossMarginCr).toBe(FIXTURE.governedHardware.expected.tier0GrossMarginCr);
    expect(hwRep.tiers[2]!.monthlyCapValueCr).toBe(FIXTURE.governedHardware.expected.tier2MonthlyCapValueCr);
  });

  it("gives the same advice as the other client", () => {
    const sw = FIXTURE.stationWalkRoute;
    const bp = extractStationBlueprint(sw.doc as JsonValue)!;
    const route = findShortestRoomPath(bp, sw.fromRoomId, sw.toRoomId);
    expect(route.found).toBe(true);
    expect(route.steps).toHaveLength(sw.expected.steps);
    expect(route.deckTransitions).toBe(sw.expected.deckTransitions);
    expect(route.totalDistanceM).toBe(sw.expected.totalDistanceM);
    expect(route.estimatedWalkSeconds).toBe(sw.expected.estimatedWalkSeconds);
    const stack = extractMultiDeckStack(bp);
    expect(stack.layers).toHaveLength(sw.expected.layerCount);
    expect(stack.shafts).toHaveLength(sw.expected.shaftCount);

    const df = FIXTURE.workspaceDiffFilter;
    const parsedLines: DiffLine[] = (df.unifiedText as string).split("\n").map((text) => ({
      kind:
        text.startsWith("--- ") || text.startsWith("+++ ") || text.startsWith("@@")
          ? "meta"
          : text.startsWith("+")
            ? "add"
            : text.startsWith("-")
              ? "del"
              : "context",
      text,
    }));
    const filtered = filterUnifiedDiffLines(parsedLines, {
      changesOnly: df.changesOnly,
      searchQuery: df.searchQuery,
    });
    expect(filtered).toHaveLength(df.expectedLineCount);

    // NPC dialogue QA battery & all 5 canonical role presets
    const nb = FIXTURE.npcDialogueBattery;
    const g = nb.groundedNpc;
    const gNpc: NpcEditorModel = {
      slug: "battery_twin",
      entryId: g.entryId,
      name: g.name,
      tier: g.tier,
      role: g.role,
      roomPack: g.roomPack,
      room: g.room,
      enabled: true,
      cooldownS: null,
      dailyTokens: null,
      persona: "Merchant",
      background: "Belt",
      speechStyle: "Brief",
      goals: [],
      knows: g.knows,
      doesNotKnow: g.doesNotKnow,
      fallback: g.fallback,
      watch: [],
      interfaces: [],
      commandRefs: [],
      tags: g.tags,
      lore: [],
      crewTerms: null,
      passengerTerms: null,
    };
    const gPools: LorePoolEditorModel[] = g.pools.map((p: Record<string, unknown>, i: number) => ({
      entryId: `pool_${i}`,
      tag: String(p.tag ?? ""),
      entries: (p.entries as LorePoolEditorModel["entries"]) ?? [],
    }));
    const bat = runNpcDialogueBattery(gNpc, gPools);
    expect(bat.totalCount).toBe(g.expected.totalCount);
    expect(bat.passedCount).toBe(g.expected.passedCount);
    expect(bat.groundingScorePct).toBe(g.expected.groundingScorePct);
    expect(bat.cases.map((c) => c.actualVerdict)).toEqual(g.expected.verdicts);

    const basePack = {
      manifest: { id: "tacsim.cast.ceres_freeport", version: 1, requires: [] },
      entries: {},
    } as JsonValue;
    for (const presetId of nb.presetIds as string[]) {
      const created = createNpcFromRolePreset(basePack, presetId);
      const pBat = runNpcDialogueBattery(created.model, []);
      expect(pBat.groundingScorePct, `preset=${presetId}`).toBe(100);
      expect(assembleNpcPromptPreview(created.model, []).missingCommands, `preset=${presetId}`).toEqual([]);
    }

    // Look studio archetype stamps, semantic symmetry, and mirror L->R repair parity
    for (const st of FIXTURE.lookDollStampsAndSymmetry.stamps as Array<{
      id: string;
      filledCells: number;
      semanticSymmetryPct: number;
    }>) {
      const doll = buildArchetypeDoll(st.id);
      const cov = analyzeDollCoverage(doll);
      expect(cov.totalFilledCells, `stamp=${st.id}`).toBe(st.filledCells);
      expect(cov.semanticSymmetryPct, `stamp=${st.id}`).toBe(st.semanticSymmetryPct);
    }
    const brokenTank = paintDollCell(buildArchetypeDoll("line_tank"), 13, 0, ".", false);
    expect(analyzeDollCoverage(brokenTank).semanticSymmetryPct).toBeLessThan(100);
    const repairedTank = mirrorLeftToRightDoll(brokenTank);
    expect(analyzeDollCoverage(repairedTank).semanticSymmetryPct).toBe(100);
    expect(repairedTank.rows[0]?.[13]).toBe("r");

    // Arena symmetric scenario presets (0 diagnostics, 100% route health, 0m arrival delta)
    const baseArena = {
      manifest: { id: "tacsim.arena.twin", kind: "rules", version: 1, requires: [] },
      entries: {
        "tacsim.arena.twin": {
          kind: "arena",
          def: { label: "Twin Arena", cols: 256, rows: 256, cell_cm: 1000, entry_zones: [], key_spots: [], waypoints: { nodes: [], edges: [] }, modes: [], tanks: [] },
        },
      },
    } as JsonValue;
    for (const p of FIXTURE.arenaScenarioPresets.presets as Array<{
      id: string;
      nodes: number;
      edges: number;
      redCount: number;
      blueCount: number;
      modes: number;
    }>) {
      const next = applyArenaScenarioPreset(baseArena, p.id);
      const aRep = analyzeArenaPack(next)!;
      const rRep = auditArenaRoutes(next)!;
      expect(aRep.diagnostics, `arena=${p.id}`).toHaveLength(0);
      expect(aRep.arena.waypointNodes, `arena=${p.id}`).toHaveLength(p.nodes);
      expect(aRep.arena.waypointEdges, `arena=${p.id}`).toHaveLength(p.edges);
      expect(aRep.redCount, `arena=${p.id}`).toBe(p.redCount);
      expect(aRep.blueCount, `arena=${p.id}`).toBe(p.blueCount);
      expect(aRep.arena.modes, `arena=${p.id}`).toHaveLength(p.modes);
      expect(rRep.routeHealthScore, `arena=${p.id}`).toBe(100);
      for (const obj of rRep.objectives) {
        expect(obj.roadDeltaM, `arena=${p.id} spot=${obj.spotName}`).toBe(0);
      }
    }

    // Encounter Raider Wave Presets & Threat Budget (engine #27)
    let raiderDoc: JsonValue = { schema: 5, raiders: [] };
    for (const w of FIXTURE.encounterPresetsAndBudget.raiderWaves as Array<{
      id: RaiderWavePresetId;
      hulls: number;
      heavy: number;
      armor: number;
      internals: number;
      moralePct: number;
      budget: number;
      tier: string;
    }>) {
      const added = addRaiderWaveFromPreset(raiderDoc, w.id, null);
      raiderDoc = added.doc;
      const rep = analyzeRaidersDoc(raiderDoc);
      const party = rep.parties[added.partyIndex]!;
      const budget = evaluateRaiderPartyBudget(party, null);
      const audit = auditRaidersEncounter(raiderDoc, null);
      expect(budget.hullCount, `wave=${w.id}`).toBe(w.hulls);
      expect(budget.heavyHullCount, `wave=${w.id}`).toBe(w.heavy);
      expect(budget.estimatedTotalArmor, `wave=${w.id}`).toBe(w.armor);
      expect(budget.estimatedTotalInternals, `wave=${w.id}`).toBe(w.internals);
      expect(budget.moraleFactorPct, `wave=${w.id}`).toBe(w.moralePct);
      expect(budget.threatBudgetScore, `wave=${w.id}`).toBe(w.budget);
      expect(budget.difficultyTier, `wave=${w.id}`).toBe(w.tier);
      expect(audit.encounterScore, `wave=${w.id} audit`).toBe(100);
    }

    // Outer Bodies Archetype Presets & Transfer Reachability Matrix (engine #28)
    let outerDoc: JsonValue = {
      manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
      entries: {},
    };
    for (const presetId of FIXTURE.outerBodiesPresetsAndMatrix.presets as OuterBodyPresetId[]) {
      outerDoc = stampOuterBodyPreset(outerDoc, presetId).doc;
    }
    const outerAudit = auditOuterBodiesPack(outerDoc);
    const expOuter = FIXTURE.outerBodiesPresetsAndMatrix.expected;
    expect(outerAudit.bodyCount).toBe(4);
    expect(outerAudit.errorCount).toBe(0);
    expect(outerAudit.warningCount).toBe(0);
    expect(outerAudit.healthScore).toBe(100);

    const matrix = computeOuterTransferMatrix(
      outerDoc,
      FIXTURE.outerBodiesPresetsAndMatrix.originId,
      FIXTURE.outerBodiesPresetsAndMatrix.dayOffset,
      FIXTURE.outerBodiesPresetsAndMatrix.accelMg,
    );
    expect(matrix.totalDestinations).toBe(expOuter.totalDestinations);
    expect(matrix.withinDrayTankCount).toBe(expOuter.withinDrayTankCount);
    expect(matrix.exceedsDrayTankCount).toBe(expOuter.exceedsDrayTankCount);
    expect(matrix.nearestBodyId).toBe(expOuter.nearestBodyId);
    expect(matrix.nearestDurationDays).toBe(expOuter.nearestDurationDays);
    expect(matrix.farthestBodyId).toBe(expOuter.farthestBodyId);
    expect(matrix.farthestDurationDays).toBe(expOuter.farthestDurationDays);
    for (let i = 0; i < expOuter.rows.length; i++) {
      const expRow = expOuter.rows[i]!;
      const gotRow = matrix.rows[i]!;
      expect(gotRow.toId).toBe(expRow.toId);
      expect(gotRow.distanceAu).toBe(expRow.distanceAu);
      expect(gotRow.durationDays).toBe(expRow.durationDays);
      expect(gotRow.totalDeltaVKms).toBe(expRow.totalDeltaVKms);
      expect(gotRow.drayPropellantNeedT).toBe(expRow.drayPropellantNeedT);
      expect(gotRow.exceedsDrayTankage).toBe(expRow.exceedsDrayTankage);
    }

    // Sprite Sheet Archetype Stamps & Palette Contrast Auto-Fixer (engine #29)
    for (const s of FIXTURE.spriteSheetArchetypesAndContrast.starters as Array<{
      kind: SpriteStarterKind;
      filledPixels: number;
      luminanceSpan: number;
      teamPixelPct: number;
      contrastScore: number;
    }>) {
      const sheet = buildStarterSpriteSheet(s.kind, "cannon");
      expect(validateSpriteSheet(sheet), `starter=${s.kind} valid`).toHaveLength(0);
      const contrast = analyzeSpriteContrast(sheet);
      expect(contrast.filledPixels, `starter=${s.kind} pixels`).toBe(s.filledPixels);
      expect(contrast.luminanceSpan, `starter=${s.kind} span`).toBe(s.luminanceSpan);
      expect(contrast.teamPixelPct, `starter=${s.kind} team`).toBe(s.teamPixelPct);
      expect(contrast.contrastScore, `starter=${s.kind} score`).toBe(s.contrastScore);
    }

    const flatRows = [
      "........",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      "........",
    ];
    const flatSheet: SpriteSheetModel = {
      width: 8,
      height: 8,
      anchor: [4, 7],
      palette: [{ glyph: "m", material: "steel" }],
      facings: {
        front: { still: [...flatRows], moving: [[...flatRows], [...flatRows]], wreck: null, muzzles: {} },
        rear: { still: [...flatRows], moving: [[...flatRows], [...flatRows]], wreck: null, muzzles: {} },
        right: { still: [...flatRows], moving: [[...flatRows], [...flatRows]], wreck: null, muzzles: {} },
      },
      wreck: [[...flatRows]],
    };
    const flatBefore = analyzeSpriteContrast(flatSheet);
    const expFlat = FIXTURE.spriteSheetArchetypesAndContrast.flatBoost;
    expect(flatBefore.contrastScore).toBe(expFlat.beforeScore);
    expect(flatBefore.luminanceSpan).toBe(expFlat.beforeSpan);
    const boosted = enhanceSpriteContrast(flatSheet);
    expect(boosted.modifiedPixels).toBe(expFlat.modifiedPixels);
    expect(validateSpriteSheet(boosted.sheet)).toHaveLength(0);
    const flatAfter = analyzeSpriteContrast(boosted.sheet);
    expect(flatAfter.contrastScore).toBe(expFlat.afterScore);
    expect(flatAfter.luminanceSpan).toBe(expFlat.afterSpan);
    expect(flatAfter.teamPixelPct).toBe(expFlat.afterTeamPct);

    // Storefront Vendor Archetype Presets & 30-Day Solvency Stress-Test (engine #31)
    const sfSec = FIXTURE.storefrontPresetsAndSolvency;
    let sfPort: Record<string, unknown> = {
      venue: "Pallas Outpost",
      area: "neighborhood.pallas_outpost",
      refinery: { operator: "alloy_foundry" },
      orgs: [{ id: "alloy_foundry", name: "Alloy Foundry", capital_major: 600000, faction: "freeport" }],
      vendors: [],
    };
    for (const pid of sfSec.presets as StorefrontVendorPresetId[]) {
      sfPort = stampStorefrontVendorPreset(sfPort, pid, "pallas_port").nextDef;
    }
    const sfEcon = analyzePortStorefrontEconomics(sfPort, []);
    expect(sfEcon.vendors).toHaveLength(sfSec.expectedAllFour.vendorCount);
    expect(sfEcon.totalWarnings).toBe(sfSec.expectedAllFour.totalWarnings);
    expect(sfEcon.samePortArbitrageGoods).toHaveLength(0);
    expect(sfEcon.totalStockValuationCr).toBe(sfSec.expectedAllFour.totalStockValuationCr);
    expect(sfEcon.totalBidLiabilityCr).toBe(sfSec.expectedAllFour.totalBidLiabilityCr);
    expect(sfEcon.totalDailyMillProfitCr).toBe(sfSec.expectedAllFour.totalDailyMillProfitCr);

    const sfSolv50 = simulatePortSolvencyStress(sfPort, [], 30, 50);
    expect(sfSolv50.solvencyHealthScore).toBe(sfSec.expectedAllFour.solvency50.solvencyHealthScore);
    expect(sfSolv50.healthyVendorCount).toBe(sfSec.expectedAllFour.solvency50.healthyVendorCount);
    expect(sfSolv50.stockoutVendorCount).toBe(sfSec.expectedAllFour.solvency50.stockoutVendorCount);
    expect(sfSolv50.insolventVendorCount).toBe(sfSec.expectedAllFour.solvency50.insolventVendorCount);
    expect(sfSolv50.totalNetDailyCashflowCr).toBe(sfSec.expectedAllFour.solvency50.totalNetDailyCashflowCr);
    expect(sfSolv50.totalProjectedEndingCapitalCr).toBe(sfSec.expectedAllFour.solvency50.totalProjectedEndingCapitalCr);

    const dupStamp = stampStorefrontVendorPreset(sfPort, "water_chandlery", "pallas_port");
    expect(dupStamp.createdOrgId).toBe(sfSec.expectedAllFour.duplicateOrgId);

    let distressedPort: Record<string, unknown> = {
      venue: "Thin Hub",
      area: "neighborhood.thin_hub",
      orgs: [{ id: "thin_buyer", name: "Thin Buyer", capital_major: 10000, faction: "freeport" }],
      vendors: [
        {
          org: "thin_buyer",
          storefront: "neighborhood.thin_hub.item.thin",
          stock: [],
          asks: [],
          bids: [
            {
              good: "structural_alloys",
              price_major: 500,
              intake: 60,
              boards: ["exchange"],
              refresh: { per_ic_day: 10, cap: 60 },
            },
          ],
        },
      ],
    };
    const dist50 = simulatePortSolvencyStress(distressedPort, [], 30, 50);
    expect(dist50.vendors[0]?.daysToInsolvency).toBe(sfSec.expectedDistressed.at50InsolvencyDay);
    expect(dist50.vendors[0]?.projectedEndingCapitalCr).toBe(sfSec.expectedDistressed.at50EndingCapitalCr);

    distressedPort = stampStorefrontVendorPreset(distressedPort, "water_chandlery", "thin_hub").nextDef;
    const dist100 = simulatePortSolvencyStress(distressedPort, [], 30, 100);
    expect(dist100.solvencyHealthScore).toBe(sfSec.expectedDistressed.at100Score);
    expect(dist100.insolventVendorCount).toBe(sfSec.expectedDistressed.at100InsolventCount);
    expect(dist100.stockoutVendorCount).toBe(sfSec.expectedDistressed.at100StockoutCount);
    expect(dist100.vendors[0]?.daysToInsolvency).toBe(sfSec.expectedDistressed.at100ThinInsolvencyDay);
    expect(dist100.vendors[0]?.projectedEndingCapitalCr).toBe(sfSec.expectedDistressed.at100ThinEndingCapitalCr);
    expect(dist100.vendors[1]?.projectedEndingCapitalCr).toBe(sfSec.expectedDistressed.at100ChandleryEndingCapitalCr);
    expect(dist100.vendors[1]?.netDailyCashflowCr).toBe(sfSec.expectedDistressed.at100ChandleryNetDailyCr);
    expect(dist100.vendors[1]?.stockoutGoods).toEqual(sfSec.expectedDistressed.at100ChandleryStockouts);
    expect(dist100.totalNetDailyCashflowCr).toBe(sfSec.expectedDistressed.at100TotalNetDailyCashflowCr);
    expect(dist100.totalProjectedEndingCapitalCr).toBe(sfSec.expectedDistressed.at100TotalProjectedEndingCapitalCr);

    // Ammunition, Core & Power Plant Presets + Kernel Kill-Shot Matrix (engine #32)
    const bpSec = FIXTURE.ammoPowerPlantPresetsAndKillMatrix;
    for (const ap of bpSec.ammoPresets as Array<{
      id: AmmunitionPresetId;
      isBeam: boolean;
      effectiveArmorDamage: number;
      totalLoadDamage: number;
      drone: { breach: number; kill: number; killsPerLoad: number; killLoadPct: number };
      tankFront: { breach: number; kill: number; killsPerLoad: number; killLoadPct: number };
      heavyFront: { breach: number; kill: number; killsPerLoad: number; killLoadPct: number };
    }>) {
      const a = analyzeAmmunition(buildAmmunitionPresetPatch(ap.id));
      expect(a.warnings, `ammo=${ap.id} warnings`).toHaveLength(0);
      expect(a.isBeam, `ammo=${ap.id} beam`).toBe(ap.isBeam);
      expect(a.effectiveArmorDamage, `ammo=${ap.id} effDmg`).toBe(ap.effectiveArmorDamage);
      expect(a.totalLoadDamage, `ammo=${ap.id} totalLoad`).toBe(ap.totalLoadDamage);
      const drone = a.killMatrix.find((r) => r.targetLabel === "Drone Front");
      const tank = a.killMatrix.find((r) => r.targetLabel === "Tank Front");
      const heavy = a.killMatrix.find((r) => r.targetLabel === "Heavy Front");
      expect(drone?.roundsToBreach).toBe(ap.drone.breach);
      expect(drone?.roundsToKill).toBe(ap.drone.kill);
      expect(drone?.killsPerLoad).toBe(ap.drone.killsPerLoad);
      expect(drone?.killLoadPct).toBe(ap.drone.killLoadPct);
      expect(tank?.roundsToBreach).toBe(ap.tankFront.breach);
      expect(tank?.roundsToKill).toBe(ap.tankFront.kill);
      expect(tank?.killsPerLoad).toBe(ap.tankFront.killsPerLoad);
      expect(tank?.killLoadPct).toBe(ap.tankFront.killLoadPct);
      expect(heavy?.roundsToBreach).toBe(ap.heavyFront.breach);
      expect(heavy?.roundsToKill).toBe(ap.heavyFront.kill);
      expect(heavy?.killsPerLoad).toBe(ap.heavyFront.killsPerLoad);
      expect(heavy?.killLoadPct).toBe(ap.heavyFront.killLoadPct);
    }

    const weakBeam = analyzeAmmunition({
      label: "weak beam",
      damage: bpSec.weakBeam.damage,
      penetration_class: "beam",
      count_per_load: 100,
    });
    expect(weakBeam.effectiveArmorDamage).toBe(bpSec.weakBeam.effectiveArmorDamage);
    expect(weakBeam.warnings).toHaveLength(bpSec.weakBeam.warningCount);
    expect(weakBeam.killMatrix[0]?.cannotBreach).toBe(bpSec.weakBeam.cannotBreach);

    for (const pp of bpSec.plantPresets as Array<{
      id: PowerPlantPresetId;
      massKg: number;
      sizeTier: string;
      fittingHullCount: number;
      dronePct: number;
      tankPct: number;
    }>) {
      const pl = analyzePowerPlant(buildPowerPlantPresetPatch(pp.id));
      expect(pl.warnings, `plant=${pp.id} warnings`).toHaveLength(0);
      expect(pl.massKg).toBe(pp.massKg);
      expect(pl.sizeTier).toBe(pp.sizeTier);
      expect(pl.fittingHullCount).toBe(pp.fittingHullCount);
      expect(pl.hullFits.find((h) => h.hullLabel === "Recon Drone")?.massPct).toBe(pp.dronePct);
      expect(pl.hullFits.find((h) => h.hullLabel === "Line Tank")?.massPct).toBe(pp.tankPct);
    }

    for (const cp of bpSec.corePresets as Array<{
      id: ComputeCorePresetId;
      coreClass: string;
      governed: boolean;
      opsPerThink: number;
    }>) {
      const c = analyzeComputeCore(buildComputeCorePresetPatch(cp.id));
      expect(c.spec.coreClass).toBe(cp.coreClass);
      expect(c.governed).toBe(cp.governed);
      expect(c.spec.opsPerThink).toBe(cp.opsPerThink);
    }

    // Industry Recipe Archetype Presets & Supply-Chain Bottleneck Balancer (engine #33)
    const indSec = FIXTURE.industryPresetsAndSupplyBalancer;
    const indGoods: GoodCatalogEntry[] = [
      { id: "metal_ore", label: "Metal ore", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 70 },
      { id: "metals", label: "Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
      { id: "structural_alloys", label: "Structural alloys", family: "structural_alloys", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
      { id: "industrial_parts", label: "Industrial parts", family: "industrial_parts", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
      { id: "carbon_ore", label: "Carbon ore", family: "carbon_feedstock", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 50 },
      { id: "volatiles", label: "Volatiles", family: "volatiles", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 100 },
      { id: "ammo_he_105", label: "105mm HE", family: "munitions", class: "trade", ledger_unit: "round", quote_unit: "round", stowage: "stow.bulk", measures: {}, reference_major: 150 },
      { id: "tacsim.part.weapon.cannon_105", label: "105mm Cannon", family: "parts", class: "part", ledger_unit: "each", quote_unit: "each", stowage: "stow.bulk", measures: {}, reference_major: 28000 },
    ];
    let indPack: JsonValue = {
      manifest: { id: "tacsim.pack.recipes", version: 1, kind: "rules_definition" },
      entries: {},
    };
    for (const pid of indSec.presets as IndustryRecipePresetId[]) {
      indPack = stampIndustryRecipePreset(indPack, pid).doc;
    }
    const indAud = auditIndustryPack(indPack, indGoods);
    expect(indAud.recipeCount).toBe(indSec.expectedAllFour.recipeCount);
    expect(indAud.errorCount).toBe(0);
    expect(indAud.warningCount).toBe(0);
    expect(indAud.balanceScore).toBe(indSec.expectedAllFour.balanceScore);
    expect(indAud.medianCrPerHour).toBe(indSec.expectedAllFour.medianCrPerHour);
    expect(stampIndustryRecipePreset(indPack, "ore_milling").createdRecipeId).toBe(
      indSec.expectedAllFour.duplicateRecipeId,
    );

    const indFlow = analyzeSupplyChainBottlenecks(indPack);
    expect(indFlow.bottleneckCount).toBe(indSec.expectedAllFour.bottleneckCount);
    expect(indFlow.balancedChainScore).toBe(indSec.expectedAllFour.balancedChainScore);
    expect(indFlow.intermediates.find((r) => r.commodity === "metals")?.coveragePct).toBe(
      indSec.expectedAllFour.metalsCoveragePct,
    );
    expect(indFlow.intermediates.find((r) => r.commodity === "structural_alloys")?.coveragePct).toBe(
      indSec.expectedAllFour.alloysCoveragePct,
    );

    const bnPack: JsonValue = {
      manifest: { id: "tacsim.pack.bn", version: 1, kind: "rules_definition" },
      entries: {
        ore_milling: {
          kind: "recipe",
          def: {
            label: "Slow Milling",
            requires: ["tacsim.works"],
            work_units: 10,
            output_lots: "pooled",
            inputs: [{ commodity: "metal_ore", units: 10 }],
            outputs: [{ commodity: "metals", units: 4 }],
          },
        },
        alloy_smelting: {
          kind: "recipe",
          def: {
            label: "Fast Smelting",
            requires: ["tacsim.works"],
            work_units: 1,
            output_lots: "pooled",
            inputs: [
              { commodity: "metals", units: 5 },
              { commodity: "carbon_ore", units: 2 },
            ],
            outputs: [{ commodity: "structural_alloys", units: 4 }],
          },
        },
      },
    };
    const bnBefore = analyzeSupplyChainBottlenecks(bnPack);
    expect(bnBefore.bottleneckCount).toBe(indSec.expectedBottleneckHeal.beforeBottleneckCount);
    expect(bnBefore.worstBottleneckCommodity).toBe(indSec.expectedBottleneckHeal.beforeWorstCommodity);
    expect(bnBefore.balancedChainScore).toBe(indSec.expectedBottleneckHeal.beforeChainScore);
    expect(bnBefore.intermediates[0]?.coveragePct).toBe(indSec.expectedBottleneckHeal.beforeMetalsCoveragePct);

    // Workshop Tariff Presets, Fleet Refit Estimator & Cab Auto-Assign (engine #34)
    const wkSec = FIXTURE.workshopTariffPresetsAndRefitEstimator;
    const baseTariffDoc: JsonValue = { version: 1, tariff: {} };
    for (const tp of wkSec.tariffPresets as Array<{
      id: WorkshopTariffPresetId;
      refitMaxCr: number;
      tankBaseBillCr: number;
      tankDurationHours: number;
    }>) {
      const nextT = applyWorkshopTariffPreset(baseTariffDoc, tp.id);
      const audT = auditWorkshopTariff(nextT);
      expect(audT.errorCount, `tariff=${tp.id} errs`).toBe(0);
      expect(audT.exceedsBayCeiling, `tariff=${tp.id} ceil`).toBe(false);
      expect(audT.refitMaxCr, `tariff=${tp.id} refitMax`).toBe(tp.refitMaxCr);
      expect(audT.estimates[0]?.baseBillCr, `tariff=${tp.id} tankBill`).toBe(tp.tankBaseBillCr);
      expect(audT.estimates[0]?.baseDurationHours, `tariff=${tp.id} tankDur`).toBe(tp.tankDurationHours);
    }

    const freeportDoc = applyWorkshopTariffPreset(baseTariffDoc, "freeport_standard");
    const lanceBill = estimateFleetRefitBill(freeportDoc, {
      structuralPoints: 150,
      rebuiltSections: 1,
      repairedComponents: 1,
      replacedComponents: 1,
      ammoRounds: 40,
      rearmOps: 1,
      operatorMultiplierPermille: 1200,
      fleetSize: 4,
      berthCount: 2,
    });
    expect(lanceBill.baseUnitBillCr).toBe(wkSec.lanceEstimate.baseUnitBillCr);
    expect(lanceBill.scaledUnitBillCr).toBe(wkSec.lanceEstimate.scaledUnitBillCr);
    expect(lanceBill.clampedMultiplierPermille).toBe(wkSec.lanceEstimate.clampedMultiplierPermille);
    expect(lanceBill.wasClamped).toBe(wkSec.lanceEstimate.wasClamped);
    expect(lanceBill.unitDurationHours).toBe(wkSec.lanceEstimate.unitDurationHours);
    expect(lanceBill.fleetTotalBillCr).toBe(wkSec.lanceEstimate.fleetTotalBillCr);
    expect(lanceBill.fleetWallHours).toBe(wkSec.lanceEstimate.fleetWallHours);
    expect(lanceBill.withinBayCeiling).toBe(true);

    const overMultBill = estimateFleetRefitBill(freeportDoc, {
      structuralPoints: 150,
      rebuiltSections: 1,
      repairedComponents: 1,
      replacedComponents: 1,
      ammoRounds: 40,
      rearmOps: 1,
      operatorMultiplierPermille: 3000,
      fleetSize: 4,
      berthCount: 2,
    });
    expect(overMultBill.wasClamped).toBe(true);
    expect(overMultBill.clampedMultiplierPermille).toBe(2000);
    expect(overMultBill.scaledUnitBillCr).toBe(wkSec.lanceEstimate.clampedOverMaxUnitBillCr);
    expect(overMultBill.fleetTotalBillCr).toBe(wkSec.lanceEstimate.clampedOverMaxFleetBillCr);

    const cabDoc: JsonValue = {
      version: 1,
      templates: {
        armour_cab: { applies: ["tacsim.unit.line_tank"], logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 } },
        walker_cab: { applies: ["tacsim.unit.biped_mk1"], logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 } },
      },
    };
    const cabUnits = [
      { unit_id: "tacsim.unit.line_tank", label: "Line tank", is_ship: false },
      { unit_id: "tacsim.unit.heavy_mk1", label: "Heavy tank", is_ship: false },
      { unit_id: "tacsim.unit.biped_mk1", label: "Biped Mk1", is_ship: false },
      { unit_id: "tacsim.unit.biped_mk2", label: "Biped Mk2", is_ship: false },
      { unit_id: "tacsim.unit.drone_mk1", label: "Drone Mk1", is_ship: false },
    ] as unknown as ReturnType<typeof emptyCatalog>["units"];
    const cabBefore = auditCabTemplates(cabDoc, cabUnits);
    expect(cabBefore.uncoveredGroundUnits).toHaveLength(wkSec.cabAutoAssign.beforeUncovered);
    const cabAssigned = autoAssignUncoveredCabUnits(cabDoc, cabUnits);
    expect(cabAssigned.assignedCount).toBe(wkSec.cabAutoAssign.assignedCount);
    const cabAfter = auditCabTemplates(cabAssigned.doc, cabUnits);
    expect(cabAfter.uncoveredGroundUnits).toHaveLength(wkSec.cabAutoAssign.afterUncovered);
    expect(cabAfter.errorCount).toBe(0);
    expect(cabAfter.warnCount).toBe(0);
    expect(cabAfter.rows.find((r) => r.templateKey === "armour_cab")?.unitCount).toBe(wkSec.cabAutoAssign.armourUnitCount);
    expect(cabAfter.rows.find((r) => r.templateKey === "walker_cab")?.unitCount).toBe(wkSec.cabAutoAssign.walkerUnitCount);

    // Sensor / EW Archetype Presets & Terrain Jamming Envelope Simulator (engine #35)
    const ewSec = FIXTURE.sensorEwPresetsAndEnvelope;
    const sensorSeed: JsonValue = {
      manifest: { id: "tacsim.pack.sensor", version: 1, kind: "rules_definition" },
      entries: { s: { kind: "sensor", def: {} } },
    };
    const presetDefs: Record<string, JsonValue> = {};
    for (const pid of ["visual_mk1", "thermal_mk1", "ecm_mk1", "eccm_mk1"] as SensorEwPresetId[]) {
      const applied = applySensorEwPreset(sensorSeed, "s", pid) as {
        entries: { s: { def: JsonValue } };
      };
      presetDefs[pid] = applied.entries.s.def;
      const rep = analyzeSensorEwMatrix(applied.entries.s.def);
      expect(rep.errorCount, `sensor=${pid} errs`).toBe(0);
      expect(rep.warnCount, `sensor=${pid} warns`).toBe(0);
    }

    const vClear = simulateSensorDetectionEnvelope(presetDefs.visual_mk1!, 0, false);
    expect(vClear.effectiveSigPermille).toBe(ewSec.visualClear.effectiveSigPermille);
    expect(vClear.attenuationBudget).toBe(ewSec.visualClear.attenuationBudget);
    expect(vClear.piercedCoverCount).toBe(ewSec.visualClear.piercedCoverCount);
    expect(vClear.rows.find((r) => r.terrain === "ground")?.stoppedRangeM).toBe(ewSec.visualClear.groundStoppedM);
    expect(vClear.rows.find((r) => r.terrain === "woods_heavy")?.stoppedRangeM).toBe(ewSec.visualClear.heavyWoodsStoppedM);

    const vJam1 = simulateSensorDetectionEnvelope(presetDefs.visual_mk1!, 1, false);
    expect(vJam1.effectiveSigPermille).toBe(ewSec.visualJam1.effectiveSigPermille);
    expect(vJam1.attenuationBudget).toBe(ewSec.visualJam1.attenuationBudget);
    expect(vJam1.piercedCoverCount).toBe(ewSec.visualJam1.piercedCoverCount);
    expect(vJam1.rows.find((r) => r.terrain === "ground")?.stoppedRangeM).toBe(ewSec.visualJam1.groundStoppedM);
    expect(vJam1.rows.find((r) => r.terrain === "woods_light")?.piercesCover).toBe(ewSec.visualJam1.lightWoodsPierced);

    const vJam1F = simulateSensorDetectionEnvelope(presetDefs.visual_mk1!, 1, true);
    expect(vJam1F.effectiveSigPermille).toBe(ewSec.visualJam1Filter.effectiveSigPermille);
    expect(vJam1F.attenuationBudget).toBe(ewSec.visualJam1Filter.attenuationBudget);
    expect(vJam1F.piercedCoverCount).toBe(ewSec.visualJam1Filter.piercedCoverCount);
    expect(vJam1F.rows.find((r) => r.terrain === "ground")?.stoppedRangeM).toBe(ewSec.visualJam1Filter.groundStoppedM);
    expect(vJam1F.rows.find((r) => r.terrain === "woods_light")?.piercesCover).toBe(ewSec.visualJam1Filter.lightWoodsPierced);

    const tClear = simulateSensorDetectionEnvelope(presetDefs.thermal_mk1!, 0, false);
    expect(tClear.attenuationBudget).toBe(ewSec.thermalClear.attenuationBudget);
    expect(tClear.piercedCoverCount).toBe(ewSec.thermalClear.piercedCoverCount);
    expect(tClear.rows.find((r) => r.terrain === "ground")?.stoppedRangeM).toBe(ewSec.thermalClear.groundStoppedM);
    expect(tClear.rows.find((r) => r.terrain === "woods_heavy")?.stoppedRangeM).toBe(ewSec.thermalClear.heavyWoodsStoppedM);

    const tJam1 = simulateSensorDetectionEnvelope(presetDefs.thermal_mk1!, 1, false);
    expect(tJam1.attenuationBudget).toBe(ewSec.thermalJam1.attenuationBudget);
    expect(tJam1.piercedCoverCount).toBe(ewSec.thermalJam1.piercedCoverCount);
    expect(tJam1.rows.find((r) => r.terrain === "ground")?.stoppedRangeM).toBe(ewSec.thermalJam1.groundStoppedM);
    expect(tJam1.rows.find((r) => r.terrain === "rubble")?.piercesCover).toBe(ewSec.thermalJam1.rubblePierced);

    const ecm2F = simulateSensorDetectionEnvelope(presetDefs.ecm_mk1!, 2, true);
    expect(ecm2F.effectiveSigPermille).toBe(ewSec.ecmJam2Filter.effectiveSigPermille);
    expect(ecm2F.attenuationBudget).toBe(ewSec.ecmJam2Filter.attenuationBudget);
    expect(ecm2F.piercedCoverCount).toBe(ewSec.ecmJam2Filter.piercedCoverCount);
    expect(ecm2F.rows.find((r) => r.terrain === "ground")?.stoppedRangeM).toBe(ewSec.ecmJam2Filter.groundStoppedM);

    const eccm1F = simulateSensorDetectionEnvelope(presetDefs.eccm_mk1!, 1, true);
    expect(eccm1F.effectiveSigPermille).toBe(ewSec.eccmJam1Filter.effectiveSigPermille);
    expect(eccm1F.attenuationBudget).toBe(ewSec.eccmJam1Filter.attenuationBudget);
    expect(eccm1F.piercedCoverCount).toBe(ewSec.eccmJam1Filter.piercedCoverCount);
    expect(eccm1F.rows.find((r) => r.terrain === "ground")?.stoppedRangeM).toBe(ewSec.eccmJam1Filter.groundStoppedM);

    // Space Mount & Space Fit Presets + Salvo Interception Simulator (engine #36)
    const spmSec = FIXTURE.spaceMountFitPresetsAndSalvoSim;
    const mountSeed: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1, kind: "rules_definition" },
      entries: { m: { kind: "space_mount", def: {} } },
    };
    for (const mp of spmSec.mountPresets as Array<{
      id: SpaceMountPresetId;
      familyKind: string;
      sustainedDpm: number;
      maxRangeKm: number;
    }>) {
      const applied = applySpaceMountPreset(mountSeed, "m", mp.id) as {
        entries: { m: { def: JsonValue } };
      };
      const rep = analyzeSpaceMountBallistics(applied.entries.m.def);
      expect(rep.errorCount, `mount=${mp.id} errs`).toBe(0);
      expect(rep.warnCount, `mount=${mp.id} warns`).toBe(0);
      expect(rep.familyKind).toBe(mp.familyKind);
      expect(rep.sustainedDpm).toBe(mp.sustainedDpm);
      expect(rep.maxRangeKm).toBe(mp.maxRangeKm);
    }

    const fitSeed: JsonValue = {
      manifest: { id: "tacsim.pack.space_fits", version: 1, kind: "rules_definition" },
      entries: { f: { kind: "space_fit", def: {} } },
    };
    const fitDefs: Record<string, JsonValue> = {};
    for (const fp of spmSec.fitPresets as Array<{
      id: SpaceFitPresetId;
      mountCount: number;
      screenRating: string;
      screenCapacity: number;
      readinessScore: number;
    }>) {
      const applied = applySpaceFitPreset(fitSeed, "f", fp.id) as {
        entries: { f: { def: JsonValue } };
      };
      fitDefs[fp.id] = applied.entries.f.def;
      const aud = analyzeSpaceFit(applied.entries.f.def);
      expect(aud.findings, `fit=${fp.id} findings`).toHaveLength(0);
      expect(aud.mountCount).toBe(fp.mountCount);
      expect(aud.screenRating).toBe(fp.screenRating);
      expect(aud.screenCapacity).toBe(fp.screenCapacity);
      expect(aud.readinessScore).toBe(fp.readinessScore);
    }

    for (const sc of spmSec.salvoChecks as Array<{
      fitId: string;
      incoming: number;
      useDecoy: boolean;
      leakers: number;
      leakerDamage: number;
      interceptPct: number;
      verdict: string;
    }>) {
      const sim = simulateSalvoInterception(fitDefs[sc.fitId]!, sc.incoming, sc.useDecoy);
      expect(sim.leakers, `salvo=${sc.fitId}/${sc.incoming}/${sc.useDecoy}`).toBe(sc.leakers);
      expect(sim.leakerDamage).toBe(sc.leakerDamage);
      expect(sim.interceptPct).toBe(sc.interceptPct);
      expect(sim.verdict).toBe(sc.verdict);
    }

    // Relay Failover Resilience Simulator, Redundancy Ring Hardener & Service SLA Presets (engine #37)
    const relSec = FIXTURE.relayFailoverAndServicePresets;
    const starDef: Record<string, unknown> = {
      operator_name: "Malapert Exchange",
      nodes: {
        ceres: { label: "Ceres", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
        kirkwood: { label: "Kirkwood", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
        malapert: { label: "Malapert", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
        mercury: { label: "Mercury", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
        phobos: { label: "Phobos", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
      },
      pairs: {
        luna_ceres: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lc.a", node: "malapert" }, { id: "lc.b", node: "ceres" }] },
        luna_kirkwood: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lk.a", node: "malapert" }, { id: "lk.b", node: "kirkwood" }] },
        luna_mercury: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lm.a", node: "malapert" }, { id: "lm.b", node: "mercury" }] },
        luna_phobos: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lp.a", node: "malapert" }, { id: "lp.b", node: "phobos" }] },
      },
    };
    const beforeFail = simulateRelayFailover(starDef, "ceres");
    expect(beforeFail.worstCaseNodeId).toBe(relSec.starBefore.worstCaseNodeId);
    expect(beforeFail.worstPairRetentionPct).toBe(relSec.starBefore.worstPairRetentionPct);
    expect(beforeFail.worstBandwidthRetentionPct).toBe(relSec.starBefore.worstBandwidthRetentionPct);
    expect(beforeFail.resilienceScore).toBe(relSec.starBefore.resilienceScore);
    expect(beforeFail.scenarios.find((s) => s.failedNodeId === "malapert")?.isolatedSurvivors).toBe(
      relSec.starBefore.malapertIsolatedSurvivors,
    );
    expect(beforeFail.selectedScenario?.pairRetentionPct).toBe(relSec.starBefore.ceresPairRetentionPct);
    expect(beforeFail.selectedScenario?.bandwidthRetentionPct).toBe(relSec.starBefore.ceresBandwidthRetentionPct);

    const hardened = hardenRelayRedundancy(starDef);
    expect(hardened.addedPairs).toBe(relSec.starHardened.addedPairs);
    const hardenedNet = analyzeRelayNetwork(hardened.def);
    expect(hardenedNet.warnings).toHaveLength(0);
    expect(hardenedNet.totalBandwidth).toBe(relSec.starHardened.totalBandwidth);
    const afterFail = simulateRelayFailover(hardened.def, "ceres");
    expect(afterFail.worstCaseNodeId).toBe(relSec.starHardened.worstCaseNodeId);
    expect(afterFail.worstPairRetentionPct).toBe(relSec.starHardened.worstPairRetentionPct);
    expect(afterFail.worstBandwidthRetentionPct).toBe(relSec.starHardened.worstBandwidthRetentionPct);
    expect(afterFail.resilienceScore).toBe(relSec.starHardened.resilienceScore);
    expect(afterFail.selectedScenario?.bandwidthRetentionPct).toBe(relSec.starHardened.ceresBandwidthRetentionPct);
    expect(hardenRelayRedundancy(hardened.def).addedPairs).toBe(0);

    const svcSeed: JsonValue = { policy: {}, retail: {}, billing: { tariff: {}, governments: [] } };
    for (const sp of relSec.servicePresets as Array<{
      id: string;
      burstBytesCap: number;
      dailyRetailRevenueCr: number;
    }>) {
      const applied = applyRelayServicePreset(svcSeed, sp.id);
      const sla = auditRelayServiceSla(applied);
      expect(sla.findings, `svc=${sp.id} findings`).toHaveLength(0);
      expect(sla.slaScore).toBe(100);
      expect(sla.burstBytesCap).toBe(sp.burstBytesCap);
      const thr = estimateRelayDailyThroughput(applied, 100, 1024, 25);
      expect(thr.dailyRetailRevenueCr).toBe(sp.dailyRetailRevenueCr);
    }

    // Mining Tool Role Presets, Doc 20 Full-Shift Sortie Optimizer & Resource Table Presets (engine #38)
    const minSec = FIXTURE.miningToolPresetsAndShiftYield;
    const toolSeed: JsonValue = { version: 1, id: "tacsim.tool.custom", label: "Custom tool", role: {} };
    const toolDocs: Record<string, JsonValue> = {};
    for (const pid of minSec.allPresetIds as string[]) {
      const applied = applyMiningToolPreset(toolSeed, pid);
      toolDocs[pid] = applied;
      const aud = analyzeToolSortie(applied);
      expect(aud.findings, `tool=${pid} findings`).toHaveLength(0);
    }
    for (const sc of minSec.shiftChecks as Array<{
      presetId: string;
      shiftHours: number;
      siteDistanceKm: number;
      richness: MiningRichness;
      reachable: boolean;
      cyclesPerSortie: number;
      bayTurnaroundMin: number;
      sortieCycleMin: number;
      sortiesPerShift: number;
      totalTonnes: number;
      tonnesPerHour: number;
      grossRevenueCr: number;
      limitingFactor: string;
    }>) {
      const sim = simulateMiningShift(toolDocs[sc.presetId]!, {
        shiftHours: sc.shiftHours,
        siteDistanceKm: sc.siteDistanceKm,
        richness: sc.richness,
      });
      expect(sim.reachable, `shift=${sc.presetId} reachable`).toBe(sc.reachable);
      expect(sim.cyclesPerSortie).toBe(sc.cyclesPerSortie);
      expect(sim.bayTurnaroundMin).toBe(sc.bayTurnaroundMin);
      expect(sim.sortieCycleMin).toBe(sc.sortieCycleMin);
      expect(sim.sortiesPerShift).toBe(sc.sortiesPerShift);
      expect(sim.totalTonnes).toBe(sc.totalTonnes);
      expect(sim.tonnesPerHour).toBe(sc.tonnesPerHour);
      expect(sim.grossRevenueCr).toBe(sc.grossRevenueCr);
      expect(sim.limitingFactor).toBe(sc.limitingFactor);
    }
    let resDoc: JsonValue = { version: 1, resources: [] };
    for (const rs of minSec.resourceStampSequence as Array<{
      presetId: string;
      expectedId: string;
      expectedCode: string;
    }>) {
      const stamped = stampResourcePreset(resDoc, rs.presetId);
      expect(stamped.createdId).toBe(rs.expectedId);
      expect(stamped.createdCode).toBe(rs.expectedCode);
      resDoc = stamped.doc;
    }
    const resGoods: GoodCatalogEntry[] = [
      { id: "metals", label: "Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
      { id: "structural_alloys", label: "Alloys", family: "structural_alloys", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
      { id: "industrial_parts", label: "Parts", family: "industrial_parts", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
    ];
    const resAud = auditResourceTable(resDoc, resGoods);
    expect(resAud.findings).toHaveLength(0);
    expect(resAud.coveredFamilyCount).toBe(4);

    // Goods Catalog Archetype Presets & Mixed-Hold Cube-Out vs Weigh-Out Cargo Planner (engine #39)
    const gSec = FIXTURE.goodsPresetsAndHoldPlanner;
    let gDoc: JsonValue = { version: 10, goods: [] };
    for (const gs of gSec.stampSequence as Array<{ presetId: string; expectedId: string }>) {
      const stamped = stampGoodPreset(gDoc, gs.presetId);
      expect(stamped.createdId).toBe(gs.expectedId);
      gDoc = stamped.doc;
    }
    const gAud = auditGoodsCatalog(gDoc);
    expect(gAud.findings).toHaveLength(0);
    expect(gAud.economyScore).toBe(100);

    const mixDoc: JsonValue = {
      version: 10,
      goods: [
        { id: "metals", label: "Metals", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 400 }, reference_major: 200 },
        { id: "volatiles", label: "Water ice", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1400 }, reference_major: 100 },
        { id: "structural_alloys", label: "Structural alloys", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 300 }, reference_major: 400 },
        { id: "instrument_boards", label: "Instrument boards", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 2550 }, reference_major: 900 },
        { id: "cobalt_ore", label: "Cobalt ore", class: "trade", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 600 }, reference_major: 80 },
      ],
    };
    const checkPlan = (
      hullId: "dray" | "dray_p",
      exp: typeof gSec.drayPlan,
    ) => {
      const plan = planMixedHoldCargo(mixDoc, hullId);
      expect(plan.eligibleCount, `${hullId} eligible`).toBe(exp.eligibleCount);
      expect(plan.weighOutCount).toBe(exp.weighOutCount);
      expect(plan.cubeOutCount).toBe(exp.cubeOutCount);
      expect(plan.bestSingle?.goodId).toBe(exp.bestSingleGoodId);
      expect(plan.bestSingle?.units).toBe(exp.bestSingleUnits);
      expect(plan.bestSingle?.holdValueCr).toBe(exp.bestSingleHoldValueCr);
      expect(plan.bestSingle?.massFillPct).toBe(exp.bestSingleMassFillPct);
      expect(plan.bestSingle?.volumeFillPct).toBe(exp.bestSingleVolumeFillPct);
      expect(plan.bestCoLoad?.denseGoodId).toBe(exp.coDenseGoodId);
      expect(plan.bestCoLoad?.denseUnits).toBe(exp.coDenseUnits);
      expect(plan.bestCoLoad?.bulkyGoodId).toBe(exp.coBulkyGoodId);
      expect(plan.bestCoLoad?.bulkyUnits).toBe(exp.coBulkyUnits);
      expect(plan.bestCoLoad?.totalValueCr).toBe(exp.coTotalValueCr);
      expect(plan.bestCoLoad?.massFillPct).toBe(exp.coMassFillPct);
      expect(plan.bestCoLoad?.volumeFillPct).toBe(exp.coVolumeFillPct);
      expect(plan.bestCoLoad?.valueLiftCr).toBe(exp.coValueLiftCr);
      expect(plan.bestCoLoad?.valueLiftPct).toBe(exp.coValueLiftPct);
    };
    checkPlan("dray", gSec.drayPlan);
    checkPlan("dray_p", gSec.drayPPlan);

    // Shipyard Hull Layup Stamps, Multi-Slipway Queue Scheduler & Resolution Curve Presets (engine #40)
    const hrSec = FIXTURE.hullLayupQueueAndResolutionPresets;
    let hullDoc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3, kind: "rules_definition" },
      entries: {},
    };
    for (const hs of hrSec.hullStampSequence as Array<{ presetId: string; expectedId: string }>) {
      const stamped = stampHullLayupPreset(hullDoc, hs.presetId);
      expect(stamped.createdId).toBe(hs.expectedId);
      hullDoc = stamped.doc;
    }
    const hullAud = auditHullLayupPack(hullDoc);
    expect(hullAud.findings).toHaveLength(0);
    expect(hullAud.healthScore).toBe(100);

    const qA = scheduleShipyardQueue(hullDoc, 2, 1);
    expect(qA.totalHulls).toBe(hrSec.queue2Std1Hvy.totalHulls);
    expect(qA.standardHulls).toBe(hrSec.queue2Std1Hvy.standardHulls);
    expect(qA.heavyHulls).toBe(hrSec.queue2Std1Hvy.heavyHulls);
    expect(qA.standardMakespanHours).toBe(hrSec.queue2Std1Hvy.standardMakespanHours);
    expect(qA.standardMakespanDays).toBe(hrSec.queue2Std1Hvy.standardMakespanDays);
    expect(qA.heavyMakespanHours).toBe(hrSec.queue2Std1Hvy.heavyMakespanHours);
    expect(qA.heavyMakespanDays).toBe(hrSec.queue2Std1Hvy.heavyMakespanDays);
    expect(qA.fleetMakespanHours).toBe(hrSec.queue2Std1Hvy.fleetMakespanHours);
    expect(qA.fleetMakespanDays).toBe(hrSec.queue2Std1Hvy.fleetMakespanDays);
    expect(qA.bottleneckTier).toBe(hrSec.queue2Std1Hvy.bottleneckTier);
    expect(qA.totalAlloysT).toBe(hrSec.queue2Std1Hvy.totalAlloysT);
    expect(qA.totalFittingsT).toBe(hrSec.queue2Std1Hvy.totalFittingsT);

    const qB = scheduleShipyardQueue(hullDoc, 1, 2);
    expect(qB.standardMakespanHours).toBe(hrSec.queue1Std2Hvy.standardMakespanHours);
    expect(qB.standardMakespanDays).toBe(hrSec.queue1Std2Hvy.standardMakespanDays);
    expect(qB.heavyMakespanHours).toBe(hrSec.queue1Std2Hvy.heavyMakespanHours);
    expect(qB.heavyMakespanDays).toBe(hrSec.queue1Std2Hvy.heavyMakespanDays);
    expect(qB.fleetMakespanHours).toBe(hrSec.queue1Std2Hvy.fleetMakespanHours);
    expect(qB.fleetMakespanDays).toBe(hrSec.queue1Std2Hvy.fleetMakespanDays);
    expect(qB.bottleneckTier).toBe(hrSec.queue1Std2Hvy.bottleneckTier);

    for (const rp of hrSec.resolutionPresets as Array<{
      id: string;
      pMin: number;
      pMax: number;
      tank1KmHitPct: number;
      tank2KmHitPct: number;
    }>) {
      const patch = buildResolutionPresetPatch(rp.id);
      const res = analyzeResolution(patch);
      expect(res.warnings, `res=${rp.id} warnings`).toHaveLength(0);
      expect(res.pMin).toBe(rp.pMin);
      expect(res.pMax).toBe(rp.pMax);
      const refs = evaluateReferenceEngagements(res);
      expect(refs[1]?.hitChancePct).toBe(rp.tank1KmHitPct);
      expect(refs[2]?.hitChancePct).toBe(rp.tank2KmHitPct);
    }

    // Governed Hardware Presets, Monthly Fab Simulator, Recipe & Conduct Presets (engine #41)
    const ghSec = FIXTURE.governedHardwareAndConductPresets;
    const hwGoods: GoodCatalogEntry[] = [
      { id: "instrument_boards", label: "Instrument boards", family: "electronics", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 2550 }, reference_major: 900 },
      { id: "strategic_ore", label: "Strategic ore", family: "strategic_elements", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 600 }, reference_major: 600 },
    ];
    const hwSeed: JsonValue = {
      manifest: { id: "tacsim.pack.hardware", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.hardware.catalogue": { kind: "hardware_catalogue", def: {} },
        "tacsim.hardware.recipe": { kind: "hardware_recipe", def: {} },
      },
    };
    for (const hp of ghSec.hardwarePresets as Array<{
      id: string;
      utilPct: number;
      totalDiesProduced: number;
      fullLancesOutfitted: number;
      grossRevenueCr: number;
      materialSpendCr: number;
      integrationFeesCr: number;
      netFabProfitCr: number;
      blendedMarginPct: number;
      boardsUnits: number;
      oreUnits: number;
    }>) {
      const applied = applyGovernedHardwarePreset(hwSeed, "tacsim.hardware.catalogue", hp.id) as {
        entries: { "tacsim.hardware.catalogue": { def: Record<string, unknown> } };
      };
      const def = applied.entries["tacsim.hardware.catalogue"].def;
      const hw = analyzeGovernedHardware(def, hwGoods);
      expect(hw.warnings, `hw=${hp.id} warnings`).toHaveLength(0);
      const fab = simulateGovernedFabMonth(def, hwGoods, hp.utilPct);
      expect(fab.totalDiesProduced).toBe(hp.totalDiesProduced);
      expect(fab.fullLancesOutfitted).toBe(hp.fullLancesOutfitted);
      expect(fab.grossRevenueCr).toBe(hp.grossRevenueCr);
      expect(fab.materialSpendCr).toBe(hp.materialSpendCr);
      expect(fab.integrationFeesCr).toBe(hp.integrationFeesCr);
      expect(fab.netFabProfitCr).toBe(hp.netFabProfitCr);
      expect(fab.blendedMarginPct).toBe(hp.blendedMarginPct);
      expect(fab.feedstock.find((f) => f.good === "instrument_boards")?.totalUnits).toBe(hp.boardsUnits);
      expect(fab.feedstock.find((f) => f.good === "strategic_ore")?.totalUnits).toBe(hp.oreUnits);
    }

    for (const hrp of ghSec.recipePresets as Array<{
      id: string;
      process: string;
      workUnits: number[];
      scaleClass2: number;
      scaleClass3: number;
    }>) {
      const applied = applyHardwareRecipePreset(hwSeed, "tacsim.hardware.recipe", hrp.id) as {
        entries: { "tacsim.hardware.recipe": { def: Record<string, unknown> } };
      };
      const hr = analyzeHardwareRecipe(applied.entries["tacsim.hardware.recipe"].def);
      expect(hr.warnings, `hr=${hrp.id} warnings`).toHaveLength(0);
      expect(hr.process).toBe(hrp.process);
      expect(hr.workUnits).toEqual(hrp.workUnits);
      expect(hr.scaleClass2).toBe(hrp.scaleClass2);
      expect(hr.scaleClass3).toBe(hrp.scaleClass3);
    }

    const conductCatalog = {
      ...emptyCatalog(),
      units: [
        { unit_id: "tacsim.unit.line_tank", label: "Line tank", is_ship: false },
        { unit_id: "tacsim.unit.heavy_mk1", label: "Heavy tank", is_ship: false },
        { unit_id: "tacsim.unit.conduct_carrier", label: "Conduct carrier", is_ship: false },
      ],
      goods: [
        { id: "metals", label: "Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 400 }, reference_major: 200 },
        { id: "structural_alloys", label: "Alloys", family: "structural_alloys", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 300 }, reference_major: 400 },
        { id: "industrial_parts", label: "Parts", family: "industrial_parts", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 2300 }, reference_major: 400 },
      ],
    } as unknown as ReturnType<typeof emptyCatalog>;
    const conductSeed: JsonValue = { format: 1, name: "safe_conduct.ground.v1", ground: "tacsim.arena.proving_ground" };
    {
      const cp = ghSec.standardConvoy;
      const applied = applyStandardConvoy(conductSeed);
      const rep = analyzeProvingConduct(applied);
      const aud = auditProvingConduct(applied, conductCatalog);
      expect(rep.warnings).toHaveLength(0);
      expect(aud.findings).toHaveLength(0);
      expect(aud.conductScore).toBe(cp.conductScore);
      expect(rep.escortCount).toBe(cp.escortCount);
      expect(rep.transitCount).toBe(cp.transitCount);
      expect(rep.seeds).toHaveLength(cp.seedCount);
      expect(rep.maximumS).toBe(cp.maximumS);
    }

    // Space Picket Engagement Presets, Weapon-Range Intercept Simulator & Doctrine Manifest Class Presets (engine #42)
    const pmSec = FIXTURE.picketEngagementAndManifestClassPresets;
    const hex64 = "a".repeat(64);
    const picketSeed: JsonValue = {
      corvette: { commander: "Picket", unit: "tacsim.unit.corvette", doctrine: "p", doctrine_sha256: hex64, pos_m: [0, 0, 0], vel_mmps: [0, 0, 0] },
      raider: { commander: "Raider", unit: "tacsim.unit.raider_heavy", doctrine: "r", doctrine_sha256: hex64, pos_m: [100000, 0, 0], vel_mmps: [0, 0, 0] },
      interdictor: { commander: "Interdictor", unit: "tacsim.unit.corvette", doctrine: "i", doctrine_sha256: hex64, pos_m: [50000, 0, 0], vel_mmps: [0, 0, 0] },
      drone: { doctrine: "d", doctrine_sha256: hex64 },
    };
    for (const pp of pmSec.picketPresets as Array<{
      id: string;
      initialRangeKm: number;
      closingSpeedMs: number;
      closestApproachKm: number;
      timeToClosestApproachS: number;
      timeToTorpedoS: number;
      timeToLaserS: number;
      timeToPdS: number;
      verdict: string;
    }>) {
      const applied = applyPicketEngagementPreset(picketSeed, pp.id);
      const aud = auditPicketCast(applied);
      expect(aud.findings, `picket=${pp.id} findings`).toHaveLength(0);
      const sim = simulatePicketEngagement(applied, "raider");
      expect(sim.initialRangeKm).toBe(pp.initialRangeKm);
      expect(sim.closingSpeedMs).toBe(pp.closingSpeedMs);
      expect(sim.closestApproachKm).toBe(pp.closestApproachKm);
      expect(sim.timeToClosestApproachS).toBe(pp.timeToClosestApproachS);
      expect(sim.timeToTorpedoS).toBe(pp.timeToTorpedoS);
      expect(sim.timeToLaserS).toBe(pp.timeToLaserS);
      expect(sim.timeToPdS).toBe(pp.timeToPdS);
      expect(sim.verdict).toBe(pp.verdict);
    }

    const torpSim = simulatePicketEngagement(
      {
        corvette: { pos_m: [0, 0, 0], vel_mmps: [0, 0, 0] },
        raider: { pos_m: [300000, 200000, 0], vel_mmps: [-50000, 0, 0] },
      },
      "raider",
    );
    expect(torpSim.initialRangeKm).toBe(pmSec.torpedoDuelCheck.initialRangeKm);
    expect(torpSim.closingSpeedMs).toBe(pmSec.torpedoDuelCheck.closingSpeedMs);
    expect(torpSim.closestApproachKm).toBe(pmSec.torpedoDuelCheck.closestApproachKm);
    expect(torpSim.timeToClosestApproachS).toBe(pmSec.torpedoDuelCheck.timeToClosestApproachS);
    expect(torpSim.timeToTorpedoS).toBe(pmSec.torpedoDuelCheck.timeToTorpedoS);
    expect(torpSim.timeToLaserS).toBe(pmSec.torpedoDuelCheck.timeToLaserS);
    expect(torpSim.timeToPdS).toBe(pmSec.torpedoDuelCheck.timeToPdS);
    expect(torpSim.verdict).toBe(pmSec.torpedoDuelCheck.verdict);

    const noIntSim = simulatePicketEngagement(
      {
        corvette: { pos_m: [0, 0, 0], vel_mmps: [0, 0, 0] },
        raider: { pos_m: [300000, 0, 0], vel_mmps: [20000, 0, 0] },
      },
      "raider",
    );
    expect(noIntSim.initialRangeKm).toBe(pmSec.noInterceptCheck.initialRangeKm);
    expect(noIntSim.closingSpeedMs).toBe(pmSec.noInterceptCheck.closingSpeedMs);
    expect(noIntSim.closestApproachKm).toBe(pmSec.noInterceptCheck.closestApproachKm);
    expect(noIntSim.timeToClosestApproachS).toBe(pmSec.noInterceptCheck.timeToClosestApproachS);
    expect(noIntSim.verdict).toBe(pmSec.noInterceptCheck.verdict);

    // Unit Multi-Range Duel Sweep & Budget-Conserving Armor Allocation Profiles (engine #43)
    const urSec = FIXTURE.unitRangeSweepAndArmorProfiles;
    const tankSeed: JsonValue = {
      manifest: { id: "tacsim.pack.line_tank", version: 4, kind: "rules_definition" },
      entries: {
        "tacsim.unit.line_tank": {
          kind: "unit",
          def: {
            label: "Line Tank",
            class: "armour",
            sections: [
              {
                id: "hull",
                facets: [
                  { id: "front", armor: 400 },
                  { id: "left", armor: 250 },
                  { id: "right", armor: 250 },
                  { id: "rear", armor: 150 },
                  { id: "top", armor: 100 },
                ],
                internals: 200,
              },
            ],
            components: [
              { id: "cannon", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
              { id: "coax", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.mg_coax" } },
            ],
            silhouettes: [
              { band: "front", width_cm: 350, height_cm: 240 },
              { band: "left", width_cm: 700, height_cm: 240 },
            ],
          },
        },
      },
    };

    let frontalDoc: JsonValue = tankSeed;
    for (const ap of urSec.armorProfiles as Array<{
      id: string;
      total: number;
      front: number;
      left: number;
      right: number;
      rear: number;
      top: number;
    }>) {
      const redistributed = applyArmorDistributionProfile(tankSeed, ap.id);
      if (ap.id === "frontal_assault") frontalDoc = redistributed;
      const model = extractUnitShipModel(redistributed)!;
      const hull = model.sections[0]!;
      expect(hull.totalArmor, `profile=${ap.id} total`).toBe(ap.total);
      expect(hull.facets.find((f) => f.id === "front")?.armor).toBe(ap.front);
      expect(hull.facets.find((f) => f.id === "left")?.armor).toBe(ap.left);
      expect(hull.facets.find((f) => f.id === "right")?.armor).toBe(ap.right);
      expect(hull.facets.find((f) => f.id === "rear")?.armor).toBe(ap.rear);
      expect(hull.facets.find((f) => f.id === "top")?.armor).toBe(ap.top);
    }

    const swBefore = sweepDuelAcrossRanges(extractUnitShipModel(tankSeed)!, {
      targetPresetId: "line_tank",
      targetFacet: "front",
    });
    expect(swBefore.engagedRangeCount).toBe(urSec.sweepBeforeFrontal.engagedRangeCount);
    expect(swBefore.favorableRangeCount).toBe(urSec.sweepBeforeFrontal.favorableRangeCount);
    expect(swBefore.bestTtkRangeM).toBe(urSec.sweepBeforeFrontal.bestTtkRangeM);
    expect(swBefore.bestTtkS).toBe(urSec.sweepBeforeFrontal.bestTtkS);
    expect(swBefore.optimalStandOffRangeM).toBe(urSec.sweepBeforeFrontal.optimalStandOffRangeM);
    expect(swBefore.maxEffectiveRangeM).toBe(urSec.sweepBeforeFrontal.maxEffectiveRangeM);
    expect(swBefore.envelopeVerdict).toBe(urSec.sweepBeforeFrontal.envelopeVerdict);
    expect(swBefore.rows[0]?.survivabilityMarginS).toBe(urSec.sweepBeforeFrontal.row250MarginS);
    expect(swBefore.rows[2]?.timeToKillS).toBe(urSec.sweepBeforeFrontal.row1000TtkS);

    const swAfter = sweepDuelAcrossRanges(extractUnitShipModel(frontalDoc)!, {
      targetPresetId: "line_tank",
      targetFacet: "front",
    });
    expect(swAfter.engagedRangeCount).toBe(urSec.sweepAfterFrontal.engagedRangeCount);
    expect(swAfter.favorableRangeCount).toBe(urSec.sweepAfterFrontal.favorableRangeCount);
    expect(swAfter.bestTtkRangeM).toBe(urSec.sweepAfterFrontal.bestTtkRangeM);
    expect(swAfter.bestTtkS).toBe(urSec.sweepAfterFrontal.bestTtkS);
    expect(swAfter.optimalStandOffRangeM).toBe(urSec.sweepAfterFrontal.optimalStandOffRangeM);
    expect(swAfter.maxEffectiveRangeM).toBe(urSec.sweepAfterFrontal.maxEffectiveRangeM);
    expect(swAfter.envelopeVerdict).toBe(urSec.sweepAfterFrontal.envelopeVerdict);
    expect(swAfter.rows[0]?.survivabilityMarginS).toBe(urSec.sweepAfterFrontal.row250MarginS);
    expect(swAfter.rows[1]?.survivabilityMarginS).toBe(urSec.sweepAfterFrontal.row500MarginS);

    const heavyAcDoc: JsonValue = {
      manifest: { id: "tacsim.pack.heavy_ac", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.heavy_ac": {
          kind: "unit",
          def: {
            label: "Heavy AC",
            class: "armour",
            sections: [
              { id: "hull", facets: [{ id: "front", armor: 700 }, { id: "left", armor: 400 }, { id: "right", armor: 400 }], internals: 320 },
            ],
            components: [
              { id: "ac_l", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.autocannon_30" } },
              { id: "ac_r", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.autocannon_30" } },
            ],
            silhouettes: [{ band: "front", width_cm: 350, height_cm: 240 }],
          },
        },
      },
    };
    const swHeavy = sweepDuelAcrossRanges(extractUnitShipModel(heavyAcDoc)!, {
      targetPresetId: "line_tank",
      targetFacet: "front",
    });
    expect(swHeavy.engagedRangeCount).toBe(urSec.sweepHeavyTwinAc.engagedRangeCount);
    expect(swHeavy.favorableRangeCount).toBe(urSec.sweepHeavyTwinAc.favorableRangeCount);
    expect(swHeavy.bestTtkRangeM).toBe(urSec.sweepHeavyTwinAc.bestTtkRangeM);
    expect(swHeavy.bestTtkS).toBe(urSec.sweepHeavyTwinAc.bestTtkS);
    expect(swHeavy.optimalStandOffRangeM).toBe(urSec.sweepHeavyTwinAc.optimalStandOffRangeM);
    expect(swHeavy.maxEffectiveRangeM).toBe(urSec.sweepHeavyTwinAc.maxEffectiveRangeM);
    expect(swHeavy.envelopeVerdict).toBe(urSec.sweepHeavyTwinAc.envelopeVerdict);
    expect(swHeavy.rows[2]?.survivabilityMarginS).toBe(urSec.sweepHeavyTwinAc.row1000MarginS);
    expect(swHeavy.rows[3]?.survivabilityMarginS).toBe(urSec.sweepHeavyTwinAc.row1500MarginS);

    // Station Emergency Evacuation & Airlock Bottleneck Simulator (engine #44)
    const evSec = FIXTURE.stationEvacuationAndBottlenecks;
    const evacStationDoc: JsonValue = {
      manifest: { id: "neighborhood.evac_test", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: {
            name: "Evac Hub",
            floors: [
              { index: 0, name: "Dock Deck", z_offset_m: 0, height_m: 4.5 },
              { index: 1, name: "Ops Deck", z_offset_m: 4.5, height_m: 4.5 },
            ],
          },
        },
        "room.airlock": { kind: "room", def: { name: "Docking Airlock", kind: "indoor", markers: ["port.dock"], surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[0, 0], [10, 10]] } } },
        "room.concourse": { kind: "room", def: { name: "Central Concourse", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[20, 0], [30, 10]] } } },
        "room.market": { kind: "room", def: { name: "Market Hall", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[40, 0], [50, 10]] } } },
        "room.clinic": { kind: "room", def: { name: "Med Bay", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[20, 20], [30, 30]] } } },
        "room.vault": { kind: "room", def: { name: "Isolated Vault", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[60, 0], [70, 10]] } } },
        "room.ops": { kind: "room", def: { name: "Operations Deck", kind: "indoor", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[20, 0], [30, 10]] } } },
        "exit.e1": { kind: "exit", def: { from: "room.airlock", to: "room.concourse", names: ["east", "west"], portal: { mode: "door" } } },
        "exit.e2": { kind: "exit", def: { from: "room.concourse", to: "room.market", names: ["east", "west"], portal: { mode: "door" } } },
        "exit.e3": { kind: "exit", def: { from: "room.concourse", to: "room.clinic", names: ["north", "south"], portal: { mode: "door" } } },
        "exit.e4": { kind: "exit", def: { from: "room.concourse", to: "room.ops", names: ["up", "down"], portal: { mode: "stair" } } },
      },
    };
    const evBefore = analyzeStationEvacuation(extractStationBlueprint(evacStationDoc));
    expect(evBefore.publicRoomCount).toBe(evSec.beforeEscape.publicRoomCount);
    expect(evBefore.evacuableCount).toBe(evSec.beforeEscape.evacuableCount);
    expect(evBefore.trappedRoomIds).toHaveLength(evSec.beforeEscape.trappedCount);
    expect(evBefore.priorityFixRoomId).toBe(evSec.beforeEscape.priorityFixRoomId);
    expect(evBefore.worstEvacuableRoomId).toBe(evSec.beforeEscape.worstEvacuableRoomId);
    expect(evBefore.maxEvacuationS).toBe(evSec.beforeEscape.maxEvacuationS);
    expect(evBefore.averageEvacuationS).toBe(evSec.beforeEscape.averageEvacuationS);
    expect(evBefore.bottleneckRoomId).toBe(evSec.beforeEscape.bottleneckRoomId);
    expect(evBefore.bottleneckTrafficCount).toBe(evSec.beforeEscape.bottleneckTrafficCount);
    expect(evBefore.bottleneckSharePct).toBe(evSec.beforeEscape.bottleneckSharePct);
    expect(evBefore.safetyScore).toBe(evSec.beforeEscape.safetyScore);

    const escaped = addEmergencyBulkheadEscape(evacStationDoc);
    expect(escaped.exitId.length).toBeGreaterThan(0);
    expect(escaped.fromRoomId).toBe("room.vault");
    expect(escaped.toEgressId).toBe("room.airlock");

    const evAfter = analyzeStationEvacuation(extractStationBlueprint(escaped.doc));
    expect(evAfter.publicRoomCount).toBe(evSec.afterEscape.publicRoomCount);
    expect(evAfter.evacuableCount).toBe(evSec.afterEscape.evacuableCount);
    expect(evAfter.trappedRoomIds).toHaveLength(evSec.afterEscape.trappedCount);
    expect(evAfter.worstEvacuableRoomId).toBe(evSec.afterEscape.worstEvacuableRoomId);
    expect(evAfter.maxEvacuationS).toBe(evSec.afterEscape.maxEvacuationS);
    expect(evAfter.averageEvacuationS).toBe(evSec.afterEscape.averageEvacuationS);
    expect(evAfter.bottleneckRoomId).toBe(evSec.afterEscape.bottleneckRoomId);
    expect(evAfter.bottleneckTrafficCount).toBe(evSec.afterEscape.bottleneckTrafficCount);
    expect(evAfter.bottleneckSharePct).toBe(evSec.afterEscape.bottleneckSharePct);
    expect(evAfter.safetyScore).toBe(evSec.afterEscape.safetyScore);

    // Sprite Material Livery Presets & 8-Facing Consistency Auditor + Auto-Animator (engine #45)
    const slSec = FIXTURE.spriteLiveryAndFacingConsistency;
    const vehStarter = buildStarterSpriteSheet("vehicle", "cannon_105");
    for (const ls of slSec.liverySchemes as Array<{
      id: string;
      changedEntries: number;
      teamPixelPct: number;
      contrastScore: number;
    }>) {
      const liv = applySpriteMaterialLivery(vehStarter, ls.id);
      expect(liv.changedEntries, `livery=${ls.id} changed`).toBe(ls.changedEntries);
      const cr = analyzeSpriteContrast(liv.sheet);
      expect(cr.teamPixelPct, `livery=${ls.id} teamPct`).toBe(ls.teamPixelPct);
      expect(cr.contrastScore, `livery=${ls.id} contrast`).toBe(ls.contrastScore);
    }
    const paradeSheet = applySpriteMaterialLivery(vehStarter, "faction_parade").sheet;
    const restoredStd = applySpriteMaterialLivery(paradeSheet, "standard_hull");
    expect(restoredStd.changedEntries).toBe(slSec.restoreStandardChangedEntries);
    expect(analyzeSpriteContrast(restoredStd.sheet).teamPixelPct).toBe(slSec.restoreStandardTeamPixelPct);

    const aud3 = auditSpriteFacingConsistency(vehStarter);
    expect(aud3.authoredFacingCount).toBe(slSec.starterThreeFacing.authoredFacingCount);
    expect(aud3.hasAllEightFacings).toBe(slSec.starterThreeFacing.hasAllEightFacings);
    expect(aud3.hasWreckFrames).toBe(slSec.starterThreeFacing.hasWreckFrames);
    expect(aud3.frontFilledPixels).toBe(slSec.starterThreeFacing.frontFilledPixels);
    expect(aud3.minFacingPixels).toBe(slSec.starterThreeFacing.minFacingPixels);
    expect(aud3.maxFacingPixels).toBe(slSec.starterThreeFacing.maxFacingPixels);
    expect(aud3.scaleDriftPct).toBe(slSec.starterThreeFacing.scaleDriftPct);
    expect(aud3.totalMuzzleCount).toBe(slSec.starterThreeFacing.totalMuzzleCount);
    expect(aud3.staticAnimationFacings).toHaveLength(slSec.starterThreeFacing.staticCount);
    expect(aud3.consistencyScore).toBe(slSec.starterThreeFacing.consistencyScore);
    expect(aud3.findings.map((f) => f.code)).toEqual(slSec.starterThreeFacing.findingCodes);

    const veh8 = upgradeToEightFacings(vehStarter);
    const aud8 = auditSpriteFacingConsistency(veh8);
    expect(aud8.authoredFacingCount).toBe(slSec.upgradedEightFacing.authoredFacingCount);
    expect(aud8.hasAllEightFacings).toBe(slSec.upgradedEightFacing.hasAllEightFacings);
    expect(aud8.scaleDriftPct).toBe(slSec.upgradedEightFacing.scaleDriftPct);
    expect(aud8.totalMuzzleCount).toBe(slSec.upgradedEightFacing.totalMuzzleCount);
    expect(aud8.staticAnimationFacings).toHaveLength(slSec.upgradedEightFacing.staticCount);
    expect(aud8.consistencyScore).toBe(slSec.upgradedEightFacing.consistencyScore);

    const staticFrontSheet: SpriteSheetModel = {
      ...veh8,
      facings: {
        ...veh8.facings,
        front: {
          ...veh8.facings.front!,
          moving: [[...veh8.facings.front!.still], [...veh8.facings.front!.still]],
        },
      },
    };
    const audStatic = auditSpriteFacingConsistency(staticFrontSheet);
    expect(audStatic.staticAnimationFacings).toHaveLength(slSec.withStaticFront.staticCount);
    expect(audStatic.consistencyScore).toBe(slSec.withStaticFront.consistencyScore);
    expect(audStatic.findings.map((f) => f.code)).toEqual(slSec.withStaticFront.findingCodes);

    const animRes = autoAnimateStaticFacings(staticFrontSheet);
    expect(animRes.animatedFacingsCount).toBe(slSec.afterAutoAnimate.animatedFacingsCount);
    expect(animRes.modifiedPixels).toBe(slSec.afterAutoAnimate.modifiedPixels);
    const audFixed = auditSpriteFacingConsistency(animRes.sheet);
    expect(audFixed.staticAnimationFacings).toHaveLength(slSec.afterAutoAnimate.staticCount);
    expect(audFixed.consistencyScore).toBe(slSec.afterAutoAnimate.consistencyScore);
    expect(audFixed.facings.find((r) => r.facing === "front")?.animatedPixelDelta).toBe(
      slSec.afterAutoAnimate.frontAnimatedPixelDelta,
    );

    // Workspace PR Domain Impact Matrix, Cross-Pack Companion Checks & Auto-Remediation Plan (engine #46)
    const prImpSec = FIXTURE.prReleaseImpactAndRemediation;
    const prStageStation = {
      id: "neighborhood.ceres_freeport",
      repoPath: "atlas/neighborhood.ceres_freeport.json",
      baselineDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 4, requires: [] }, entries: { "room.a": { def: { name: "Old" } } } },
      currentDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 5, requires: [] }, entries: { "room.a": { def: { name: "New" } } } },
      checked: true,
      digest: "aaa111",
      refusals: [],
      cascade: false,
      latchedVersion: 4,
      preserveHistorical: false,
    };
    const prStageUnit = {
      id: "tacsim.pack.scout_new",
      repoPath: "units/scout_new.json",
      baselineDoc: null,
      currentDoc: {
        manifest: { id: "tacsim.pack.scout_new", version: 1, requires: [{ id: "neighborhood.ceres_freeport", version: 4 }] },
        entries: { "tacsim.unit.scout_new": { def: { label: "Scout" } } },
      },
      checked: false,
      digest: null,
      refusals: [],
      cascade: false,
      latchedVersion: null,
      preserveHistorical: false,
    };
    const prStageNoop = {
      id: "tacsim.quest.noop",
      repoPath: "quests/noop.json",
      baselineDoc: { manifest: { id: "tacsim.quest.noop", version: 1 }, entries: {} },
      currentDoc: { manifest: { id: "tacsim.quest.noop", version: 1 }, entries: {} },
      checked: true,
      digest: "bbb222",
      refusals: [],
      cascade: false,
      latchedVersion: null,
      preserveHistorical: false,
    };
    const prStageMind = {
      id: "minds/patrol.rhai",
      repoPath: "minds/patrol.rhai",
      baselineDoc: null,
      currentDoc: { kind: "mind_script", source: "fn think() { }\n" },
      checked: true,
      digest: "ccc333",
      refusals: [],
      cascade: false,
      latchedVersion: null,
      preserveHistorical: false,
    };
    const impBefore = analyzePrReleaseImpact([prStageStation, prStageUnit, prStageNoop, prStageMind]);
    expect(
      impBefore.domains.map((d) => ({
        domain: d.domain,
        fileCount: d.fileCount,
        newFileCount: d.newFileCount,
        highRiskCount: d.highRiskCount,
      })),
    ).toEqual(prImpSec.beforeAutoFix.domains);
    expect(impBefore.companionWarnings.map((w) => w.code)).toEqual(prImpSec.beforeAutoFix.companionWarningCodes);
    expect(impBefore.recommendedCommands).toEqual(prImpSec.beforeAutoFix.recommendedCommands);
    expect(impBefore.remediationSteps.map((s) => s.actionId)).toEqual(prImpSec.beforeAutoFix.remediationActionIds);
    expect(impBefore.blockerStepCount).toBe(prImpSec.beforeAutoFix.blockerStepCount);
    expect(impBefore.autoFixableStepCount).toBe(prImpSec.beforeAutoFix.autoFixableStepCount);
    expect(impBefore.latchedMissingSnapshotIds).toEqual(prImpSec.beforeAutoFix.latchedMissingSnapshotIds);
    expect(composePrVerificationMarkdown(impBefore)).toContain("cargo test -p tacsim --test domain_arena definitions");

    const impAfter = analyzePrReleaseImpact(
      [
        { ...prStageStation, preserveHistorical: true },
        {
          ...prStageUnit,
          currentDoc: {
            manifest: { id: "tacsim.pack.scout_new", version: 1, requires: [{ id: "neighborhood.ceres_freeport", version: 5 }] },
            entries: { "tacsim.unit.scout_new": { def: { label: "Scout" } } },
          },
          checked: true,
          digest: "ddd444",
        },
        prStageMind,
      ],
      [],
      [],
      { ok: true, base_branch: "main", base_sha: "abc1234", has_conflicts: false, has_errors: false, files: [], studio_branches: [] },
    );
    expect(impAfter.domains.map((d) => d.domain)).toEqual(prImpSec.afterRemediation.domainNames);
    expect(impAfter.companionWarnings.map((w) => w.code)).toEqual(prImpSec.afterRemediation.companionWarningCodes);
    expect(impAfter.remediationSteps.map((s) => s.actionId)).toEqual(prImpSec.afterRemediation.remediationActionIds);
    expect(impAfter.blockerStepCount).toBe(prImpSec.afterRemediation.blockerStepCount);
    expect(impAfter.autoFixableStepCount).toBe(prImpSec.afterRemediation.autoFixableStepCount);
    expect(impAfter.readiness.verdict).toBe(prImpSec.afterRemediation.readinessVerdict);
    expect(impAfter.readiness.score).toBe(prImpSec.afterRemediation.readinessScore);
    expect(impAfter.readiness.historicalSnapshotCount).toBe(prImpSec.afterRemediation.historicalSnapshotCount);

    // Quest Pack Campaign Progression & Playtime Simulator + Bare Prereq Qualifier (engine #47)
    const qcSec = FIXTURE.questCampaignProgressionSim;
    const campaignDoc: JsonValue = {
      manifest: { id: "tacsim.quests.ceres_arc", version: 1, kind: "quests" },
      entries: {
        "quest.intro": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            title: "Freeport Orientation",
            destination: "ceres",
            introduction: "Walk the concourse and inspect the registry board.",
            completion: "Well done.",
            checkpoints: [
              { id: "s1", title: "Registry", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c05_registry", detail: "board", instructions: "Inspect the board." },
              { id: "s2", title: "Harbor Master", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c04_concourse", instructions: "Meet the harbor master.", objective: { kind: "contact", npc_pack: "neighborhood.ceres_freeport", npc: "npc.oduya" } },
            ],
          },
        },
        "quest.trade_branch": {
          kind: "quest",
          def: {
            npc: "npc.akintola",
            npc_pack: "neighborhood.ceres_freeport",
            prerequisite: { completed: { quest: "quest.intro" } },
            choice: { group: "career", path: "hauler" },
            title: "Stickney Cargo Run",
            destination: "stickney",
            introduction: "Haul parts to Stickney.",
            completion: "Ledger cleared.",
            checkpoints: [
              { id: "t1", title: "Load Parts", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c06_exchange", instructions: "Buy parts.", objective: { kind: "trade", origin: "ceres", destination: "stickney", commodity: "industrial_parts", quantity: 2 } },
              { id: "t2", title: "Sell Parts", room_pack: "neighborhood.stickney_yards", room_entry: "room.s02_market", instructions: "Sell at Stickney.", objective: { kind: "market_sale", market: "stickney", commodity: "industrial_parts", quantity: 2 } },
            ],
          },
        },
        "quest.survey_branch": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            prerequisite: { completed: { quest: "tacsim.quests.ceres_arc/quest.intro" } },
            choice: { group: "career", path: "prospector" },
            title: "Belt Ore Survey",
            destination: "ceres",
            introduction: "Survey and extract belt ore.",
            completion: "Core samples logged.",
            checkpoints: [
              { id: "e1", title: "Scan", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c05_registry", instructions: "Scan asteroid.", objective: { kind: "survey", mode: "scan" } },
              { id: "e2", title: "Mine", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c05_registry", instructions: "Mine ore.", objective: { kind: "surface_mine", commodity: "ore", quantity: 2 } },
            ],
          },
        },
        "quest.finale": {
          kind: "quest",
          def: {
            npc: "npc.oduya",
            npc_pack: "neighborhood.ceres_freeport",
            prerequisite: { completed: { quest: "quest.survey_branch" } },
            title: "Refit For Escort",
            destination: "ceres",
            introduction: "Refit your hull for escort duty.",
            completion: "Ready for launch.",
            checkpoints: [
              { id: "f1", title: "Refit", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c01_berth", instructions: "Refit ship.", objective: { kind: "ship_refit", unit: "tacsim.unit.corvette" } },
            ],
          },
        },
      },
    };
    const campBefore = simulateQuestCampaign("tacsim.quests.ceres_arc", extractQuestModels(campaignDoc));
    expect(campBefore.totalQuests).toBe(qcSec.beforeQualify.totalQuests);
    expect(campBefore.rootQuestCount).toBe(qcSec.beforeQualify.rootQuestCount);
    expect(campBefore.maxChainDepth).toBe(qcSec.beforeQualify.maxChainDepth);
    expect(campBefore.criticalPathQuestIds).toEqual(qcSec.beforeQualify.criticalPathQuestIds);
    expect(campBefore.criticalPathMinutes).toBe(qcSec.beforeQualify.criticalPathMinutes);
    expect(campBefore.totalPackMinutes).toBe(qcSec.beforeQualify.totalPackMinutes);
    expect(campBefore.effectiveCampaignMinutes).toBe(qcSec.beforeQualify.effectiveCampaignMinutes);
    expect(campBefore.choiceGroupCount).toBe(qcSec.beforeQualify.choiceGroupCount);
    expect(campBefore.maxQuestsPerGiver).toBe(qcSec.beforeQualify.maxQuestsPerGiver);
    expect(campBefore.busiestGiverNpc).toBe(qcSec.beforeQualify.busiestGiverNpc);
    expect(campBefore.averagePacingScore).toBe(qcSec.beforeQualify.averagePacingScore);
    expect(campBefore.hasCycle).toBe(qcSec.beforeQualify.hasCycle);
    expect(campBefore.unqualifiedPrereqIds).toHaveLength(qcSec.beforeQualify.unqualifiedCount);
    expect(campBefore.activityMix.trade).toBe(qcSec.beforeQualify.tradeCheckpoints);
    expect(campBefore.activityMix.exploration).toBe(qcSec.beforeQualify.explorationCheckpoints);
    expect(campBefore.activityMix.combatOps).toBe(qcSec.beforeQualify.combatOpsCheckpoints);
    expect(campBefore.activityMix.social).toBe(qcSec.beforeQualify.socialCheckpoints);
    expect(campBefore.campaignHealthScore).toBe(qcSec.beforeQualify.campaignHealthScore);

    const qualRes = qualifyBareQuestPrerequisites(campaignDoc, "tacsim.quests.ceres_arc");
    expect(qualRes.qualifiedCount).toBe(qcSec.afterQualify.qualifiedCount);
    const campAfter = simulateQuestCampaign("tacsim.quests.ceres_arc", extractQuestModels(qualRes.doc));
    expect(campAfter.unqualifiedPrereqIds).toHaveLength(qcSec.afterQualify.unqualifiedCount);
    expect(campAfter.campaignHealthScore).toBe(qcSec.afterQualify.campaignHealthScore);
    expect(campAfter.criticalPathMinutes).toBe(qcSec.afterQualify.criticalPathMinutes);
    expect(campAfter.effectiveCampaignMinutes).toBe(qcSec.afterQualify.effectiveCampaignMinutes);

    // Arena Match Fairness & Hold-Mode Contestation Window Simulator + Auto-Balancer (engine #49)
    const afSec = FIXTURE.arenaMatchFairnessAndContestation;
    const skewedArenaDoc: JsonValue = {
      manifest: { id: "tacsim.pack.skewed_arena", version: 1, kind: "campaign_seed" },
      entries: {
        "tacsim.arena.skewed": {
          kind: "arena",
          def: {
            label: "Skewed Basin",
            cols: 256,
            rows: 256,
            cell_cm: 1000,
            entry_zones: [
              { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
              { team: "blue", x0: 248, y0: 0, x1: 255, y1: 255 },
            ],
            key_spots: [
              { name: "Forward Outpost", x: 70, y: 128 },
              { name: "Close Knoll", x: 85, y: 128 },
            ],
            waypoints: {
              nodes: [
                { id: "muster_red", x: 10, y: 128 },
                { id: "forward_red", x: 70, y: 128 },
                { id: "muster_blue", x: 250, y: 128 },
              ],
              edges: [
                ["muster_red", "forward_red"],
                ["forward_red", "muster_blue"],
              ],
            },
            modes: [{ mode: "hold", spot: "Forward Outpost", radius_cells: 6, hold_ms: 45000 }],
            tanks: [
              { id: "red_1", name: "Red 1", team: "red", x: 6, y: 128, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "red_2", name: "Red 2", team: "red", x: 6, y: 124, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "red_3", name: "Red 3", team: "red", x: 6, y: 120, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "blue_1", name: "Blue 1", team: "blue", x: 250, y: 128, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
            ],
          },
        },
      },
    };
    const afBefore = analyzeArenaMatchFairness(skewedArenaDoc)!;
    expect(afBefore.redSpawnCount).toBe(afSec.beforeBalance.redSpawnCount);
    expect(afBefore.blueSpawnCount).toBe(afSec.beforeBalance.blueSpawnCount);
    expect(afBefore.spawnDelta).toBe(afSec.beforeBalance.spawnDelta);
    expect(afBefore.redEntryAreaCells).toBe(afSec.beforeBalance.redEntryAreaCells);
    expect(afBefore.blueEntryAreaCells).toBe(afSec.beforeBalance.blueEntryAreaCells);
    expect(afBefore.entryAreaDeltaPct).toBe(afSec.beforeBalance.entryAreaDeltaPct);
    expect(afBefore.minSpotSeparationM).toBe(afSec.beforeBalance.minSpotSeparationM);
    expect(afBefore.maxArrivalAdvantageS).toBe(afSec.beforeBalance.maxArrivalAdvantageS);
    expect(afBefore.uncontestableModeCount).toBe(afSec.beforeBalance.uncontestableModeCount);
    expect(afBefore.holdWindows[0]?.holdSeconds).toBe(afSec.beforeBalance.holdSeconds);
    expect(afBefore.holdWindows[0]?.redTankS).toBe(afSec.beforeBalance.redTankS);
    expect(afBefore.holdWindows[0]?.blueTankS).toBe(afSec.beforeBalance.blueTankS);
    expect(afBefore.holdWindows[0]?.firstArrivalTeam).toBe(afSec.beforeBalance.firstArrivalTeam);
    expect(afBefore.holdWindows[0]?.earliestCaptureWindowS).toBe(afSec.beforeBalance.earliestCaptureWindowS);
    expect(afBefore.holdWindows[0]?.contestMarginS).toBe(afSec.beforeBalance.contestMarginS);
    expect(afBefore.holdWindows[0]?.contestedBeforeCapture).toBe(afSec.beforeBalance.contestedBeforeCapture);
    expect(afBefore.matchFairnessScore).toBe(afSec.beforeBalance.matchFairnessScore);

    const arenaBalRes = autoBalanceArenaFairness(skewedArenaDoc);
    expect(arenaBalRes.fixesCount).toBe(afSec.afterBalance.fixesCount);
    const afAfter = analyzeArenaMatchFairness(arenaBalRes.doc)!;
    expect(afAfter.spawnDelta).toBe(afSec.afterBalance.spawnDelta);
    expect(afAfter.entryAreaDeltaPct).toBe(afSec.afterBalance.entryAreaDeltaPct);
    expect(afAfter.uncontestableModeCount).toBe(afSec.afterBalance.uncontestableModeCount);
    expect(afAfter.holdWindows[0]?.holdSeconds).toBe(afSec.afterBalance.holdSeconds);
    expect(afAfter.holdWindows[0]?.contestMarginS).toBe(afSec.afterBalance.contestMarginS);
    expect(afAfter.holdWindows[0]?.contestedBeforeCapture).toBe(afSec.afterBalance.contestedBeforeCapture);
    expect(afAfter.matchFairnessScore).toBe(afSec.afterBalance.matchFairnessScore);

    // Studio Health Triage Queue & Release Gate Scorecard (engine #50)
    const shSec = FIXTURE.studioHealthTriageScorecard;
    const blockedHealthCat = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 4,
          latched_version: 4,
          rooms: [{ id: "c01", name: "Dock", zone: "dock", tags: [], details: [] }],
        },
      ],
      units: [
        {
          pack_id: "tacsim.pack.scout_orphan",
          repo_path: "units/scout_orphan.json",
          unit_id: "tacsim.unit.scout_orphan",
          label: "Scout Orphan",
          class: "armour",
          is_ship: false,
          total_armor: 100,
          total_internals: 100,
          section_count: 1,
          weapon_count: 1,
          interior_room_count: 0,
          dry_mass_t: 12,
          sections: ["hull"],
          weapon_slots: [],
          section_facets: {},
        },
      ],
      looks: [
        {
          id: "look.line_tank",
          repo_path: "looks/line_tank.json",
          label: "Line Tank",
          short: "LT",
          model: "",
          has_doll: true,
          doll_view: "top",
          has_sprites: false,
          size_cm: [350, 240] as [number, number],
          doll_size: [8, 8] as [number, number],
          units: ["tacsim.unit.line_tank"],
        },
      ],
      goods: [
        {
          id: "zero_alloy",
          label: "Zero Alloy",
          family: "metals",
          class: "trade",
          ledger_unit: "t",
          quote_unit: "t",
          stowage: "stow.bulk",
          measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
          reference_major: 0,
        },
      ],
      audit: {
        checked_packs: 8,
        error_count: 1,
        warning_count: 1,
        drift_count: 1,
        findings: [
          {
            severity: "error" as const,
            category: "station",
            pack_id: "neighborhood.ceres_freeport",
            entry_id: "room.missing",
            message: "Dock points to missing room.",
            suggestion: "Add room.missing.",
          },
          {
            severity: "warning" as const,
            category: "industry",
            pack_id: "tacsim.industry.recipes",
            entry_id: "fittings",
            message: "Negative alloy margin.",
            suggestion: "Adjust recipe outputs.",
          },
        ],
        drift: [
          {
            pack_id: "tacsim.lane.ceres_phobos",
            repo_path: "lane/ceres_phobos.json",
            status: "version_drift",
            shipped_version: 4,
            live_version: 3,
            detail: "Live v3 differs from shipped v4.",
          },
        ],
      },
    };
    const shBlocked = buildStudioTriageQueue(blockedHealthCat, []);
    expect(shBlocked.blockerPackCount).toBe(shSec.blockedScenario.blockerPackCount);
    expect(shBlocked.totalTrackedIssues).toBe(shSec.blockedScenario.totalTrackedIssues);
    expect(shBlocked.releaseGateStatus).toBe(shSec.blockedScenario.releaseGateStatus);
    expect(shBlocked.estimatedTriageMinutes).toBe(shSec.blockedScenario.estimatedTriageMinutes);
    expect(
      shBlocked.hotspots.map((h) => ({
        packId: h.packId,
        pillarId: h.pillarId,
        errorCount: h.errorCount,
        warningCount: h.warningCount,
        driftCount: h.driftCount,
        urgencyScore: h.urgencyScore,
        severityTier: h.severityTier,
      })),
    ).toEqual(shSec.blockedScenario.hotspots);
    expect(shBlocked.markdownSummary).toContain("## Content Studio Release Triage Scorecard");

    const needsTriageCat = {
      ...emptyCatalog(),
      audit: {
        checked_packs: 4,
        error_count: 0,
        warning_count: 1,
        drift_count: 1,
        findings: [
          {
            severity: "warning" as const,
            category: "industry",
            pack_id: "tacsim.industry.recipes",
            entry_id: "fittings",
            message: "Margin warning.",
            suggestion: "Tune recipe.",
          },
        ],
        drift: [
          {
            pack_id: "tacsim.lane.ceres_phobos",
            repo_path: "lane/ceres_phobos.json",
            status: "version_drift",
            shipped_version: 4,
            live_version: 3,
            detail: "Live v3 differs from shipped v4.",
          },
        ],
      },
    };
    const shNeeds = buildStudioTriageQueue(needsTriageCat, []);
    expect(shNeeds.blockerPackCount).toBe(shSec.needsTriageScenario.blockerPackCount);
    expect(shNeeds.totalTrackedIssues).toBe(shSec.needsTriageScenario.totalTrackedIssues);
    expect(shNeeds.releaseGateStatus).toBe(shSec.needsTriageScenario.releaseGateStatus);
    expect(shNeeds.estimatedTriageMinutes).toBe(shSec.needsTriageScenario.estimatedTriageMinutes);
    expect(shNeeds.hotspots[0]?.packId).toBe(shSec.needsTriageScenario.topPackId);
    expect(shNeeds.hotspots[0]?.severityTier).toBe(shSec.needsTriageScenario.topTier);

    const shClean = buildStudioTriageQueue(emptyCatalog(), []);
    expect(shClean.hotspots).toHaveLength(shSec.cleanScenario.hotspotCount);
    expect(shClean.blockerPackCount).toBe(shSec.cleanScenario.blockerPackCount);
    expect(shClean.totalTrackedIssues).toBe(shSec.cleanScenario.totalTrackedIssues);
    expect(shClean.releaseGateStatus).toBe(shSec.cleanScenario.releaseGateStatus);
    expect(shClean.estimatedTriageMinutes).toBe(shSec.cleanScenario.estimatedTriageMinutes);

    // Cross-Catalog Orphan & Unused Asset Auditor (engine #51)
    const oaSec = FIXTURE.catalogOrphanAssetAudit;
    const dirtyOrphanCat: CatalogData = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 4,
          latched_version: 4,
          rooms: [
            { id: "room.c01_berth", name: "Berth", zone: "docks", tags: [], details: ["airlock"] },
            { id: "room.c09_empty_bay", name: "Empty Bay", zone: "cargo", tags: [], details: [] },
          ],
        },
      ],
      units: [
        {
          pack_id: "tacsim.pack.line_tank",
          repo_path: "units/line_tank.json",
          unit_id: "tacsim.unit.line_tank",
          label: "Line Tank",
          class: "armour",
          is_ship: false,
          total_armor: 400,
          total_internals: 200,
          section_count: 1,
          weapon_count: 2,
          interior_room_count: 0,
          dry_mass_t: 45,
          sections: ["hull"],
          weapon_slots: [],
          section_facets: {},
        },
      ],
      looks: [
        {
          id: "look.line_tank",
          repo_path: "looks/line_tank.json",
          label: "Line Tank",
          short: "LT",
          model: "model.tank_v1",
          has_doll: true,
          doll_view: "top",
          has_sprites: false,
          size_cm: [350, 240] as [number, number],
          doll_size: [8, 8] as [number, number],
          units: ["tacsim.unit.line_tank"],
        },
        {
          id: "look.orphan_empty",
          repo_path: "looks/orphan_empty.json",
          label: "Orphan Look",
          short: "OR",
          model: "",
          has_doll: true,
          doll_view: "top",
          has_sprites: false,
          size_cm: [300, 200] as [number, number],
          doll_size: [8, 8] as [number, number],
          units: [],
        },
        {
          id: "look.broken_ref",
          repo_path: "looks/broken_ref.json",
          label: "Broken Ref",
          short: "BR",
          model: "",
          has_doll: true,
          doll_view: "top",
          has_sprites: false,
          size_cm: [300, 200] as [number, number],
          doll_size: [8, 8] as [number, number],
          units: ["tacsim.unit.deleted_mech"],
        },
      ],
      models: [
        { id: "model.tank_v1", asset_pack: "vehicles", size_cm: [350, 240] as [number, number], bytes: 512000, has_sheet: true },
        { id: "model.unused_hull", asset_pack: "ships", size_cm: [1200, 400] as [number, number], bytes: 1200000, has_sheet: false },
      ],
      npcs: [
        {
          pack_id: "tacsim.cast.ceres",
          entry_id: "npc.oduya",
          name: "Oduya",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c01_berth",
          tier: "major",
          role: "station",
          interfaces: [],
          command_refs: [],
          tags: [],
          quest_count: 1,
          code_bound: false,
          code_bindings: [],
          latched: true,
        },
        {
          pack_id: "tacsim.cast.ceres",
          entry_id: "npc.ghost",
          name: "Ghost",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.deleted_hall",
          tier: "minor",
          role: "station",
          interfaces: [],
          command_refs: [],
          tags: [],
          quest_count: 0,
          code_bound: false,
          code_bindings: [],
          latched: false,
        },
      ],
      ports: [
        {
          id: "ceres_port",
          venue: "Ceres Freeport",
          location: "ceres",
          area: "neighborhood.ceres_freeport",
          gallery: "room.c01_berth",
          rooms: { dock: "room.c01_berth" } as Record<string, string>,
          orgs: [],
          vendors: [],
        },
        {
          id: "ghost_port",
          venue: "Ghost Port",
          location: "vesta",
          area: "neighborhood.missing_outpost",
          gallery: "room.g01",
          rooms: {} as Record<string, string>,
          orgs: [],
          vendors: [],
        },
      ],
    };
    const oaDirty = auditCatalogOrphans(dirtyOrphanCat);
    expect(oaDirty.unusedModelCount).toBe(oaSec.dirtyScenario.unusedModelCount);
    expect(oaDirty.unassignedLookCount).toBe(oaSec.dirtyScenario.unassignedLookCount);
    expect(oaDirty.emptyRoomCount).toBe(oaSec.dirtyScenario.emptyRoomCount);
    expect(oaDirty.orphanNpcCount).toBe(oaSec.dirtyScenario.orphanNpcCount);
    expect(oaDirty.unlinkedPortCount).toBe(oaSec.dirtyScenario.unlinkedPortCount);
    expect(oaDirty.totalOrphans).toBe(oaSec.dirtyScenario.totalOrphans);
    expect(oaDirty.errorCount).toBe(oaSec.dirtyScenario.errorCount);
    expect(oaDirty.warningCount).toBe(oaSec.dirtyScenario.warningCount);
    expect(oaDirty.totalModelBytesWasted).toBe(oaSec.dirtyScenario.totalModelBytesWasted);
    expect(oaDirty.cleanlinessScore).toBe(oaSec.dirtyScenario.cleanlinessScore);
    expect(
      oaDirty.items.map((it) => ({
        category: it.category,
        severity: it.severity,
        entityId: it.entityId,
      })),
    ).toEqual(oaSec.dirtyScenario.items);

    const cleanOrphanCat: CatalogData = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 4,
          latched_version: 4,
          rooms: [{ id: "room.c01_berth", name: "Berth", zone: "docks", tags: [], details: ["airlock"] }],
        },
      ],
      units: dirtyOrphanCat.units,
      looks: [dirtyOrphanCat.looks[0]!],
      models: [dirtyOrphanCat.models[0]!],
      npcs: [dirtyOrphanCat.npcs[0]!],
      ports: [dirtyOrphanCat.ports[0]!],
    };
    const oaClean = auditCatalogOrphans(cleanOrphanCat);
    expect(oaClean.totalOrphans).toBe(oaSec.cleanScenario.totalOrphans);
    expect(oaClean.errorCount).toBe(oaSec.cleanScenario.errorCount);
    expect(oaClean.warningCount).toBe(oaSec.cleanScenario.warningCount);
    expect(oaClean.totalModelBytesWasted).toBe(oaSec.cleanScenario.totalModelBytesWasted);
    expect(oaClean.cleanlinessScore).toBe(oaSec.cleanScenario.cleanlinessScore);

    // Multi-Macro Rebalance Bundle Presets & Guardrail Validator (engine #52)
    const bbSec = FIXTURE.batchRebalanceBundlePresets;
    const bbGoodsFile = {
      id: "market.goods",
      repoPath: "market/goods.json",
      currentDoc: {
        goods: [
          { id: "iron_ore", label: "Iron Ore", class: "raw", stowage: "stow.bulk", reference_major: 100 },
          { id: "alloys", label: "Alloys", class: "trade", stowage: "stow.bulk", reference_major: 400 },
        ],
      } as JsonValue,
    };
    const bbLaneFile = {
      id: "tacsim.lane.ceres_phobos",
      repoPath: "lane/ceres_phobos.json",
      currentDoc: {
        manifest: { id: "tacsim.lane.ceres_phobos", version: 1 },
        entries: {
          ceres_port: {
            kind: "port",
            def: {
              venue: "Ceres Freeport",
              orgs: [{ id: "org.ceres", name: "Ceres Port", faction: "ceres", capital_major: 50000 }],
              vendors: [
                {
                  org: "org.ceres",
                  asks: [{ good: "iron_ore", price_major: 100 }],
                  bids: [{ good: "alloys", price_major: 360 }],
                  mill: [{ ore: "iron_ore", into: "alloys", per_ic_day_t: 100, batch_t: 20 }],
                },
              ],
            },
          },
        },
      } as JsonValue,
    };
    const bbPassFile = {
      id: "tacsim.crew.passengers",
      repoPath: "crew/passengers.json",
      currentDoc: {
        manifest: { id: "tacsim.crew.passengers", version: 1 },
        entries: {
          p1: {
            kind: "passenger",
            def: {
              npc: "npc.a",
              origin: "ceres",
              destination: "mars",
              opening_fare_minor: 1000,
              max_fare_minor: 2000,
              funding_minor: 3000,
            },
          },
        },
      } as JsonValue,
    };

    const econFull = previewBatchBundle([bbGoodsFile, bbLaneFile, bbPassFile], "economic_boom_pass");
    expect(econFull.affectedFiles).toHaveLength(bbSec.economicBoomFull.affectedFileCount);
    expect(econFull.totalFieldsChanged).toBe(bbSec.economicBoomFull.totalFieldsChanged);
    expect(econFull.activeStepCount).toBe(bbSec.economicBoomFull.activeStepCount);
    expect(econFull.maxFileChanges).toBe(bbSec.economicBoomFull.maxFileChanges);
    expect(econFull.guardrails.map((g) => g.code)).toEqual(bbSec.economicBoomFull.guardrailCodes);
    expect(econFull.safetyGrade).toBe(bbSec.economicBoomFull.safetyGrade);
    const outGoods = (econFull.affectedFiles[0]!.nextDoc as { goods: Array<{ reference_major: number }> }).goods;
    expect(outGoods[0]!.reference_major).toBe(bbSec.economicBoomFull.ironOreAfter);
    expect(outGoods[1]!.reference_major).toBe(bbSec.economicBoomFull.alloysAfter);
    const outLane = econFull.affectedFiles[1]!.nextDoc as {
      entries: { ceres_port: { def: { orgs: Array<{ capital_major: number }> } } };
    };
    expect(outLane.entries.ceres_port.def.orgs[0]!.capital_major).toBe(bbSec.economicBoomFull.orgCapitalAfter);
    const outPass = econFull.affectedFiles[2]!.nextDoc as {
      entries: { p1: { def: { opening_fare_minor: number } } };
    };
    expect(outPass.entries.p1.def.opening_fare_minor).toBe(bbSec.economicBoomFull.openingFareAfter);

    const econPart = previewBatchBundle([bbGoodsFile], "economic_boom_pass");
    expect(econPart.affectedFiles).toHaveLength(bbSec.economicBoomGoodsOnly.affectedFileCount);
    expect(econPart.totalFieldsChanged).toBe(bbSec.economicBoomGoodsOnly.totalFieldsChanged);
    expect(econPart.activeStepCount).toBe(bbSec.economicBoomGoodsOnly.activeStepCount);
    expect(econPart.maxFileChanges).toBe(bbSec.economicBoomGoodsOnly.maxFileChanges);
    expect(econPart.guardrails.map((g) => g.code)).toEqual(bbSec.economicBoomGoodsOnly.guardrailCodes);
    expect(econPart.safetyGrade).toBe(bbSec.economicBoomGoodsOnly.safetyGrade);

    const bbUnitFile = {
      id: "tacsim.unit.line_tank",
      repoPath: "units/line_tank.json",
      currentDoc: {
        manifest: { id: "tacsim.unit.line_tank", version: 1 },
        entries: {
          "tacsim.unit.line_tank": {
            kind: "unit",
            def: {
              label: "Line Tank",
              class: "armour",
              sections: [
                { id: "hull", internals: 200, facets: [{ id: "front", armor: 400 }, { id: "left", armor: 200 }] },
              ],
            },
          },
        },
      } as JsonValue,
    };
    const bbWeapFile = {
      id: "tacsim.weapon.cannon_105",
      repoPath: "weapons/cannon_105.json",
      currentDoc: {
        manifest: { id: "tacsim.weapon.cannon_105", version: 1 },
        entries: {
          "tacsim.weapon.cannon_105": {
            kind: "weapon",
            def: { label: "105mm Cannon", cycle_ms: 15000, heat_per_shot: 20 },
          },
        },
      } as JsonValue,
    };
    const brawlerFull = previewBatchBundle([bbUnitFile, bbWeapFile], "durable_brawler_pass");
    expect(brawlerFull.affectedFiles).toHaveLength(bbSec.durableBrawlerFull.affectedFileCount);
    expect(brawlerFull.totalFieldsChanged).toBe(bbSec.durableBrawlerFull.totalFieldsChanged);
    expect(brawlerFull.activeStepCount).toBe(bbSec.durableBrawlerFull.activeStepCount);
    expect(brawlerFull.maxFileChanges).toBe(bbSec.durableBrawlerFull.maxFileChanges);
    expect(brawlerFull.guardrails.map((g) => g.code)).toEqual(bbSec.durableBrawlerFull.guardrailCodes);
    expect(brawlerFull.safetyGrade).toBe(bbSec.durableBrawlerFull.safetyGrade);
    const outUnit = brawlerFull.affectedFiles[0]!.nextDoc as {
      entries: { "tacsim.unit.line_tank": { def: { sections: Array<{ facets: Array<{ armor: number }> }> } } };
    };
    expect(outUnit.entries["tacsim.unit.line_tank"].def.sections[0]!.facets[0]!.armor).toBe(
      bbSec.durableBrawlerFull.frontArmorAfter,
    );
    const outWeap = brawlerFull.affectedFiles[1]!.nextDoc as {
      entries: { "tacsim.weapon.cannon_105": { def: { cycle_ms: number; heat_per_shot: number } } };
    };
    expect(outWeap.entries["tacsim.weapon.cannon_105"].def.cycle_ms).toBe(bbSec.durableBrawlerFull.cycleMsAfter);
    expect(outWeap.entries["tacsim.weapon.cannon_105"].def.heat_per_shot).toBe(bbSec.durableBrawlerFull.heatAfter);

    const bbEmpty = previewBatchBundle([], "high_lethality_pass");
    expect(bbEmpty.affectedFiles).toHaveLength(bbSec.emptyWorkspace.affectedFileCount);
    expect(bbEmpty.totalFieldsChanged).toBe(bbSec.emptyWorkspace.totalFieldsChanged);
    expect(bbEmpty.activeStepCount).toBe(bbSec.emptyWorkspace.activeStepCount);
    expect(bbEmpty.guardrails.map((g) => g.code)).toEqual(bbSec.emptyWorkspace.guardrailCodes);
    expect(bbEmpty.safetyGrade).toBe(bbSec.emptyWorkspace.safetyGrade);

    // Station Occupancy Auto-Rebalancer & Storefront Staffing Planner (engine #53)
    const occSec = FIXTURE.stationOccupancyAutoRebalance;
    const occStationDoc: JsonValue = {
      manifest: { id: "neighborhood.rebalance_hub", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: {
            name: "Rebalance Hub",
            floors: [
              { index: 0, name: "Dock Deck", z_offset_m: 0, height_m: 4.5 },
              { index: 1, name: "Ops Deck", z_offset_m: 4.5, height_m: 4.5 },
            ],
          },
        },
        "room.concourse": { kind: "room", def: { name: "Concourse", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[0, 0], [10, 10]] } } },
        "room.market": { kind: "room", def: { name: "Market", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[20, 0], [30, 10]] } } },
        "room.lounge": { kind: "room", def: { name: "Lounge", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[40, 0], [50, 10]] } } },
        "room.ops_hall": { kind: "room", def: { name: "Ops Hall", kind: "indoor", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[0, 0], [10, 10]] } } },
        "room.med_bay": { kind: "room", def: { name: "Med Bay", kind: "indoor", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[20, 0], [30, 10]] } } },
        "item.kiosk": { kind: "item", def: { name: "Exchange Kiosk", room: "room.market" } },
      },
    };
    const occBp = extractStationBlueprint(occStationDoc)!;
    const makeNpcOverlay = (entryId: string, name: string, room: string, codeBound = false) => ({
      packId: "tacsim.cast.rebalance_hub",
      entryId,
      name,
      room,
      tier: "minor",
      role: "station",
      persona: "",
      background: "",
      speechStyle: "",
      interfaces: [] as string[],
      commandRefs: [] as string[],
      codeBound,
      signatoryOf: [] as string[],
    });
    const occOverlays = {
      castPackId: "tacsim.cast.rebalance_hub",
      portId: null,
      portRooms: {},
      portOrgs: [],
      npcs: [
        makeNpcOverlay("npc.boss", "Harbor Boss", "room.concourse", true),
        makeNpcOverlay("npc.c1", "Clerk One", "room.concourse", false),
        makeNpcOverlay("npc.c2", "Clerk Two", "room.concourse", false),
        makeNpcOverlay("npc.c3", "Clerk Three", "room.concourse", false),
        makeNpcOverlay("npc.c4", "Clerk Four", "room.concourse", false),
        makeNpcOverlay("npc.lost", "Lost Broker", "room.deleted_wing", false),
      ],
      vendors: [],
      roomRoles: {},
    };
    const occPlan = planOccupancyRebalance(occBp, occOverlays);
    expect(occPlan.beforeLivelinessScore).toBe(occSec.beforeLivelinessScore);
    expect(occPlan.afterLivelinessScore).toBe(occSec.afterLivelinessScore);
    expect(occPlan.livelinessGain).toBe(occSec.livelinessGain);
    expect(occPlan.beforeCrowdedCount).toBe(occSec.beforeCrowdedCount);
    expect(occPlan.afterCrowdedCount).toBe(occSec.afterCrowdedCount);
    expect(occPlan.beforeUnstaffedCount).toBe(occSec.beforeUnstaffedCount);
    expect(occPlan.afterUnstaffedCount).toBe(occSec.afterUnstaffedCount);
    expect(occPlan.beforeOrphanCount).toBe(occSec.beforeOrphanCount);
    expect(occPlan.afterOrphanCount).toBe(occSec.afterOrphanCount);
    expect(occPlan.pinnedCodeBoundCount).toBe(occSec.pinnedCodeBoundCount);
    expect(occPlan.unresolvedCrowdedRooms).toBe(occSec.unresolvedCrowdedRooms);
    expect(
      occPlan.moves.map((m) => ({
        npcEntryId: m.npcEntryId,
        fromRoomId: m.fromRoomId,
        toRoomId: m.toRoomId,
        reason: m.reason,
      })),
    ).toEqual(occSec.moves);

    const occCastDoc: JsonValue = {
      manifest: { id: "tacsim.cast.rebalance_hub", version: 1 },
      entries: {
        "npc.boss": { kind: "npc", def: { name: "Harbor Boss", room: "room.concourse" } },
        "npc.c1": { kind: "npc", def: { name: "Clerk One", room: "room.concourse" } },
        "npc.lost": { kind: "npc", def: { name: "Lost Broker", room: "room.deleted_wing" } },
      },
    };
    const occApplied = applyOccupancyRebalanceToCastDoc(occCastDoc, occPlan);
    expect(occApplied.appliedCount).toBe(occSec.appliedCastMoves);
    const occCastEntries = (occApplied.doc as { entries: Record<string, { def: { room: string } }> }).entries;
    expect(occCastEntries["npc.boss"]!.def.room).toBe("room.concourse");
    expect(occCastEntries["npc.lost"]!.def.room).toBe("room.market");
    expect(occCastEntries["npc.c1"]!.def.room).toBe("room.med_bay");

    // Fleet Class Tier Budget Auditor & Power-Creep Auto-Normalizer (engine #54)
    const ftSec = FIXTURE.fleetClassTierBudgetAndNormalizer;
    const ftPeers = [
      { pack_id: "p1", repo_path: "units/scout.json", unit_id: "tacsim.unit.scout_tank", label: "Scout Tank", class: "armour", is_ship: false, total_armor: 600, total_internals: 150, section_count: 1, weapon_count: 1, interior_room_count: 0, dry_mass_t: 25, sections: ["hull"], weapon_slots: [], section_facets: {} },
      { pack_id: "p2", repo_path: "units/line.json", unit_id: "tacsim.unit.line_tank", label: "Line Tank", class: "armour", is_ship: false, total_armor: 1000, total_internals: 200, section_count: 1, weapon_count: 2, interior_room_count: 0, dry_mass_t: 45, sections: ["hull"], weapon_slots: [], section_facets: {} },
      { pack_id: "p3", repo_path: "units/heavy.json", unit_id: "tacsim.unit.heavy_mk1", label: "Heavy Tank", class: "armour", is_ship: false, total_armor: 1400, total_internals: 300, section_count: 1, weapon_count: 2, interior_room_count: 0, dry_mass_t: 65, sections: ["hull"], weapon_slots: [], section_facets: {} },
      { pack_id: "p4", repo_path: "units/dray.json", unit_id: "tacsim.unit.dray", label: "Dray Hauler", class: "hauler", is_ship: true, total_armor: 200, total_internals: 200, section_count: 1, weapon_count: 0, interior_room_count: 3, dry_mass_t: 250, sections: ["hull"], weapon_slots: [], section_facets: {} },
    ];
    const superTankDoc: JsonValue = {
      manifest: { id: "tacsim.pack.super_tank", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.super_tank": {
          kind: "unit",
          def: {
            label: "Super Tank",
            class: "armour",
            sections: [
              {
                id: "hull",
                internals: 400,
                facets: [
                  { id: "front", armor: 1200 },
                  { id: "left", armor: 600 },
                  { id: "right", armor: 600 },
                  { id: "rear", armor: 400 },
                ],
              },
            ],
            components: [
              { id: "main_gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
              { id: "coax", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.mg_coax" } },
            ],
          },
        },
      },
    };
    const ftBefore = auditFleetClassTiers(
      buildFleetBalanceReport(ftPeers, extractUnitShipModel(superTankDoc)),
    );
    const armBefore = ftBefore.classes.find((c) => c.unitClass === "armour")!;
    const haulBefore = ftBefore.classes.find((c) => c.unitClass === "hauler")!;
    expect(armBefore.medianArmor).toBe(ftSec.beforeNormalize.armourMedianArmor);
    expect(armBefore.medianInternals).toBe(ftSec.beforeNormalize.armourMedianInternals);
    expect(armBefore.medianEhp).toBe(ftSec.beforeNormalize.armourMedianEhp);
    expect(armBefore.spreadRatio).toBe(ftSec.beforeNormalize.armourSpreadRatio);
    expect(armBefore.overtunedIds).toEqual(ftSec.beforeNormalize.armourOvertunedIds);
    expect(armBefore.undertunedIds).toEqual(ftSec.beforeNormalize.armourUndertunedIds);
    expect(ftBefore.peerMedianArmor).toBe(ftSec.beforeNormalize.peerMedianArmor);
    expect(ftBefore.peerMedianInternals).toBe(ftSec.beforeNormalize.peerMedianInternals);
    expect(ftBefore.peerMedianEhp).toBe(ftSec.beforeNormalize.peerMedianEhp);
    expect(ftBefore.activeEhpDeltaPct).toBe(ftSec.beforeNormalize.activeEhpDeltaPct);
    expect(ftBefore.activeVerdict).toBe(ftSec.beforeNormalize.activeVerdict);
    expect(ftBefore.recommendedArmorScalePct).toBe(ftSec.beforeNormalize.recommendedArmorScalePct);
    expect(ftBefore.recommendedInternalsScalePct).toBe(ftSec.beforeNormalize.recommendedInternalsScalePct);
    expect(ftBefore.fleetBalanceScore).toBe(ftSec.beforeNormalize.fleetBalanceScore);

    const normRes = normalizeUnitToClassBudget(
      superTankDoc,
      ftBefore.peerMedianArmor,
      ftBefore.peerMedianInternals,
    );
    expect(normRes.changedFields).toBe(ftSec.afterNormalize.changedFields);
    expect(normRes.newTotalArmor).toBe(ftSec.afterNormalize.newTotalArmor);
    expect(normRes.newTotalInternals).toBe(ftSec.afterNormalize.newTotalInternals);
    const normFacets = (
      normRes.doc as {
        entries: { "tacsim.unit.super_tank": { def: { sections: Array<{ facets: Array<{ id: string; armor: number }> }> } } };
      }
    ).entries["tacsim.unit.super_tank"].def.sections[0]!.facets;
    expect(normFacets.find((f) => f.id === "front")?.armor).toBe(ftSec.afterNormalize.frontAfter);
    expect(normFacets.find((f) => f.id === "left")?.armor).toBe(ftSec.afterNormalize.leftAfter);
    expect(normFacets.find((f) => f.id === "right")?.armor).toBe(ftSec.afterNormalize.rightAfter);
    expect(normFacets.find((f) => f.id === "rear")?.armor).toBe(ftSec.afterNormalize.rearAfter);

    const ftAfter = auditFleetClassTiers(
      buildFleetBalanceReport(ftPeers, extractUnitShipModel(normRes.doc)),
    );
    const armAfter = ftAfter.classes.find((c) => c.unitClass === "armour")!;
    expect(ftAfter.activeEhp).toBe(ftSec.afterNormalize.activeEhp);
    expect(ftAfter.activeEhpDeltaPct).toBe(ftSec.afterNormalize.activeEhpDeltaPct);
    expect(ftAfter.activeVerdict).toBe(ftSec.afterNormalize.activeVerdict);
    expect(armAfter.spreadRatio).toBe(ftSec.afterNormalize.armourSpreadRatio);
    expect(ftAfter.fleetBalanceScore).toBe(ftSec.afterNormalize.fleetBalanceScore);

    // The cut of overlong station prose. A banned term and an empty text are the author's (B-055)
    const psSec = FIXTURE.stationProseAutoSanitizer;
    const dirtyProseDoc: JsonValue = {
      manifest: { id: "neighborhood.prose_test", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { name: "Prose Hub", floors: [{ index: 0, name: "Dock", z_offset_m: 0, height_m: 4.5 }] },
        },
        "room.r1": {
          kind: "room",
          def: {
            name: "Dock Gallery",
            kind: "indoor",
            short_desc: "You see warp ships on gravity plating.",
            desc: "You see a warp drive beside an android near alien cargo and FTL relays.",
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[0, 0], [10, 10]] },
            details: { console: "The teleport pad opens hyperspace lanes." },
          },
        },
        "room.r2": {
          kind: "room",
          def: {
            name: "Empty Hold",
            kind: "indoor",
            short_desc: "Empty hold.",
            desc: "",
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[20, 0], [30, 10]] },
            details: {},
          },
        },
        "room.r3": {
          kind: "room",
          def: {
            name: "Short Airlock",
            kind: "indoor",
            short_desc: "A".repeat(270),
            desc: "Tiny airlock.",
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[40, 0], [50, 10]] },
            details: {},
          },
        },
      },
    };
    const psLintBefore = lintStationProse(extractStationBlueprint(dirtyProseDoc));
    expect(psLintBefore.proseScore).toBe(psSec.beforeProseScore);
    expect(psLintBefore.findings).toHaveLength(psSec.beforeFindingCount);

    const psRes = cutLongStationProse(dirtyProseDoc);
    expect(psRes.roomsTouched).toBe(psSec.roomsTouched);
    expect(psRes.totalFixes).toBe(psSec.totalFixes);

    const psLintAfter = lintStationProse(extractStationBlueprint(psRes.doc));
    expect(psLintAfter.proseScore).toBe(psSec.afterProseScore);
    expect(psLintAfter.findings).toHaveLength(psSec.afterFindingCount);

    const psEntries = (
      psRes.doc as {
        entries: Record<string, { def: { short_desc: string; desc: string; details: Record<string, string> } }>;
      }
    ).entries;
    expect(psEntries["room.r1"]!.def.short_desc).toBe(psSec.r1ShortDescAfter);
    expect(psEntries["room.r1"]!.def.desc).toBe(psSec.r1DescAfter);
    expect(psEntries["room.r1"]!.def.details.console).toBe(psSec.r1ConsoleAfter);
    expect(psEntries["room.r2"]!.def.desc).toBe(psSec.r2DescAfter);
    expect(psEntries["room.r3"]!.def.short_desc.length).toBe(psSec.r3ShortDescLengthAfter);

    // Multi-Stop Outer-System Expedition & Frontier Mining Circuit Planner (engine #56)
    const oxSec = FIXTURE.outerExpeditionAndMiningCircuit;
    let oxDoc: JsonValue = {
      manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
      entries: {},
    };
    for (const pid of [
      "main_belt_metallic",
      "trojan_ice_cluster",
      "jovian_ice_moon",
      "kuiper_dwarf_world",
    ] as OuterBodyPresetId[]) {
      oxDoc = stampOuterBodyPreset(oxDoc, pid).doc;
    }

    const oxCircuit = planFrontierMiningCircuit(oxDoc, "main_belt_metallic", 0, 500, 3, 1.0, 80);
    expect(oxCircuit.waypoints).toEqual(oxSec.circuit500Mg.waypoints);
    expect(oxCircuit.legs).toHaveLength(oxSec.circuit500Mg.legCount);
    expect(oxCircuit.totalDistanceAu).toBe(oxSec.circuit500Mg.totalDistanceAu);
    expect(oxCircuit.totalFlightDays).toBe(oxSec.circuit500Mg.totalFlightDays);
    expect(oxCircuit.totalDwellDays).toBe(oxSec.circuit500Mg.totalDwellDays);
    expect(oxCircuit.totalMissionDays).toBe(oxSec.circuit500Mg.totalMissionDays);
    expect(oxCircuit.totalDeltaVKms).toBe(oxSec.circuit500Mg.totalDeltaVKms);
    expect(oxCircuit.totalPropellantT).toBe(oxSec.circuit500Mg.totalPropellantT);
    expect(oxCircuit.refuelStopCount).toBe(oxSec.circuit500Mg.refuelStopCount);
    expect(oxCircuit.refuelStopIds).toEqual(oxSec.circuit500Mg.refuelStopIds);
    expect(oxCircuit.strandedLegCount).toBe(oxSec.circuit500Mg.strandedLegCount);
    expect(oxCircuit.exceedsTankLegCount).toBe(oxSec.circuit500Mg.exceedsTankLegCount);
    expect(oxCircuit.oresSampled).toEqual(oxSec.circuit500Mg.oresSampled);
    expect(oxCircuit.feasibilityVerdict).toBe(oxSec.circuit500Mg.feasibilityVerdict);
    expect(oxCircuit.expeditionScore).toBe(oxSec.circuit500Mg.expeditionScore);

    const oxEco = planFrontierMiningCircuit(oxDoc, "main_belt_metallic", 0, 100, 3, 1.0, 80);
    expect(oxEco.totalDistanceAu).toBe(oxSec.circuit100MgEconomy.totalDistanceAu);
    expect(oxEco.totalFlightDays).toBe(oxSec.circuit100MgEconomy.totalFlightDays);
    expect(oxEco.totalMissionDays).toBe(oxSec.circuit100MgEconomy.totalMissionDays);
    expect(oxEco.totalPropellantT).toBe(oxSec.circuit100MgEconomy.totalPropellantT);
    expect(oxEco.refuelStopCount).toBe(oxSec.circuit100MgEconomy.refuelStopCount);
    expect(oxEco.feasibilityVerdict).toBe(oxSec.circuit100MgEconomy.feasibilityVerdict);
    expect(oxEco.expeditionScore).toBe(oxSec.circuit100MgEconomy.expeditionScore);

    const oxDeep = planOuterExpedition(
      oxDoc,
      ["main_belt_metallic", "trojan_ice_cluster", "jovian_ice_moon", "trojan_ice_cluster", "main_belt_metallic"],
      0,
      500,
      1.0,
      80,
    );
    expect(oxDeep.legs).toHaveLength(oxSec.deepStrandedRoute.legCount);
    expect(oxDeep.totalDistanceAu).toBe(oxSec.deepStrandedRoute.totalDistanceAu);
    expect(oxDeep.totalMissionDays).toBe(oxSec.deepStrandedRoute.totalMissionDays);
    expect(oxDeep.totalPropellantT).toBe(oxSec.deepStrandedRoute.totalPropellantT);
    expect(oxDeep.refuelStopCount).toBe(oxSec.deepStrandedRoute.refuelStopCount);
    expect(oxDeep.strandedLegCount).toBe(oxSec.deepStrandedRoute.strandedLegCount);
    expect(oxDeep.exceedsTankLegCount).toBe(oxSec.deepStrandedRoute.exceedsTankLegCount);
    expect(oxDeep.feasibilityVerdict).toBe(oxSec.deepStrandedRoute.feasibilityVerdict);
    expect(oxDeep.expeditionScore).toBe(oxSec.deepStrandedRoute.expeditionScore);

    const oxKuiper = planOuterExpedition(oxDoc, ["main_belt_metallic", "kuiper_dwarf_world"], 0, 1000, 1.0, 80);
    expect(oxKuiper.legs).toHaveLength(oxSec.kuiperExceedsTank.legCount);
    expect(oxKuiper.totalDistanceAu).toBe(oxSec.kuiperExceedsTank.totalDistanceAu);
    expect(oxKuiper.totalMissionDays).toBe(oxSec.kuiperExceedsTank.totalMissionDays);
    expect(oxKuiper.totalPropellantT).toBe(oxSec.kuiperExceedsTank.totalPropellantT);
    expect(oxKuiper.refuelStopCount).toBe(oxSec.kuiperExceedsTank.refuelStopCount);
    expect(oxKuiper.strandedLegCount).toBe(oxSec.kuiperExceedsTank.strandedLegCount);
    expect(oxKuiper.exceedsTankLegCount).toBe(oxSec.kuiperExceedsTank.exceedsTankLegCount);
    expect(oxKuiper.feasibilityVerdict).toBe(oxSec.kuiperExceedsTank.feasibilityVerdict);
    expect(oxKuiper.expeditionScore).toBe(oxSec.kuiperExceedsTank.expeditionScore);

    // Multi-Stage Supply-Chain BOM Rollup & Underwater Recipe Rebalancer (engine #57)
    const sbSec = FIXTURE.supplyChainBomAndUnderwaterRebalancer;
    const sbGoods: GoodCatalogEntry[] = [
      { id: "metal_ore", label: "Metal Ore", family: "ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: { "si.mass_kg": 1000 }, reference_major: 100 },
      { id: "metals", label: "Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 250 },
      { id: "alloys", label: "Alloys", family: "alloys", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 450 },
      { id: "fittings", label: "Fittings", family: "parts", class: "finished", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 800 },
    ];
    const sbDoc: JsonValue = {
      manifest: { id: "tacsim.industry.bom_test", version: 1, kind: "rules_definition" },
      entries: {
        "rec.smelt": { kind: "recipe", def: { label: "Smelt Metals", requires: ["tacsim.smelter"], work_units: 2, inputs: [{ commodity: "metal_ore", units: 2 }], outputs: [{ commodity: "metals", units: 1 }] } },
        "rec.alloy": { kind: "recipe", def: { label: "Forge Alloys", requires: ["tacsim.foundry"], work_units: 3, inputs: [{ commodity: "metals", units: 2 }], outputs: [{ commodity: "alloys", units: 1 }] } },
        "rec.fittings": { kind: "recipe", def: { label: "Machine Fittings", requires: ["tacsim.works"], work_units: 4, inputs: [{ commodity: "alloys", units: 1 }, { commodity: "metal_ore", units: 1 }], outputs: [{ commodity: "fittings", units: 1 }] } },
      },
    };
    const sbGraphBefore = buildSupplyChainGraph(sbDoc, sbGoods);
    expect(sbGraphBefore.underwaterRecipeIds).toEqual(sbSec.beforeFix.underwaterIds);
    const sbBomBefore = expandSupplyChainBom(sbGraphBefore, "fittings", 1);
    expect(sbBomBefore.chainDepth).toBe(sbSec.beforeFix.chainDepth);
    expect(sbBomBefore.hasCycle).toBe(sbSec.beforeFix.hasCycle);
    expect(sbBomBefore.rawFeedstock[0]?.units).toBe(sbSec.beforeFix.rawOreUnits);
    expect(sbBomBefore.totalRawCostCr).toBe(sbSec.beforeFix.totalRawCostCr);
    expect(sbBomBefore.targetValueCr).toBe(sbSec.beforeFix.targetValueCr);
    expect(sbBomBefore.endToEndMarginCr).toBe(sbSec.beforeFix.endToEndMarginCr);
    expect(sbBomBefore.endToEndMarginPct).toBe(sbSec.beforeFix.endToEndMarginPct);
    expect(sbBomBefore.totalChainWorkUnits).toBe(sbSec.beforeFix.totalChainWorkUnits);
    expect(sbBomBefore.endToEndCrPerHour).toBe(sbSec.beforeFix.endToEndCrPerHour);

    // Passenger Charter Route Yield, Corridor Symmetry & Crew Duty Coverage Matrix (engine #59)
    const ccSec = FIXTURE.charterCoverageAndYield;
    const ccDoc: JsonValue = {
      manifest: { id: "tacsim.charters.ceres_mix", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.ilya": {
          kind: "npc",
          def: {
            name: "Ilya Mendes",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: ["+sortie"] },
          },
        },
        "crew.ilya": {
          kind: "crew_offer",
          def: {
            npc: "npc.ilya",
            terms: { schema: 1, port: "ceres", mission_scope: "subordinate_operator", duties: ["mining", "recovery"] },
          },
        },
        "npc.nadia": {
          kind: "npc",
          def: {
            name: "Nadia Okafor",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: ["+passage"] },
          },
        },
        "passenger.nadia": {
          kind: "passenger",
          def: {
            npc: "npc.nadia",
            origin: "ceres",
            destination: "stickney",
            opening_fare_minor: 30000,
            max_fare_minor: 50000,
            funding_minor: 55000,
          },
        },
        "npc.tomas": {
          kind: "npc",
          def: {
            name: "Tomas Lind",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: ["+passage"] },
          },
        },
        "passenger.tomas": {
          kind: "passenger",
          def: {
            npc: "npc.tomas",
            origin: "ceres",
            destination: "vesta",
            opening_fare_minor: 40000,
            max_fare_minor: 55000,
            funding_minor: 60000,
          },
        },
      },
    };
    const ccBefore = analyzeCharterCoverageAndYield(ccDoc);
    expect(ccBefore.crewCount).toBe(ccSec.beforeSeed.crewCount);
    expect(ccBefore.passengerCount).toBe(ccSec.beforeSeed.passengerCount);
    expect(ccBefore.coveredDutyCount).toBe(ccSec.beforeSeed.coveredDutyCount);
    expect(ccBefore.dutyCoveragePct).toBe(ccSec.beforeSeed.dutyCoveragePct);
    expect(ccBefore.missingDuties).toEqual(ccSec.beforeSeed.missingDuties);
    expect(ccBefore.distinctDirectedRouteCount).toBe(ccSec.beforeSeed.distinctDirectedRouteCount);
    expect(ccBefore.outboundOnlyRoutes).toEqual(ccSec.beforeSeed.outboundOnlyRoutes);
    expect(ccBefore.returnCoveragePct).toBe(ccSec.beforeSeed.returnCoveragePct);
    expect(ccBefore.totalOpeningFarePoolCr).toBe(ccSec.beforeSeed.totalOpeningFarePoolCr);
    expect(ccBefore.totalMaxFarePoolCr).toBe(ccSec.beforeSeed.totalMaxFarePoolCr);
    expect(ccBefore.totalFundingPoolCr).toBe(ccSec.beforeSeed.totalFundingPoolCr);
    expect(ccBefore.avgOpeningFareCr).toBe(ccSec.beforeSeed.avgOpeningFareCr);
    expect(ccBefore.avgMaxFareCr).toBe(ccSec.beforeSeed.avgMaxFareCr);
    expect(ccBefore.avgHeadroomPct).toBe(ccSec.beforeSeed.avgHeadroomPct);
    const nadiaRow = ccBefore.routes.find((r) => r.entryId === "passenger.nadia")!;
    expect(nadiaRow.negotiationHeadroomCr).toBe(ccSec.beforeSeed.nadiaHeadroomCr);
    expect(nadiaRow.headroomPct).toBe(ccSec.beforeSeed.nadiaHeadroomPct);
    expect(nadiaRow.bankrollBufferCr).toBe(ccSec.beforeSeed.nadiaBufferCr);
    const tomasRow = ccBefore.routes.find((r) => r.entryId === "passenger.tomas")!;
    expect(tomasRow.negotiationHeadroomCr).toBe(ccSec.beforeSeed.tomasHeadroomCr);
    expect(tomasRow.headroomPct).toBe(ccSec.beforeSeed.tomasHeadroomPct);
    expect(ccBefore.charterReadinessScore).toBe(ccSec.beforeSeed.charterReadinessScore);

    // Mining Tool 9-Cell Field Envelope Benchmark & Same-Role Preset Ranker (engine #61)
    const mbSec = FIXTURE.miningToolBenchmarkAndPresetRanker;
    const mbDrillDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.slow_drill",
      label: "Worn Drill",
      role: { drill: { cycle_s: 3600, rock_factor: 2, energy_cu: 4000, yield_t: { lean: 1, fair: 1, rich: 2 } } },
    };
    const mbBatDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.short_battery",
      label: "Short Cell",
      role: { battery: { capacity_cu: 16000, bay_recharge_cu_per_ic_hour: 25000, drive_cu_per_nominal_cell: 20, reserve_permille: 100 } },
    };
    const mbDrillB = benchmarkMiningToolMatrix(mbDrillDoc, { shiftHours: 8 });
    expect(mbDrillB.reachableCellCount).toBe(mbSec.drillBefore.reachableCellCount);
    expect(mbDrillB.avgTonnesPerHour).toBe(mbSec.drillBefore.avgTonnesPerHour);
    expect(mbDrillB.avgShiftRevenueCr).toBe(mbSec.drillBefore.avgShiftRevenueCr);
    expect(mbDrillB.peakShiftRevenueCr).toBe(mbSec.drillBefore.peakShiftRevenueCr);
    expect(mbDrillB.bestCellLabel).toBe(mbSec.drillBefore.bestCellLabel);
    expect(mbDrillB.dominantBottleneck).toBe(mbSec.drillBefore.dominantBottleneck);
    expect(mbDrillB.presetBenchmarks.map((p) => p.presetId)).toEqual(mbSec.drillBefore.presetOrder);
    expect(mbDrillB.presetBenchmarks.map((p) => p.avgShiftRevenueCr)).toEqual(mbSec.drillBefore.presetAvgRevenues);
    expect(mbDrillB.bestPresetId).toBe(mbSec.drillBefore.bestPresetId);
    expect(mbDrillB.revenueDeltaVsBestPresetCr).toBe(mbSec.drillBefore.revenueDeltaVsBestPresetCr);
    expect(mbDrillB.currentRank).toBe(mbSec.drillBefore.currentRank);
    expect(mbDrillB.benchmarkScore).toBe(mbSec.drillBefore.benchmarkScore);

    const mbDrillOpt = applyOptimalMiningPreset(mbDrillDoc, { shiftHours: 8 });
    expect(mbDrillOpt.appliedPresetId).toBe(mbSec.drillAfter.appliedPresetId);
    expect(mbDrillOpt.expectedGainCr).toBe(mbSec.drillAfter.expectedGainCr);
    expect(applyOptimalMiningPreset(mbDrillOpt.doc, { shiftHours: 8 }).appliedPresetId).toBe("");
    const mbDrillA = benchmarkMiningToolMatrix(mbDrillOpt.doc, { shiftHours: 8 });
    expect(mbDrillA.avgTonnesPerHour).toBe(mbSec.drillAfter.avgTonnesPerHour);
    expect(mbDrillA.avgShiftRevenueCr).toBe(mbSec.drillAfter.avgShiftRevenueCr);
    expect(mbDrillA.peakShiftRevenueCr).toBe(mbSec.drillAfter.peakShiftRevenueCr);
    expect(mbDrillA.currentRank).toBe(mbSec.drillAfter.currentRank);
    expect(mbDrillA.benchmarkScore).toBe(mbSec.drillAfter.benchmarkScore);

    const mbBatB = benchmarkMiningToolMatrix(mbBatDoc, { shiftHours: 8 });
    expect(mbBatB.reachableCellCount).toBe(mbSec.batteryBefore.reachableCellCount);
    expect(mbBatB.avgTonnesPerHour).toBe(mbSec.batteryBefore.avgTonnesPerHour);
    expect(mbBatB.avgShiftRevenueCr).toBe(mbSec.batteryBefore.avgShiftRevenueCr);
    expect(mbBatB.peakShiftRevenueCr).toBe(mbSec.batteryBefore.peakShiftRevenueCr);
    expect(mbBatB.rangeLimitedCount).toBe(mbSec.batteryBefore.rangeLimitedCount);
    expect(mbBatB.batteryLimitedCount).toBe(mbSec.batteryBefore.batteryLimitedCount);
    expect(mbBatB.dominantBottleneck).toBe(mbSec.batteryBefore.dominantBottleneck);
    expect(mbBatB.presetBenchmarks.map((p) => p.presetId)).toEqual(mbSec.batteryBefore.presetOrder);
    expect(mbBatB.presetBenchmarks.map((p) => p.avgShiftRevenueCr)).toEqual(mbSec.batteryBefore.presetAvgRevenues);
    expect(mbBatB.bestPresetId).toBe(mbSec.batteryBefore.bestPresetId);
    expect(mbBatB.revenueDeltaVsBestPresetCr).toBe(mbSec.batteryBefore.revenueDeltaVsBestPresetCr);
    expect(mbBatB.currentRank).toBe(mbSec.batteryBefore.currentRank);
    expect(mbBatB.benchmarkScore).toBe(mbSec.batteryBefore.benchmarkScore);

    const mbBatOpt = applyOptimalMiningPreset(mbBatDoc, { shiftHours: 8 });
    expect(mbBatOpt.appliedPresetId).toBe(mbSec.batteryAfter.appliedPresetId);
    expect(mbBatOpt.expectedGainCr).toBe(mbSec.batteryAfter.expectedGainCr);
    const mbBatA = benchmarkMiningToolMatrix(mbBatOpt.doc, { shiftHours: 8 });
    expect(mbBatA.reachableCellCount).toBe(mbSec.batteryAfter.reachableCellCount);
    expect(mbBatA.avgTonnesPerHour).toBe(mbSec.batteryAfter.avgTonnesPerHour);
    expect(mbBatA.avgShiftRevenueCr).toBe(mbSec.batteryAfter.avgShiftRevenueCr);
    expect(mbBatA.peakShiftRevenueCr).toBe(mbSec.batteryAfter.peakShiftRevenueCr);
    expect(mbBatA.bestCellLabel).toBe(mbSec.batteryAfter.bestCellLabel);
    expect(mbBatA.dominantBottleneck).toBe(mbSec.batteryAfter.dominantBottleneck);
    expect(mbBatA.currentRank).toBe(mbSec.batteryAfter.currentRank);
    expect(mbBatA.benchmarkScore).toBe(mbSec.batteryAfter.benchmarkScore);

    // Rhai Mind Script Call-Graph Reachability, Memory Hygiene & Dead-Function Pruner (engine #63)
    {
      const cgSec = FIXTURE.mindScriptCallGraphAndPruner;
      const cgDirty = [
        "fn helper_live(v) {",
        "    return contact(v, 1);",
        "}",
        "",
        "fn dead_legacy_scan(v) {",
        "    let x = range_to(v, 0);",
        "    return x;",
        "}",
        "",
        "fn dead_helper_chain(v) {",
        "    return dead_legacy_scan(v);",
        "}",
        "",
        "fn think(v, c) {",
        "    this.last_target = 1;",
        "    let prev = this.last_target;",
        "    this.unused_debug = 42;",
        "    let ghost = this.never_set;",
        "    let foe = this.helper_live(v);",
        "    if foe != () && prev > 0 && ghost == () {",
        "        lock(foe.id);",
        "        fire(0, 1);",
        "    }",
        "    trace(\"ok\");",
        "}",
      ].join("\n");
      const cgBefore = auditMindCallGraph(cgDirty);
      expect(cgBefore.definedFunctions).toEqual(cgSec.beforePrune.definedFunctions);
      expect(cgBefore.reachableFunctions).toEqual(cgSec.beforePrune.reachableFunctions);
      expect(cgBefore.deadFunctions).toEqual(cgSec.beforePrune.deadFunctions);
      expect(cgBefore.callEdgeCount).toBe(cgSec.beforePrune.callEdgeCount);
      expect(cgBefore.maxCallDepth).toBe(cgSec.beforePrune.maxCallDepth);
      expect(cgBefore.hasRecursion).toBe(cgSec.beforePrune.hasRecursion);
      expect(cgBefore.writtenMemoryKeys).toEqual(cgSec.beforePrune.writtenMemoryKeys);
      expect(cgBefore.readMemoryKeys).toEqual(cgSec.beforePrune.readMemoryKeys);
      expect(cgBefore.writeOnlyMemoryKeys).toEqual(cgSec.beforePrune.writeOnlyMemoryKeys);
      expect(cgBefore.uninitializedMemoryReads).toEqual(cgSec.beforePrune.uninitializedMemoryReads);
      expect(cgBefore.cyclomaticComplexity).toBe(cgSec.beforePrune.cyclomaticComplexity);
      expect(cgBefore.qualityScore).toBe(cgSec.beforePrune.qualityScore);

      const cgPruned = pruneDeadMindFunctions(cgDirty);
      expect(cgPruned.prunedFunctions).toEqual(cgSec.afterPrune.prunedFunctions);
      expect(cgPruned.bytesSaved).toBe(cgSec.afterPrune.bytesSaved);
      expect(pruneDeadMindFunctions(cgPruned.source).prunedFunctions).toHaveLength(
        cgSec.afterPrune.secondPruneCount,
      );
      const cgAfter = auditMindCallGraph(cgPruned.source);
      expect(cgAfter.deadFunctions).toHaveLength(0);
      expect(cgAfter.qualityScore).toBe(cgSec.afterPrune.qualityScore);

      const cgRec = auditMindCallGraph(
        ["fn ping(n) { return pong(n); }", "fn pong(n) { return ping(n); }", "fn think(v, c) { ping(1); hold(); }"].join("\n"),
      );
      expect(cgRec.hasRecursion).toBe(cgSec.recursionCase.hasRecursion);
      expect(cgRec.maxCallDepth).toBe(cgSec.recursionCase.maxCallDepth);
      expect(cgRec.qualityScore).toBe(cgSec.recursionCase.qualityScore);
    }

    // Station Structural Resilience (Articulation Chokes, Bridge Corridors & 1-Click Bypass Linker, engine #64)
    {
      const srSec = FIXTURE.stationStructuralResilienceAndBypass;
      const spineDoc: JsonValue = {
        manifest: { id: "neighborhood.resilience_test", version: 1, kind: "neighborhood" },
        entries: {
          "structure.hub": {
            kind: "structure",
            def: {
              name: "Spine Hub",
              floors: [
                { index: 0, name: "Dock Deck", z_offset_m: 0, height_m: 4.5 },
                { index: 1, name: "Ops Deck", z_offset_m: 4.5, height_m: 4.5 },
              ],
            },
          },
          "room.airlock": { kind: "room", def: { name: "Docking Airlock", kind: "indoor", markers: ["port.dock"], surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[0, 0], [10, 10]] } } },
          "room.concourse": { kind: "room", def: { name: "Central Concourse", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[20, 0], [30, 10]] } } },
          "room.market": { kind: "room", def: { name: "Market Hall", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[40, 0], [50, 10]] } } },
          "room.clinic": { kind: "room", def: { name: "Med Bay", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[40, 20], [50, 30]] } } },
          "room.reactor": { kind: "room", def: { name: "Reactor Bay", kind: "indoor", surface: { floor: ["structure.hub", 0] }, footprint: { rect: [[60, 0], [70, 10]] } } },
          "room.ops": { kind: "room", def: { name: "Operations Deck", kind: "indoor", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[20, 0], [30, 10]] } } },
          "exit.e1": { kind: "exit", def: { from: "room.airlock", to: "room.concourse", names: ["east", "west"], portal: { mode: "door" } } },
          "exit.e2": { kind: "exit", def: { from: "room.concourse", to: "room.market", names: ["east", "west"], portal: { mode: "door" } } },
          "exit.e3": { kind: "exit", def: { from: "room.market", to: "room.clinic", names: ["north", "south"], portal: { mode: "door" } } },
          "exit.e4": { kind: "exit", def: { from: "room.market", to: "room.reactor", names: ["east", "west"], portal: { mode: "door" } } },
          "exit.e5": { kind: "exit", def: { from: "room.concourse", to: "room.ops", names: ["up", "down"], portal: { mode: "stair" } } },
        },
      };

      const srBefore = analyzeStationStructuralResilience(extractStationBlueprint(spineDoc));
      expect(srBefore.publicRoomCount).toBe(srSec.beforeBypass.publicRoomCount);
      expect(srBefore.reachablePublicCount).toBe(srSec.beforeBypass.reachablePublicCount);
      expect(srBefore.singleEgressRisk).toBe(srSec.beforeBypass.singleEgressRisk);
      expect(srBefore.articulationPoints.map((p) => p.roomId)).toEqual(srSec.beforeBypass.articulationRoomIds);
      expect(srBefore.articulationPoints.map((p) => p.isolatedCount)).toEqual(srSec.beforeBypass.articulationIsolatedCounts);
      expect(srBefore.bridgeCorridors.map((b) => b.exitId)).toEqual(srSec.beforeBypass.bridgeExitIds);
      expect(srBefore.vulnerableRoomIds).toHaveLength(srSec.beforeBypass.vulnerableRoomCount);
      expect(srBefore.redundantRoomCount).toBe(srSec.beforeBypass.redundantRoomCount);
      expect(srBefore.redundancyPct).toBe(srSec.beforeBypass.redundancyPct);
      expect(srBefore.resilienceScore).toBe(srSec.beforeBypass.resilienceScore);
      expect(srBefore.recommendedBypass?.fromRoomId).toBe(srSec.beforeBypass.recFromRoomId);
      expect(srBefore.recommendedBypass?.toRoomId).toBe(srSec.beforeBypass.recToRoomId);
      expect(srBefore.recommendedBypass?.targetChokeId).toBe(srSec.beforeBypass.recTargetChokeId);
      expect(srBefore.recommendedBypass?.sameDeck).toBe(srSec.beforeBypass.recSameDeck);
      expect(srBefore.recommendedBypass?.distanceM).toBe(srSec.beforeBypass.recDistanceM);

      const bp1 = linkRedundantBypassCorridor(spineDoc);
      expect(bp1.exitId.length).toBeGreaterThan(0);
      expect(bp1.fromRoomId).toBe(srSec.beforeBypass.recFromRoomId);
      expect(bp1.toRoomId).toBe(srSec.beforeBypass.recToRoomId);
      expect(bp1.bypassedChokeId).toBe(srSec.beforeBypass.recTargetChokeId);

      const srAfter1 = analyzeStationStructuralResilience(extractStationBlueprint(bp1.doc));
      expect(srAfter1.articulationPoints.map((p) => p.roomId)).toEqual(srSec.afterFirstBypass.articulationRoomIds);
      expect(srAfter1.articulationPoints.map((p) => p.isolatedCount)).toEqual(srSec.afterFirstBypass.articulationIsolatedCounts);
      expect(srAfter1.bridgeCorridors.map((b) => b.exitId)).toEqual(srSec.afterFirstBypass.bridgeExitIds);
      expect(srAfter1.redundantRoomCount).toBe(srSec.afterFirstBypass.redundantRoomCount);
      expect(srAfter1.redundancyPct).toBe(srSec.afterFirstBypass.redundancyPct);
      expect(srAfter1.resilienceScore).toBe(srSec.afterFirstBypass.resilienceScore);
      expect(srAfter1.recommendedBypass?.fromRoomId).toBe(srSec.afterFirstBypass.nextRecFromRoomId);
      expect(srAfter1.recommendedBypass?.toRoomId).toBe(srSec.afterFirstBypass.nextRecToRoomId);
      expect(srAfter1.recommendedBypass?.targetChokeId).toBe(srSec.afterFirstBypass.nextRecTargetChokeId);
      expect(srAfter1.recommendedBypass?.distanceM).toBe(srSec.afterFirstBypass.nextRecDistanceM);

      const bp2 = linkRedundantBypassCorridor(bp1.doc);
      expect(bp2.exitId.length).toBeGreaterThan(0);
      const srAfter2 = analyzeStationStructuralResilience(extractStationBlueprint(bp2.doc));
      expect(srAfter2.articulationPoints).toHaveLength(srSec.afterSecondBypass.articulationCount);
      expect(srAfter2.bridgeCorridors).toHaveLength(srSec.afterSecondBypass.bridgeCount);
      expect(srAfter2.redundantRoomCount).toBe(srSec.afterSecondBypass.redundantRoomCount);
      expect(srAfter2.redundancyPct).toBe(srSec.afterSecondBypass.redundancyPct);
      expect(srAfter2.resilienceScore).toBe(srSec.afterSecondBypass.resilienceScore);

      const ringDoc: JsonValue = {
        manifest: { id: "neighborhood.ring_hub", version: 1, kind: "neighborhood" },
        entries: {
          "structure.ring": { kind: "structure", def: { name: "Ring", floors: [{ index: 0, name: "Main", z_offset_m: 0, height_m: 4 }] } },
          "room.airlock_a": { kind: "room", def: { name: "Airlock A", kind: "indoor", markers: ["port.dock"], surface: { floor: ["structure.ring", 0] }, footprint: { rect: [[0, 0], [10, 10]] } } },
          "room.airlock_b": { kind: "room", def: { name: "Airlock B", kind: "indoor", markers: ["airlock"], surface: { floor: ["structure.ring", 0] }, footprint: { rect: [[20, 20], [30, 30]] } } },
          "room.hall_n": { kind: "room", def: { name: "North Hall", kind: "indoor", surface: { floor: ["structure.ring", 0] }, footprint: { rect: [[20, 0], [30, 10]] } } },
          "room.hall_s": { kind: "room", def: { name: "South Hall", kind: "indoor", surface: { floor: ["structure.ring", 0] }, footprint: { rect: [[0, 20], [10, 30]] } } },
          "exit.r1": { kind: "exit", def: { from: "room.airlock_a", to: "room.hall_n", names: ["e", "w"] } },
          "exit.r2": { kind: "exit", def: { from: "room.hall_n", to: "room.airlock_b", names: ["s", "n"] } },
          "exit.r3": { kind: "exit", def: { from: "room.airlock_b", to: "room.hall_s", names: ["w", "e"] } },
          "exit.r4": { kind: "exit", def: { from: "room.hall_s", to: "room.airlock_a", names: ["n", "s"] } },
        },
      };
      const srRing = analyzeStationStructuralResilience(extractStationBlueprint(ringDoc));
      expect(srRing.singleEgressRisk).toBe(srSec.dualEgressRing.singleEgressRisk);
      expect(srRing.articulationPoints).toHaveLength(srSec.dualEgressRing.articulationCount);
      expect(srRing.bridgeCorridors).toHaveLength(srSec.dualEgressRing.bridgeCount);
      expect(srRing.redundantRoomCount).toBe(srSec.dualEgressRing.redundantRoomCount);
      expect(srRing.redundancyPct).toBe(srSec.dualEgressRing.redundancyPct);
      expect(srRing.resilienceScore).toBe(srSec.dualEgressRing.resilienceScore);
      expect(srRing.recommendedBypass).toBeNull();
    }

    // Ship Mission Endurance Delta-V Envelope & 1-Click Tank/Provisions Auto-Sizer (engine #66)
    {
      const smSec = FIXTURE.shipMissionEnvelopeAndTankSizer;
      const courierDoc: JsonValue = {
        manifest: { id: "tacsim.pack.belt_courier", version: 1 },
        entries: {
          "tacsim.unit.belt_courier": {
            kind: "unit",
            def: {
              label: "Belt Courier",
              class: "hauler",
              logistics: {
                dry_mass_t: 240,
                stowage: {
                  cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 100000 } },
                  propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 30000, "si.volume_l": 30000 } },
                  provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 60, "si.volume_l": 150 } },
                },
                berths: 4,
                occupant_allowance_kg: 100,
                payload_ceiling_kg: 132000,
                drive: {
                  class: "coast_hauler",
                  law: { flip: { accel_mg: 500, exhaust_kms: 15000, landing_accel_mg: 50 } },
                },
              },
            },
          },
        },
      };

      const smInB = analyzeShipMissionEnvelope(courierDoc, "inner_corridor");
      expect(smInB.hasMissionProfile).toBe(true);
      expect(smInB.loadCurve).toHaveLength(5);
      expect(smInB.wetToDryMassRatio).toBe(smSec.innerBefore.wetToDryMassRatio);
      expect(smInB.propellantMassFractionPct).toBe(smSec.innerBefore.propellantMassFractionPct);
      expect(smInB.unladenDeltaVKms).toBe(smSec.innerBefore.unladenDeltaVKms);
      expect(smInB.fullLoadDeltaVKms).toBe(smSec.innerBefore.fullLoadDeltaVKms);
      expect(smInB.unladenMaxRangeAu).toBe(smSec.innerBefore.unladenMaxRangeAu);
      expect(smInB.fullLoadMaxRangeAu).toBe(smSec.innerBefore.fullLoadMaxRangeAu);
      expect(smInB.fullLoadRoundTripAu).toBe(smSec.innerBefore.fullLoadRoundTripAu);
      expect(smInB.oneWayClearedCount).toBe(smSec.innerBefore.oneWayClearedCount);
      expect(smInB.roundTripClearedCount).toBe(smSec.innerBefore.roundTripClearedCount);
      expect(smInB.requiredPropellantT).toBe(smSec.innerBefore.requiredPropellantT);
      expect(smInB.propellantDeficitT).toBe(smSec.innerBefore.propellantDeficitT);
      expect(smInB.requiredProvisionsKg).toBe(smSec.innerBefore.requiredProvisionsKg);
      expect(smInB.provisionsDeficitKg).toBe(smSec.innerBefore.provisionsDeficitKg);
      expect(smInB.enduranceScore).toBe(smSec.innerBefore.enduranceScore);

      const inSized = autoSizeShipForMission(courierDoc, "inner_corridor");
      expect(inSized.resized).toBe(true);
      expect(inSized.nextPropellantT).toBe(smSec.innerAfter.nextPropellantT);
      expect(inSized.nextProvisionsKg).toBe(smSec.innerAfter.nextProvisionsKg);
      expect(inSized.nextPayloadCeilingKg).toBe(smSec.innerAfter.nextPayloadCeilingKg);
      expect(auditShipLogisticsRail(inSized.doc).errorCount).toBe(0);
      expect(autoSizeShipForMission(inSized.doc, "inner_corridor").resized).toBe(false);

      const smInA = analyzeShipMissionEnvelope(inSized.doc, "inner_corridor");
      expect(smInA.wetToDryMassRatio).toBe(smSec.innerAfter.wetToDryMassRatio);
      expect(smInA.propellantMassFractionPct).toBe(smSec.innerAfter.propellantMassFractionPct);
      expect(smInA.fullLoadDeltaVKms).toBe(smSec.innerAfter.fullLoadDeltaVKms);
      expect(smInA.fullLoadMaxRangeAu).toBe(smSec.innerAfter.fullLoadMaxRangeAu);
      expect(smInA.fullLoadRoundTripAu).toBe(smSec.innerAfter.fullLoadRoundTripAu);
      expect(smInA.oneWayClearedCount).toBe(smSec.innerAfter.oneWayClearedCount);
      expect(smInA.roundTripClearedCount).toBe(smSec.innerAfter.roundTripClearedCount);
      expect(smInA.enduranceScore).toBe(smSec.innerAfter.enduranceScore);

      const smDeepB = analyzeShipMissionEnvelope(inSized.doc, "deep_roundtrip");
      expect(smDeepB.requiredPropellantT).toBe(smSec.deepBefore.requiredPropellantT);
      expect(smDeepB.propellantDeficitT).toBe(smSec.deepBefore.propellantDeficitT);
      expect(smDeepB.enduranceScore).toBe(smSec.deepBefore.enduranceScore);

      const deepSized = autoSizeShipForMission(inSized.doc, "deep_roundtrip");
      expect(deepSized.resized).toBe(true);
      expect(deepSized.nextPropellantT).toBe(smSec.deepAfter.nextPropellantT);
      expect(deepSized.nextPayloadCeilingKg).toBe(smSec.deepAfter.nextPayloadCeilingKg);
      expect(auditShipLogisticsRail(deepSized.doc).errorCount).toBe(0);

      const smDeepA = analyzeShipMissionEnvelope(deepSized.doc, "deep_roundtrip");
      expect(smDeepA.wetToDryMassRatio).toBe(smSec.deepAfter.wetToDryMassRatio);
      expect(smDeepA.propellantMassFractionPct).toBe(smSec.deepAfter.propellantMassFractionPct);
      expect(smDeepA.unladenDeltaVKms).toBe(smSec.deepAfter.unladenDeltaVKms);
      expect(smDeepA.fullLoadDeltaVKms).toBe(smSec.deepAfter.fullLoadDeltaVKms);
      expect(smDeepA.unladenMaxRangeAu).toBe(smSec.deepAfter.unladenMaxRangeAu);
      expect(smDeepA.fullLoadMaxRangeAu).toBe(smSec.deepAfter.fullLoadMaxRangeAu);
      expect(smDeepA.fullLoadRoundTripAu).toBe(smSec.deepAfter.fullLoadRoundTripAu);
      expect(smDeepA.oneWayClearedCount).toBe(smSec.deepAfter.oneWayClearedCount);
      expect(smDeepA.roundTripClearedCount).toBe(smSec.deepAfter.roundTripClearedCount);
      expect(smDeepA.enduranceScore).toBe(smSec.deepAfter.enduranceScore);
    }

    // Goods Catalog Value-Chain Price-Tier Inversion Auditor & 1-Click Normalizer (engine #67)
    {
      const gvSec = FIXTURE.goodsValueChainAndPriceNormalizer;
      const dirtyGoodsDoc: JsonValue = {
        version: 10,
        goods: [
          { id: "metal_ore", label: "Metal Ore", family: "metals", class: "trade", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 500 }, reference_major: 70 },
          { id: "metals", label: "Metal Concentrate", family: "metals", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 400 }, reference_major: 140 },
          { id: "ice_ore", label: "Ice Ore", family: "volatiles", class: "trade", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 }, reference_major: 50 },
          { id: "volatiles", label: "Water Ice", family: "volatiles", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1400 }, reference_major: 40 },
          { id: "rare_ingot", label: "Rare Ingot", family: "exotics", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 300 }, reference_major: 4000 },
        ],
      };

      const gvBefore = analyzeGoodsValueChain(dirtyGoodsDoc);
      expect(gvBefore.totalAnalyzedGoods).toBe(gvSec.beforeNormalize.totalAnalyzedGoods);
      expect(gvBefore.oreCount).toBe(gvSec.beforeNormalize.oreCount);
      expect(gvBefore.refinedCount).toBe(gvSec.beforeNormalize.refinedCount);
      expect(gvBefore.oreAvgCrPerTonne).toBe(gvSec.beforeNormalize.oreAvgCrPerTonne);
      expect(gvBefore.refinedAvgCrPerTonne).toBe(gvSec.beforeNormalize.refinedAvgCrPerTonne);
      expect(gvBefore.overallRefinedToOreRatio).toBe(gvSec.beforeNormalize.overallRefinedToOreRatio);
      expect(gvBefore.healthyLinkCount).toBe(gvSec.beforeNormalize.healthyLinkCount);
      expect(gvBefore.underBreakEvenCount).toBe(gvSec.beforeNormalize.underBreakEvenCount);
      expect(gvBefore.invertedLinkCount).toBe(gvSec.beforeNormalize.invertedLinkCount);
      expect(gvBefore.holdOutlierCount).toBe(gvSec.beforeNormalize.holdOutlierCount);
      expect(gvBefore.links[0]?.millRatio).toBe(gvSec.beforeNormalize.metalsLinkRatio);
      expect(gvBefore.links[0]?.status).toBe(gvSec.beforeNormalize.metalsLinkStatus);
      expect(gvBefore.links[0]?.recommendedRefMajor).toBe(gvSec.beforeNormalize.metalsRecommendedMajor);
      expect(gvBefore.links[1]?.millRatio).toBe(gvSec.beforeNormalize.volatilesLinkRatio);
      expect(gvBefore.links[1]?.status).toBe(gvSec.beforeNormalize.volatilesLinkStatus);
      expect(gvBefore.links[1]?.recommendedRefMajor).toBe(gvSec.beforeNormalize.volatilesRecommendedMajor);
      expect(gvBefore.holdOutliers[0]?.goodId).toBe(gvSec.beforeNormalize.outlierGoodId);
      expect(gvBefore.holdOutliers[0]?.maxSafeRefMajor).toBe(gvSec.beforeNormalize.outlierMaxSafeMajor);
      expect(gvBefore.valueChainScore).toBe(gvSec.beforeNormalize.valueChainScore);

    }

    // Corridor Network Service Readiness Auditor & 1-Click Return/Services Healer (engine #68)
    {
      const csSec = FIXTURE.corridorEssentialServicesAndReturnHealer;
      const dirtyLaneDoc: JsonValue = {
        manifest: { id: "tacsim.lane.service_heal_golden", version: 1 },
        entries: {
          ceres_freeport: { kind: "location", def: { label: "Ceres Freeport", body: "ceres" } },
          phobos_depot: { kind: "location", def: { label: "Phobos Depot", body: "ceres" } },
          vesta_station: { kind: "location", def: { label: "Vesta Station", body: "vesta" } },
          occator_rim: { kind: "location", def: { label: "Occator Rim", body: "ceres" } },
          ceres_port: {
            kind: "port",
            def: {
              location: "ceres_freeport",
              venue: "Ceres Freeport",
              orgs: [{ id: "org.ceres", name: "Ceres Exchange", capital_major: 200000 }],
              vendors: [
                {
                  org: "org.ceres",
                  asks: [
                    { good: "propellant", price_major: 45 },
                    { good: "provisions", price_major: 12 },
                  ],
                  bids: [],
                  stock: [],
                },
              ],
            },
          },
          phobos_port: {
            kind: "port",
            def: {
              location: "phobos_depot",
              venue: "Phobos Depot",
              orgs: [{ id: "org.phobos", name: "Phobos Syndicate", capital_major: 40000 }],
              vendors: [{ org: "org.phobos", asks: [{ good: "metals", price_major: 200 }], bids: [], stock: [] }],
            },
          },
          vesta_port: {
            kind: "port",
            def: { location: "vesta_station", venue: "Vesta Station", orgs: [], vendors: [] },
          },
          occator_port: {
            kind: "port",
            def: { location: "occator_rim", venue: "Occator Site", site: true, orgs: [], vendors: [] },
          },
          "r.ceres_phobos": { kind: "route", def: { from: "ceres_freeport", to: "phobos_depot", legs: [{ to: "phobos_depot", base_s: 36000 }], propellant: 40 } },
          "r.phobos_ceres": { kind: "route", def: { from: "phobos_depot", to: "ceres_freeport", legs: [{ to: "ceres_freeport", base_s: 72000 }], propellant: 60 } },
          "r.ceres_vesta": { kind: "route", def: { from: "ceres_freeport", to: "vesta_station", legs: [{ to: "vesta_station", base_s: 50000 }], propellant: 30 } },
          "r.ceres_occator": { kind: "route", def: { from: "ceres_freeport", to: "occator_rim", legs: [{ to: "occator_rim", base_s: 7200 }], propellant: 5 } },
          "r.occator_ceres": { kind: "route", def: { from: "occator_rim", to: "ceres_freeport", legs: [{ to: "ceres_freeport", base_s: 7200 }], propellant: 5 } },
        },
      };

      const csBefore = analyzeCorridorServiceReadiness(dirtyLaneDoc);
      expect(csBefore.hubCount).toBe(csSec.beforeHeal.hubCount);
      expect(csBefore.siteCount).toBe(csSec.beforeHeal.siteCount);
      expect(csBefore.routeCount).toBe(csSec.beforeHeal.routeCount);
      expect(csBefore.uniqueUndirectedPairs).toBe(csSec.beforeHeal.uniqueUndirectedPairs);
      expect(csBefore.bidirectionalPairs).toBe(csSec.beforeHeal.bidirectionalPairs);
      expect(csBefore.oneWayLegs).toHaveLength(csSec.beforeHeal.oneWayCount);
      expect(csBefore.hubsMissingPropellant).toEqual(csSec.beforeHeal.hubsMissingPropellant);
      expect(csBefore.hubsMissingProvisions).toEqual(csSec.beforeHeal.hubsMissingProvisions);
      expect(csBefore.thinCapitalHubs).toEqual(csSec.beforeHeal.thinCapitalHubs);
      expect(csBefore.asymmetricPairCount).toBe(csSec.beforeHeal.asymmetricPairCount);
      expect(csBefore.networkErrorCount).toBe(csSec.beforeHeal.networkErrorCount);
      expect(csBefore.fuelCoveragePct).toBe(csSec.beforeHeal.fuelCoveragePct);
      expect(csBefore.provisionsCoveragePct).toBe(csSec.beforeHeal.provisionsCoveragePct);
      expect(csBefore.routeSymmetryPct).toBe(csSec.beforeHeal.routeSymmetryPct);
      expect(csBefore.readinessScore).toBe(csSec.beforeHeal.readinessScore);

    }

    // Pack Release-Wave Planner, Diamond Conflict & Multi-Pack Cycle-Breaker (engine #70)
    {
      const prwSec = FIXTURE.packReleaseWavePlannerAndCycleBreaker;
      const makePackDoc = (
        id: string,
        version: number,
        requires: Array<{ id: string; version: number }>,
      ): JsonValue => ({
        manifest: { id, version, kind: "rules_definition", requires },
        entries: {},
      });
      const dirtyStaged = [
        {
          id: "tacsim.pack.alpha",
          repoPath: "packs/alpha.json",
          currentDoc: makePackDoc("tacsim.pack.alpha", 2, [
            { id: "tacsim.pack.ext_core", version: 1 },
          ]),
        },
        {
          id: "tacsim.pack.beta",
          repoPath: "packs/beta.json",
          currentDoc: makePackDoc("tacsim.pack.beta", 2, [
            { id: "tacsim.pack.ext_core", version: 2 },
            { id: "tacsim.pack.alpha", version: 1 },
          ]),
        },
        {
          id: "tacsim.pack.gamma",
          repoPath: "packs/gamma.json",
          currentDoc: makePackDoc("tacsim.pack.gamma", 1, [
            { id: "tacsim.pack.alpha", version: 2 },
            { id: "tacsim.pack.delta", version: 1 },
          ]),
        },
        {
          id: "tacsim.pack.delta",
          repoPath: "packs/delta.json",
          currentDoc: makePackDoc("tacsim.pack.delta", 1, [
            { id: "tacsim.pack.gamma", version: 1 },
            { id: "tacsim.pack.delta", version: 1 },
            { id: "tacsim.pack.ghost", version: 1 },
          ]),
        },
        {
          id: "tacsim.pack.omega",
          repoPath: "packs/omega.json",
          currentDoc: makePackDoc("tacsim.pack.omega", 1, [
            { id: "tacsim.pack.beta", version: 2 },
            { id: "tacsim.pack.beta", version: 2 },
          ]),
        },
      ];
      const catPacks = [
        { id: "tacsim.pack.ext_core", repo_path: "packs/ext_core.json", version: 3 },
      ];

      const beforePlan = planPackReleaseWaves(dirtyStaged, catPacks);
      expect(beforePlan.waveCount).toBe(prwSec.beforeHeal.waveCount);
      expect(beforePlan.maxParallelism).toBe(prwSec.beforeHeal.maxParallelism);
      expect(beforePlan.waves[0]?.packIds).toEqual(prwSec.beforeHeal.wave0);
      expect(beforePlan.waves[1]?.packIds).toEqual(prwSec.beforeHeal.wave1);
      expect(beforePlan.waves[2]?.packIds).toEqual(prwSec.beforeHeal.wave2);
      expect(beforePlan.criticalPath).toEqual(prwSec.beforeHeal.criticalPath);
      expect(beforePlan.blockedPackIds).toEqual(prwSec.beforeHeal.blockedPackIds);
      expect(beforePlan.diamondConflicts.map((c) => c.targetPackId)).toEqual(
        prwSec.beforeHeal.diamondConflictTargets,
      );
      expect(beforePlan.cycleBackEdges).toHaveLength(1);
      expect(beforePlan.cycleBackEdges[0]?.fromPackId).toBe(prwSec.beforeHeal.cycleBackEdgeFrom);
      expect(beforePlan.cycleBackEdges[0]?.toPackId).toBe(prwSec.beforeHeal.cycleBackEdgeTo);
      expect(beforePlan.unsortedRequiresPackIds).toEqual(prwSec.beforeHeal.unsortedRequiresPackIds);
      expect(beforePlan.releaseReadinessScore).toBe(prwSec.beforeHeal.releaseReadinessScore);

    }

    // Relay Network Station-Coverage Readiness Auditor & 1-Click Auto-Healer (engine #74)
    {
      const rcSec = FIXTURE.relayCoverageReadinessAndHealer;
      const rcStations = [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 4,
          latched_version: 4,
          rooms: [
            { id: "room.c01_berth_gallery", name: "Berth Gallery", zone: "", tags: [], details: [] },
            { id: "room.c03_arrivals", name: "Arrivals", zone: "", tags: [], details: [] },
            { id: "room.c15_maintenance", name: "Maintenance Spine", zone: "", tags: [], details: [] },
          ],
        },
        {
          pack_id: "neighborhood.malapert_exchange",
          version: 2,
          latched_version: 2,
          rooms: [
            { id: "room.counter", name: "Counter", zone: "", tags: [], details: [] },
            { id: "room.relay", name: "Relay Core", zone: "", tags: [], details: [] },
          ],
        },
        {
          pack_id: "neighborhood.vesta_outpost",
          version: 1,
          latched_version: 1,
          rooms: [
            { id: "room.v01_dock", name: "Vesta Dock", zone: "", tags: [], details: [] },
            { id: "room.v02_ops", name: "Vesta Ops", zone: "", tags: [], details: [] },
          ],
        },
      ];
      const dirtyRelayDef: Record<string, unknown> = {
        operator_name: "Malapert Exchange",
        nodes: {
          ceres: {
            label: "Ceres relay",
            place: { pack: "neighborhood.ceres_freeport", entry: "room.deleted_spine" },
            coverage: [
              { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
              { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
              { pack: "neighborhood.ceres_freeport", entry: "room.deleted_airlock" },
            ],
          },
          malapert: {
            label: "Malapert relay",
            place: { pack: "neighborhood.malapert_exchange", entry: "room.relay" },
            coverage: [
              { pack: "neighborhood.malapert_exchange", entry: "room.counter" },
              { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
              { pack: "neighborhood.ceres_freeport", entry: "room.c03_arrivals" },
            ],
          },
        },
        pairs: {},
      };

      const rcBefore = analyzeRelayCoverageReadiness(dirtyRelayDef, rcStations);
      expect(rcBefore.totalCatalogStations).toBe(rcSec.beforeHeal.totalCatalogStations);
      expect(rcBefore.coveredStationCount).toBe(rcSec.beforeHeal.coveredStationCount);
      expect(rcBefore.darkStationPackIds).toEqual(rcSec.beforeHeal.darkStationPackIds);
      expect(rcBefore.stationCoveragePct).toBe(rcSec.beforeHeal.stationCoveragePct);
      expect(rcBefore.totalAuditedRooms).toBe(rcSec.beforeHeal.totalAuditedRooms);
      expect(rcBefore.coveredAuditedRooms).toBe(rcSec.beforeHeal.coveredAuditedRooms);
      expect(rcBefore.roomCoveragePct).toBe(rcSec.beforeHeal.roomCoveragePct);
      expect(rcBefore.orphanPlaceNodeIds).toEqual(rcSec.beforeHeal.orphanPlaceNodeIds);
      expect(rcBefore.placeNotInCoverageNodeIds).toEqual(
        rcSec.beforeHeal.placeNotInCoverageNodeIds,
      );
      expect(rcBefore.orphanCoverageCount).toBe(rcSec.beforeHeal.orphanCoverageCount);
      expect(rcBefore.intraNodeDuplicateCount).toBe(
        rcSec.beforeHeal.intraNodeDuplicateCount,
      );
      expect(rcBefore.crossNodeCollisionCount).toBe(
        rcSec.beforeHeal.crossNodeCollisionCount,
      );
      expect(rcBefore.multiNodeStationPackIds).toEqual(
        rcSec.beforeHeal.multiNodeStationPackIds,
      );
      expect(rcBefore.audit.errorCount).toBe(rcSec.beforeHeal.errorCount);
      expect(rcBefore.audit.warningCount).toBe(rcSec.beforeHeal.warningCount);
      expect(rcBefore.readinessScore).toBe(rcSec.beforeHeal.readinessScore);

    }

    // Station Port-Binding & Berth Access Readiness Auditor + Cross-Deck Optimizer (engine #77)
    {
      const paSec = FIXTURE.stationPortAccessReadinessAndOptimizer;
      const paCat = emptyCatalog();
      paCat.ports = [
        {
          id: "ceres_port",
          venue: "Ceres Freeport",
          location: "ceres_freeport",
          area: "neighborhood.ceres_freeport",
          gallery: "neighborhood.ceres_freeport.room.c01_berth_gallery",
          rooms: {
            arrivals: "neighborhood.ceres_freeport.room.c03_arrivals",
            exchange: "neighborhood.ceres_freeport.room.c07_exchange",
            dockmaster: "neighborhood.ceres_freeport.room.c14_dockmaster",
            spine: "neighborhood.ceres_freeport.room.c15_maintenance",
          },
          orgs: ["freeport_exchange"],
          vendors: ["freeport_exchange", "occator"],
        },
      ];
      const dirtyPortStation: JsonValue = {
        manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
        entries: {
          "structure.hub": {
            kind: "structure",
            def: {
              name: "Ceres Hub",
              floors: [
                { index: 0, name: "Freight Deck", z_offset_m: 0, height_m: 4 },
                { index: 1, name: "Public Deck", z_offset_m: 4, height_m: 4 },
              ],
            },
          },
          "room.c01_berth_gallery": {
            kind: "room",
            def: {
              name: "Berth Gallery",
              short_desc: "Gallery.",
              desc: "Berth gallery overlooking dock slips.",
              surface: { floor: ["structure.hub", 1] },
              footprint: { rect: [[0, 0], [20, 20]] },
            },
          },
          "room.c03_arrivals": {
            kind: "room",
            def: {
              name: "Arrivals",
              short_desc: "Arrivals.",
              desc: "Main arrivals hall.",
              markers: ["port.dock"],
              surface: { floor: ["structure.hub", 1] },
              footprint: { rect: [[25, 0], [45, 20]] },
            },
          },
          "room.c14_dockmaster": {
            kind: "room",
            def: {
              name: "Dockmaster Office",
              short_desc: "Dockmaster.",
              desc: "Freight berth control office.",
              surface: { floor: ["structure.hub", 0] },
              footprint: { rect: [[25, 0], [45, 20]] },
            },
          },
          "exit.freight": {
            kind: "exit",
            def: {
              from: "room.c03_arrivals",
              to: "room.c14_dockmaster",
              names: ["Freight <D>;down", "Arrivals <U>;up"],
              portal: { mode: "door" },
            },
          },
        },
      };

      const paBpBefore = extractStationBlueprint(dirtyPortStation)!;
      const paBefore = analyzeStationPortAccessReadiness(paBpBefore, paCat);
      expect(paBefore.audit.errorCount).toBe(paSec.beforeOptimize.errorCount);
      expect(paBefore.audit.warningCount).toBe(paSec.beforeOptimize.warningCount);
      expect(paBefore.audit.missingRoles).toBe(paSec.beforeOptimize.missingRoles);
      expect(paBefore.audit.boundRoles).toBe(paSec.beforeOptimize.boundRoles);
      expect(paBefore.dockMarkerRoomIds).toEqual(paSec.beforeOptimize.dockMarkerRoomIds);
      expect(paBefore.extraDockMarkerRoomIds).toEqual(
        paSec.beforeOptimize.extraDockMarkerRoomIds,
      );
      expect(paBefore.berthStartRoomId).toBe(paSec.beforeOptimize.berthStartRoomId);
      expect(paBefore.galleryReachableFromArrivals).toBe(
        paSec.beforeOptimize.galleryReachableFromArrivals,
      );
      expect(paBefore.missingRoleNames).toEqual(paSec.beforeOptimize.missingRoleNames);
      expect(paBefore.unreachableFromBerthRoles).toEqual(
        paSec.beforeOptimize.unreachableFromBerthRoles,
      );
      expect(paBefore.maxHopsFromBerth).toBe(paSec.beforeOptimize.maxHopsFromBerth);
      expect(paBefore.avgHopsFromBerth).toBe(paSec.beforeOptimize.avgHopsFromBerth);
      expect(paBefore.farthestRole).toBe(paSec.beforeOptimize.farthestRole);
      expect(paBefore.crossDeckRoleCount).toBe(paSec.beforeOptimize.crossDeckRoleCount);
      expect(paBefore.crossDeckDoorExitIds).toEqual(
        paSec.beforeOptimize.crossDeckDoorExitIds,
      );
      expect(paBefore.readinessScore).toBe(paSec.beforeOptimize.readinessScore);

      const paOpt = optimizeStationPortAccess(dirtyPortStation, paBpBefore, paCat);
      expect(paOpt.optimized).toBe(true);
      expect(paOpt.baseBindingFixes).toBe(paSec.afterOptimize.baseBindingFixes);
      expect(paOpt.extraDockMarkersStripped).toBe(
        paSec.afterOptimize.extraDockMarkersStripped,
      );
      expect(paOpt.galleryLinksAdded).toBe(paSec.afterOptimize.galleryLinksAdded);
      expect(paOpt.crossDeckPortalsFixed).toBe(paSec.afterOptimize.crossDeckPortalsFixed);
      expect(paOpt.totalFixes).toBe(paSec.afterOptimize.totalFixes);

      const paBpAfter = extractStationBlueprint(paOpt.doc)!;
      const paAfter = analyzeStationPortAccessReadiness(paBpAfter, paCat);
      expect(paAfter.dockMarkerRoomIds).toEqual(paSec.afterOptimize.dockMarkerRoomIdsAfter);
      expect(paAfter.extraDockMarkerRoomIds).toHaveLength(
        paSec.afterOptimize.extraDockMarkerCountAfter,
      );
      expect(paAfter.galleryReachableFromArrivals).toBe(
        paSec.afterOptimize.galleryReachableFromArrivalsAfter,
      );
      expect(paAfter.maxHopsFromBerth).toBe(paSec.afterOptimize.maxHopsFromBerthAfter);
      expect(paAfter.avgHopsFromBerth).toBe(paSec.afterOptimize.avgHopsFromBerthAfter);
      expect(paAfter.farthestRole).toBe(paSec.afterOptimize.farthestRoleAfter);
      expect(paAfter.crossDeckRoleCount).toBe(paSec.afterOptimize.crossDeckRoleCountAfter);
      expect(paAfter.crossDeckDoorExitIds).toHaveLength(
        paSec.afterOptimize.crossDeckDoorExitCountAfter,
      );
      expect(paAfter.audit.errorCount).toBe(paSec.afterOptimize.errorCountAfter);
      expect(paAfter.audit.warningCount).toBe(paSec.afterOptimize.warningCountAfter);
      expect(paAfter.readinessScore).toBe(paSec.afterOptimize.readinessScoreAfter);
      expect(optimizeStationPortAccess(paOpt.doc, paBpAfter, paCat).optimized).toBe(
        paSec.afterOptimize.secondRunOptimized,
      );
    }

    // Look Visual Readiness Scorecard & 1-Click Full Look Healer (engine #79)
    {
      const lvSec = FIXTURE.lookVisualReadinessAndHealer;
      const lvModels = [
        { id: "mc.lt.fox_biped", size_cm: [963, 1100] as [number, number], asset_pack: "Mechs", bytes: 1000, has_sheet: true },
        { id: "mc.tank.line", size_cm: [520, 320] as [number, number], asset_pack: "Armor", bytes: 1200, has_sheet: true },
      ];
      const lvSpriteDoc: JsonValue = {
        id: "raider_skiff",
        label: "Raider Skiff",
        short: "SKF",
        model: "mc.missing.ghost",
        size_cm: [500, 300],
        units: ["tacsim.unit.line_tank"],
        doll: {
          view: "top",
          legend: {
            L: { section: "hull", facet: "left" },
            R: { section: "hull", facet: "right" },
          },
          rows: ["LLL.......", "LLLLLL....", "LLLLLL....", "LLL......."],
        },
        sprites: {
          size: [8, 6],
          anchor: [1, 5],
          palette: { s: "steel-dark", u: "rubber-light" },
          facings: {
            front: {
              still: ["........", "suQ.....", "ssu.....", "suu.....", "........", "........"],
              moving: [],
              muzzles: { cannon: [2, 1] },
            },
            rear: {
              still: ["........", "........", "........", "........", "........", "........"],
              moving: [],
            },
          },
        },
      };

      const lvSpriteBefore = analyzeLookVisualReadiness(lvSpriteDoc, lvModels);
      expect(lvSpriteBefore.readinessScore).toBe(lvSec.spriteBefore.readinessScore);
      expect(lvSpriteBefore.readyForRelease).toBe(lvSec.spriteBefore.readyForRelease);
      expect(lvSpriteBefore.hasModel).toBe(lvSec.spriteBefore.hasModel);
      expect(lvSpriteBefore.modelValid).toBe(lvSec.spriteBefore.modelValid);
      expect(lvSpriteBefore.missingRequiredFacings).toEqual(
        lvSec.spriteBefore.missingRequiredFacings,
      );
      expect(lvSpriteBefore.emptyFacingCount).toBe(lvSec.spriteBefore.emptyFacingCount);
      expect(lvSpriteBefore.offCenterFacingCount).toBe(lvSec.spriteBefore.offCenterFacingCount);
      expect(lvSpriteBefore.unknownPaletteGlyphs).toEqual(
        lvSec.spriteBefore.unknownPaletteGlyphs,
      );
      expect(lvSpriteBefore.autoFixableCount).toBe(lvSec.spriteBefore.autoFixableCount);
      expect(lvSpriteBefore.manualActionCount).toBe(lvSec.spriteBefore.manualActionCount);

      // Case B: stale model on model-only look snaps to closest catalog model & dimensions
      const lvModelOnlyDoc: JsonValue = {
        id: "walker_rebind",
        label: "Walker Rebind",
        short: "WLK",
        model: "mc.missing.walker",
        size_cm: [500, 1050],
        units: ["tacsim.unit.biped_mk1"],
        doll: {
          view: "upright",
          legend: { H: { section: "hull" } },
          rows: ["....", ".HH.", ".HH.", "...."],
        },
      };
      const lvModelBefore = analyzeLookVisualReadiness(lvModelOnlyDoc, lvModels);
      expect(lvModelBefore.readinessScore).toBe(lvSec.modelOnlyBefore.readinessScore);
      expect(lvModelBefore.readyForRelease).toBe(lvSec.modelOnlyBefore.readyForRelease);
      expect(lvModelBefore.autoFixableCount).toBe(lvSec.modelOnlyBefore.autoFixableCount);

      // Case C: low-contrast sprite with sufficient team livery triggers Stage 7 contrast healer
      const lvLowContrastDoc: JsonValue = {
        id: "stealth_skiff",
        label: "Stealth Skiff",
        short: "STL",
        size_cm: [400, 200],
        units: ["tacsim.unit.line_tank"],
        doll: {
          view: "top",
          legend: { H: { section: "hull" } },
          rows: ["....", ".HH.", ".HH.", "...."],
        },
        sprites: {
          size: [6, 4],
          anchor: [3, 3],
          palette: { d: "team-dark", s: "steel-dark" },
          facings: {
            front: { still: ["......", ".ddss.", ".ssdd.", "......"], moving: [] },
            rear: { still: ["......", ".ddss.", ".ssdd.", "......"], moving: [] },
            right: { still: ["......", ".ddss.", ".ssdd.", "......"], moving: [] },
          },
        },
      };
      const lvLcBefore = analyzeLookVisualReadiness(lvLowContrastDoc, lvModels);
      expect(lvLcBefore.audit.luminanceSpan).toBe(lvSec.lowContrastBefore.luminanceSpan);
      expect(lvLcBefore.readinessScore).toBe(lvSec.lowContrastBefore.readinessScore);
      expect(lvLcBefore.autoFixableCount).toBe(lvSec.lowContrastBefore.autoFixableCount);
    }

    // Workshop Tariff & Cab Fleet Coverage Readiness + 1-Click Full Compliance Healers (engine #80)
    {
      const wcSec = FIXTURE.workshopTariffAndCabComplianceHealer;
      const wcBrokenTariff: JsonValue = {
        version: 2,
        tariff: {
          cost_per_structural_point_repair: 100,
          duration_ic_per_structural_point_repair: 36,
          base_cost_reconstruct_section: 80000,
          base_duration_ic_reconstruct_section: 28800,
          cost_repair_component: 0,
          duration_ic_repair_component: 7200,
          labor_cost_replace_component: 50000,
          duration_ic_replace_component: 14400,
          cost_per_ammo_round: 2_000_000_000,
          min_multiplier_permille: 1200,
          max_multiplier_permille: 2500,
        },
      };
      const wcTariffBefore = analyzeWorkshopTariffReadiness(wcBrokenTariff);
      expect(wcTariffBefore.versionValid).toBe(wcSec.tariffBefore.versionValid);
      expect(wcTariffBefore.missingFieldKeys).toEqual(wcSec.tariffBefore.missingFieldKeys);
      expect(wcTariffBefore.audit.errorCount).toBe(wcSec.tariffBefore.errorCount);
      expect(wcTariffBefore.bayCeilingHeadroomCr).toBe(wcSec.tariffBefore.bayCeilingHeadroomCr);
      expect(wcTariffBefore.bayCeilingUtilizationPct).toBe(
        wcSec.tariffBefore.bayCeilingUtilizationPct,
      );
      expect(wcTariffBefore.autoFixableCount).toBe(wcSec.tariffBefore.autoFixableCount);
      expect(wcTariffBefore.readinessScore).toBe(wcSec.tariffBefore.readinessScore);
      expect(wcTariffBefore.readyForRelease).toBe(wcSec.tariffBefore.readyForRelease);

      const wcUnits: UnitCatalogEntry[] = [
        { pack_id: "tacsim.unit.line_tank", repo_path: "units/line_tank.json", unit_id: "tacsim.unit.line_tank", label: "Line Tank", class: "vehicle", is_ship: false, total_armor: 400, total_internals: 200, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 45 },
        { pack_id: "tacsim.unit.heavy_mk1", repo_path: "units/heavy_mk1.json", unit_id: "tacsim.unit.heavy_mk1", label: "Heavy Tank", class: "vehicle", is_ship: false, total_armor: 600, total_internals: 280, section_count: 4, weapon_count: 3, interior_room_count: 2, dry_mass_t: 65 },
        { pack_id: "tacsim.unit.biped_mk1", repo_path: "units/biped_mk1.json", unit_id: "tacsim.unit.biped_mk1", label: "Biped Mk1", class: "walker", is_ship: false, total_armor: 320, total_internals: 180, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 38 },
        { pack_id: "tacsim.unit.biped_mk2", repo_path: "units/biped_mk2.json", unit_id: "tacsim.unit.biped_mk2", label: "Biped Mk2", class: "walker", is_ship: false, total_armor: 360, total_internals: 200, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 42 },
        { pack_id: "tacsim.unit.dray", repo_path: "units/dray.json", unit_id: "tacsim.unit.dray", label: "Dray", class: "ship", is_ship: true, total_armor: 100, total_internals: 200, section_count: 3, weapon_count: 1, interior_room_count: 4, dry_mass_t: 320 },
      ];
      const wcBrokenCab: JsonValue = {
        version: 2,
        templates: {
          armour_cab: {
            applies: ["tacsim.unit.line_tank", "tacsim.unit.biped_mk1", "tacsim.unit.biped_mk2"],
            logistics: { berths: 2, occupant_allowance_kg: 100, payload_ceiling_kg: 150 },
            interior: { space: "ghost_cab", store: "ghost_locker", rooms: [{ id: "cab" }, { id: "locker" }] },
          },
          custom_cab: {
            applies: ["tacsim.unit.scout_mk1"],
            logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
            interior: { space: "cab", store: "locker", rooms: [] },
          },
          walker_cab: {
            applies: ["tacsim.unit.biped_mk1"],
            logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
            interior: { space: "cab", store: "locker", rooms: [] },
          },
        },
      };
      const wcCabBefore = analyzeCabTemplatesReadiness(wcBrokenCab, wcUnits);
      expect(wcCabBefore.versionValid).toBe(wcSec.cabBefore.versionValid);
      expect(wcCabBefore.unknownTemplateClasses).toEqual(wcSec.cabBefore.unknownTemplateClasses);
      expect(wcCabBefore.eligibleGroundUnitCount).toBe(wcSec.cabBefore.eligibleGroundUnitCount);
      expect(wcCabBefore.fleetCoveragePct).toBe(wcSec.cabBefore.fleetCoveragePct);
      expect(wcCabBefore.misclassifiedUnits).toEqual(wcSec.cabBefore.misclassifiedUnits);
      expect(wcCabBefore.minCargoMarginKg).toBe(wcSec.cabBefore.minCargoMarginKg);
      expect(wcCabBefore.emptyRoomTemplates).toEqual(wcSec.cabBefore.emptyRoomTemplates);
      expect(wcCabBefore.autoFixableCount).toBe(wcSec.cabBefore.autoFixableCount);
      expect(wcCabBefore.readinessScore).toBe(wcSec.cabBefore.readinessScore);
      expect(wcCabBefore.readyForRelease).toBe(wcSec.cabBefore.readyForRelease);

    }

    // Sensor & EW Pack Readiness Scorecard & 1-Click 4-Stage Pack Healer (engine #85)
    {
      const sewSec = FIXTURE.sensorEwPackReadinessAndHealer;
      const sewDoc: JsonValue = {
        manifest: {
          id: "tacsim.pack.ew_suite",
          version: 1,
          kind: "rules_definition",
          requires: [],
        },
        entries: {
          "tacsim.sensor.recon_sight": {
            kind: "sensor",
            def: {
              label: "Recon Sight",
              max_range_cells: 80,
              max_attenuation: 0,
              classify_after_ms: 4000,
              sees_wrecks: false,
              share_range_cells: 100,
              signature: [
                { class: "ground", moving_permille: 1000, stopped_permille: 900 },
                { class: "woods_heavy", moving_permille: 600, stopped_permille: 850 },
              ],
              emission: null,
              jamming: null,
            },
          },
          "tacsim.sensor.hybrid_ecm": {
            kind: "sensor",
            def: {
              label: "Hybrid Jammer Pod",
              max_range_cells: 0,
              max_attenuation: 0,
              classify_after_ms: 0,
              sees_wrecks: false,
              share_range_cells: 0,
              signature: [],
              jamming: {
                radius_cells: 0,
                attenuation_cost: 25,
                signature_permille: 600,
              },
              emission: {
                attenuation_recovery: 10,
                signature_recovery_permille: 50,
              },
            },
          },
          "tacsim.sensor.heavy_eccm": {
            kind: "sensor",
            def: {
              label: "Heavy Counter-Filter",
              max_range_cells: 1,
              max_attenuation: 0,
              classify_after_ms: 0,
              sees_wrecks: false,
              share_range_cells: 0,
              signature: [],
              emission: {
                attenuation_recovery: 25,
                signature_recovery_permille: 500,
              },
              jamming: null,
            },
          },
        },
      };

      const sewBefore = analyzeSensorEwPackReadiness(sewDoc);
      expect(sewBefore.isSensorPack).toBe(sewSec.beforeHeal.isSensorPack);
      expect(sewBefore.sensorCount).toBe(sewSec.beforeHeal.sensorCount);
      expect(sewBefore.sightCount).toBe(sewSec.beforeHeal.sightCount);
      expect(sewBefore.jammerCount).toBe(sewSec.beforeHeal.jammerCount);
      expect(sewBefore.filterCount).toBe(sewSec.beforeHeal.filterCount);
      expect(sewBefore.hasFullEwTriad).toBe(sewSec.beforeHeal.hasFullEwTriad);
      expect(sewBefore.dualRoleConflictIds).toEqual(sewSec.beforeHeal.dualRoleConflictIds);
      expect(sewBefore.ewFloorDriftIds).toEqual(sewSec.beforeHeal.ewFloorDriftIds);
      expect(sewBefore.overCancellingFilterIds).toEqual(sewSec.beforeHeal.overCancellingFilterIds);
      expect(sewBefore.triadClearRangeM).toBe(sewSec.beforeHeal.triadClearRangeM);
      expect(sewBefore.triadJammedRangeM).toBe(sewSec.beforeHeal.triadJammedRangeM);
      expect(sewBefore.triadBurnThroughRangeM).toBe(sewSec.beforeHeal.triadBurnThroughRangeM);
      expect(sewBefore.totalErrors).toBe(sewSec.beforeHeal.totalErrors);
      expect(sewBefore.totalWarnings).toBe(sewSec.beforeHeal.totalWarnings);
      expect(sewBefore.autoFixableCount).toBe(sewSec.beforeHeal.autoFixableCount);
      expect(sewBefore.readinessScore).toBe(sewSec.beforeHeal.readinessScore);
      expect(sewBefore.readyForRelease).toBe(sewSec.beforeHeal.readyForRelease);

      const sewHeal = healSensorEwPack(sewDoc);
      expect(sewHeal.changed).toBe(sewSec.afterHeal.changed);
      expect(sewHeal.totalActions).toBe(sewSec.afterHeal.totalActions);

      const sewEntries = (sewHeal.doc as {
        entries: {
          "tacsim.sensor.hybrid_ecm": {
            def: {
              max_range_cells: number;
              emission: unknown;
              jamming: { radius_cells: number };
            };
          };
          "tacsim.sensor.heavy_eccm": {
            def: { emission: { signature_recovery_permille: number } };
          };
        };
      }).entries;
      expect(sewEntries["tacsim.sensor.hybrid_ecm"].def.jamming.radius_cells).toBe(
        sewSec.afterHeal.hybridEcmRadiusAfter,
      );
      expect(sewEntries["tacsim.sensor.hybrid_ecm"].def.max_range_cells).toBe(
        sewSec.afterHeal.hybridEcmMaxRangeAfter,
      );
      expect(sewEntries["tacsim.sensor.hybrid_ecm"].def.emission === null).toBe(
        sewSec.afterHeal.hybridEcmEmissionNullAfter,
      );
      expect(sewEntries["tacsim.sensor.heavy_eccm"].def.emission.signature_recovery_permille).toBe(
        sewSec.afterHeal.heavyEccmSigRecAfter,
      );

      const sewAfter = analyzeSensorEwPackReadiness(sewHeal.doc);
      expect(sewAfter.triadClearRangeM).toBe(sewSec.afterHeal.triadClearRangeAfter);
      expect(sewAfter.triadJammedRangeM).toBe(sewSec.afterHeal.triadJammedRangeAfter);
      expect(sewAfter.triadBurnThroughRangeM).toBe(sewSec.afterHeal.triadBurnThroughRangeAfter);
      expect(sewAfter.totalErrors).toBe(sewSec.afterHeal.totalErrorsAfter);
      expect(sewAfter.totalWarnings).toBe(sewSec.afterHeal.totalWarningsAfter);
      expect(sewAfter.readinessScore).toBe(sewSec.afterHeal.readinessScoreAfter);
      expect(sewAfter.readyForRelease).toBe(sewSec.afterHeal.readyForReleaseAfter);
      expect(sewAfter.autoFixableCount).toBe(sewSec.afterHeal.autoFixableCountAfter);
      expect(healSensorEwPack(sewHeal.doc).changed).toBe(sewSec.afterHeal.secondRunChanged);
    }

    // Resource Table & Mining Tool Readiness Scorecards & 4-Stage Healers (engine #87)
    {
      const rtmSec = FIXTURE.resourceTableAndMiningToolReadinessHealer;
      const rtmGoods: GoodCatalogEntry[] = [
        { id: "metals", label: "Metal Concentrate", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 200 },
        { id: "water_ice", label: "Water Ice", family: "volatiles", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 120 },
      ];
      const rtmResDoc: JsonValue = {
        version: 1,
        resources: [
          { id: "tacsim.metals", family: "metals", code: "met", label: "Metals", scale: -1 },
          { id: "tacsim.metals", family: "metals", code: "MET", label: "", scale: 0 },
        ],
      };

      const rtmResBefore = analyzeResourceTableReadiness(rtmResDoc, rtmGoods);
      expect(rtmResBefore.resourceCount).toBe(rtmSec.resourceBefore.resourceCount);
      expect(rtmResBefore.missingMetadataCount).toBe(rtmSec.resourceBefore.missingMetadataCount);
      expect(rtmResBefore.invalidScaleCount).toBe(rtmSec.resourceBefore.invalidScaleCount);
      expect(rtmResBefore.missingGoodsFamilies).toEqual(rtmSec.resourceBefore.missingGoodsFamilies);
      expect(rtmResBefore.goodsFamilyCoveragePct).toBe(rtmSec.resourceBefore.goodsFamilyCoveragePct);
      expect(rtmResBefore.totalErrors).toBe(rtmSec.resourceBefore.totalErrors);
      expect(rtmResBefore.totalWarnings).toBe(rtmSec.resourceBefore.totalWarnings);
      expect(rtmResBefore.autoFixableCount).toBe(rtmSec.resourceBefore.autoFixableCount);
      expect(rtmResBefore.readinessScore).toBe(rtmSec.resourceBefore.readinessScore);
      expect(rtmResBefore.readyForRelease).toBe(rtmSec.resourceBefore.readyForRelease);

      const rtmToolDoc: JsonValue = {
        version: 1,
        id: "",
        label: "Tiny Battery",
        role: {
          battery: {
            capacity_cu: 2000,
            bay_recharge_cu_per_ic_hour: 100,
            drive_cu_per_nominal_cell: 0,
            reserve_permille: 400,
          },
        },
      };
      const rtmToolBefore = analyzeMiningToolReadiness(rtmToolDoc, 8);
      expect(rtmToolBefore.sortie.roleKind).toBe(rtmSec.toolBefore.roleKind);
      expect(rtmToolBefore.missingMetadata).toBe(rtmSec.toolBefore.missingMetadata);
      expect(rtmToolBefore.unknownRole).toBe(rtmSec.toolBefore.unknownRole);
      expect(rtmToolBefore.roleParamIssues).toEqual(rtmSec.toolBefore.roleParamIssues);
      expect(rtmToolBefore.unroutableShift).toBe(rtmSec.toolBefore.unroutableShift);
      expect(rtmToolBefore.totalErrors).toBe(rtmSec.toolBefore.totalErrors);
      expect(rtmToolBefore.totalWarnings).toBe(rtmSec.toolBefore.totalWarnings);
      expect(rtmToolBefore.autoFixableCount).toBe(rtmSec.toolBefore.autoFixableCount);
      expect(rtmToolBefore.readinessScore).toBe(rtmSec.toolBefore.readinessScore);
      expect(rtmToolBefore.readyForRelease).toBe(rtmSec.toolBefore.readyForRelease);

    }

    // Unified Encounter Suite Readiness Scorecard & 1-Click 3-Mode Healer (engine #91)
    {
      const esrSec = FIXTURE.encounterSuiteReadinessAndHealer;
      const esrCat: CatalogData = {
        ...emptyCatalog(),
        units: [
          { pack_id: "p1", repo_path: "units/dray.json", unit_id: "tacsim.unit.dray", label: "Dray", class: "hauler", is_ship: true, total_armor: 200, total_internals: 200, section_count: 1, weapon_count: 0, interior_room_count: 3, dry_mass_t: 250, sections: ["hull"], weapon_slots: [], section_facets: {} },
          { pack_id: "p2", repo_path: "units/line_tank.json", unit_id: "tacsim.unit.line_tank", label: "Line Tank", class: "armour", is_ship: false, total_armor: 1000, total_internals: 200, section_count: 1, weapon_count: 2, interior_room_count: 0, dry_mass_t: 45, sections: ["hull"], weapon_slots: [], section_facets: {} },
          { pack_id: "p3", repo_path: "units/heavy_mk1.json", unit_id: "tacsim.unit.heavy_mk1", label: "Heavy Tank", class: "armour", is_ship: false, total_armor: 1400, total_internals: 300, section_count: 1, weapon_count: 2, interior_room_count: 0, dry_mass_t: 65, sections: ["hull"], weapon_slots: [], section_facets: {} },
          { pack_id: "p4", repo_path: "units/corvette.json", unit_id: "tacsim.unit.corvette", label: "Corvette", class: "corvette", is_ship: true, total_armor: 400, total_internals: 300, section_count: 1, weapon_count: 2, interior_room_count: 4, dry_mass_t: 320, sections: ["hull"], weapon_slots: [], section_facets: {} },
          { pack_id: "p5", repo_path: "units/raider_heavy.json", unit_id: "tacsim.unit.raider_heavy", label: "Raider", class: "raider", is_ship: true, total_armor: 360, total_internals: 260, section_count: 1, weapon_count: 2, interior_room_count: 3, dry_mass_t: 290, sections: ["hull"], weapon_slots: [], section_facets: {} },
        ],
        ports: [
          { id: "ahuna_port", venue: "Ahuna", location: "ahuna", area: "neighborhood.ahuna", gallery: "", rooms: {}, vendors: [], orgs: [] },
          { id: "urvara_port", venue: "Urvara", location: "urvara", area: "neighborhood.urvara", gallery: "", rooms: {}, vendors: [], orgs: [] },
        ],
      };

      // 1) Raiders table
      const esrRaidersDoc: JsonValue = {
        schema: 4,
        raiders: [
          {
            id: "raider_heavy",
            label: "Bastion Spearhead",
            leader: "Vex Korin",
            organization: "Red Bastion Reavers",
            resolve_permille: 1200,
            site: "ghost_port",
            carrier: { unit: "tacsim.unit.ghost_barge", name: "Bastion Barge", cell: [30, 0], heading_mdeg: 90000, ramp: [40, 0] },
            units: [
              { unit: "tacsim.unit.line_tank", name: "Escort One", heading_mdeg: 90000 },
              { unit: "tacsim.unit.line_tank", name: "Escort Two", heading_mdeg: 90000 },
              { unit: "tacsim.unit.ghost_tank", name: "Escort Three", heading_mdeg: 90000 },
            ],
            director: { presence_flights: 1, ore_kg: 500, cooldown_ic_s: 1800, threat: 2 },
          },
          {
            id: "raider_scout",
            label: "Outrider Probe",
            leader: "Dario Kest",
            organization: "Belt Outriders",
            resolve_permille: 500,
            site: "ahuna_port",
            carrier: { unit: "tacsim.unit.dray", name: "Outrider Skiff", cell: [24, 0], heading_mdeg: 90000, ramp: [27, 0] },
            units: [
              { unit: "tacsim.unit.line_tank", name: "Scout One", heading_mdeg: 90000 },
              { unit: "tacsim.unit.line_tank", name: "Scout Two", heading_mdeg: 90000 },
            ],
            director: { presence_flights: 1, ore_kg: 500, cooldown_ic_s: 28800, threat: 3 },
          },
        ],
      };
      const esrRB = analyzeEncounterSuiteReadiness(esrRaidersDoc, "raiders_table", esrCat);
      expect(esrRB.suiteKind).toBe(esrSec.raidersBefore.suiteKind);
      expect(esrRB.itemCount).toBe(esrSec.raidersBefore.itemCount);
      expect(esrRB.auditErrorCount).toBe(esrSec.raidersBefore.auditErrorCount);
      expect(esrRB.auditWarningCount).toBe(esrSec.raidersBefore.auditWarningCount);
      expect(esrRB.campaignCurveScore).toBe(esrSec.raidersBefore.campaignCurveScore);
      expect(esrRB.totalErrors).toBe(esrSec.raidersBefore.totalErrors);
      expect(esrRB.totalWarnings).toBe(esrSec.raidersBefore.totalWarnings);
      expect(esrRB.autoFixableCount).toBe(esrSec.raidersBefore.autoFixableCount);
      expect(esrRB.readinessScore).toBe(esrSec.raidersBefore.readinessScore);
      expect(esrRB.readyForRelease).toBe(esrSec.raidersBefore.readyForRelease);

      const esrRH = healEncounterSuite(esrRaidersDoc, "raiders_table", esrCat);
      expect(esrRH.changed).toBe(esrSec.raidersAfter.changed);
      expect(esrRH.totalActions).toBe(esrSec.raidersAfter.totalActions);
      expect(esrRH.afterReadiness.itemCount).toBe(esrSec.raidersAfter.itemCountAfter);
      expect(esrRH.afterReadiness.campaignCurveScore).toBe(esrSec.raidersAfter.campaignCurveScoreAfter);
      expect(esrRH.afterReadiness.totalErrors).toBe(esrSec.raidersAfter.totalErrorsAfter);
      expect(esrRH.afterReadiness.totalWarnings).toBe(esrSec.raidersAfter.totalWarningsAfter);
      expect(esrRH.afterReadiness.autoFixableCount).toBe(esrSec.raidersAfter.autoFixableCountAfter);
      expect(esrRH.afterReadiness.readinessScore).toBe(esrSec.raidersAfter.readinessScoreAfter);
      expect(esrRH.afterReadiness.readyForRelease).toBe(esrSec.raidersAfter.readyForReleaseAfter);
      expect(healEncounterSuite(esrRH.doc, "raiders_table", esrCat).changed).toBe(esrSec.raidersAfter.secondRunChanged);

      // 2) Proving scenarios
      const esrProvingDoc: JsonValue = {
        format: 2,
        ground: "",
        scenarios: [{ name: "duel", mode: "skirmish", red: [[100, 97]], blue: [[100, 97]] }],
      };
      const esrPB = analyzeEncounterSuiteReadiness(esrProvingDoc, "proving_scenarios", esrCat);
      expect(esrPB.suiteKind).toBe(esrSec.provingBefore.suiteKind);
      expect(esrPB.itemCount).toBe(esrSec.provingBefore.itemCount);
      expect(esrPB.coveredModes).toEqual(esrSec.provingBefore.coveredModes);
      expect(esrPB.missingModes).toEqual(esrSec.provingBefore.missingModes);
      expect(esrPB.auditErrorCount).toBe(esrSec.provingBefore.auditErrorCount);
      expect(esrPB.auditWarningCount).toBe(esrSec.provingBefore.auditWarningCount);
      expect(esrPB.totalErrors).toBe(esrSec.provingBefore.totalErrors);
      expect(esrPB.totalWarnings).toBe(esrSec.provingBefore.totalWarnings);
      expect(esrPB.autoFixableCount).toBe(esrSec.provingBefore.autoFixableCount);
      expect(esrPB.readinessScore).toBe(esrSec.provingBefore.readinessScore);
      expect(esrPB.readyForRelease).toBe(esrSec.provingBefore.readyForRelease);

      const esrPH = healEncounterSuite(esrProvingDoc, "proving_scenarios", esrCat);
      expect(esrPH.changed).toBe(esrSec.provingAfter.changed);
      expect(esrPH.totalActions).toBe(esrSec.provingAfter.totalActions);
      expect(esrPH.afterReadiness.itemCount).toBe(esrSec.provingAfter.itemCountAfter);
      expect(esrPH.afterReadiness.coveredModes).toEqual(esrSec.provingAfter.coveredModesAfter);
      expect(esrPH.afterReadiness.missingModes).toEqual(esrSec.provingAfter.missingModesAfter);
      expect(esrPH.afterReadiness.totalErrors).toBe(esrSec.provingAfter.totalErrorsAfter);
      expect(esrPH.afterReadiness.totalWarnings).toBe(esrSec.provingAfter.totalWarningsAfter);
      expect(esrPH.afterReadiness.autoFixableCount).toBe(esrSec.provingAfter.autoFixableCountAfter);
      expect(esrPH.afterReadiness.readinessScore).toBe(esrSec.provingAfter.readinessScoreAfter);
      expect(esrPH.afterReadiness.readyForRelease).toBe(esrSec.provingAfter.readyForReleaseAfter);
      expect(healEncounterSuite(esrPH.doc, "proving_scenarios", esrCat).changed).toBe(esrSec.provingAfter.secondRunChanged);

      // 3) Picket cast
      const esrDoctrineSources = { kirkwood_picket: "fn think(v, c) { hold(); }\n" };
      const esrPicketDoc: JsonValue = {
        corvette: {
          commander: "Customs Picket Commander",
          organization: "Republic Customs",
          hull_name: "Corvette",
          unit: "tacsim.unit.ghost_corvette",
          overlay: "tacsim.unit.corvette",
          doctrine: "kirkwood_picket",
          doctrine_sha256: "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e",
          pos_m: [0, 0, 0],
          vel_mmps: [0, 20000, 0],
        },
        raider: {
          commander: "Kaelen Vane",
          organization: "Kirkwood Corsairs",
          hull_name: "Belt Raider",
          unit: "tacsim.unit.raider_heavy",
          overlay: "tacsim.unit.raider_heavy",
          doctrine: "belt_raider",
          doctrine_sha256: "47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4",
          pos_m: [100000, 0, 0],
          vel_mmps: [15000, 0, 0],
        },
      };
      const esrKB = analyzeEncounterSuiteReadiness(esrPicketDoc, "picket_cast", esrCat, esrDoctrineSources);
      expect(esrKB.suiteKind).toBe(esrSec.picketBefore.suiteKind);
      expect(esrKB.itemCount).toBe(esrSec.picketBefore.itemCount);
      expect(esrKB.picketEngagementVerdict).toBe(esrSec.picketBefore.picketEngagementVerdict);
      expect(esrKB.auditErrorCount).toBe(esrSec.picketBefore.auditErrorCount);
      expect(esrKB.auditWarningCount).toBe(esrSec.picketBefore.auditWarningCount);
      expect(esrKB.totalErrors).toBe(esrSec.picketBefore.totalErrors);
      expect(esrKB.totalWarnings).toBe(esrSec.picketBefore.totalWarnings);
      expect(esrKB.autoFixableCount).toBe(esrSec.picketBefore.autoFixableCount);
      expect(esrKB.readinessScore).toBe(esrSec.picketBefore.readinessScore);
      expect(esrKB.readyForRelease).toBe(esrSec.picketBefore.readyForRelease);

      const esrKH = healEncounterSuite(esrPicketDoc, "picket_cast", esrCat, esrDoctrineSources);
      expect(esrKH.changed).toBe(esrSec.picketAfter.changed);
      expect(esrKH.totalActions).toBe(esrSec.picketAfter.totalActions);
      expect(esrKH.afterReadiness.itemCount).toBe(esrSec.picketAfter.itemCountAfter);
      expect(esrKH.afterReadiness.picketEngagementVerdict).toBe(esrSec.picketAfter.picketEngagementVerdictAfter);
      expect(esrKH.afterReadiness.totalErrors).toBe(esrSec.picketAfter.totalErrorsAfter);
      expect(esrKH.afterReadiness.totalWarnings).toBe(esrSec.picketAfter.totalWarningsAfter);
      expect(esrKH.afterReadiness.autoFixableCount).toBe(esrSec.picketAfter.autoFixableCountAfter);
      expect(esrKH.afterReadiness.readinessScore).toBe(esrSec.picketAfter.readinessScoreAfter);
      expect(esrKH.afterReadiness.readyForRelease).toBe(esrSec.picketAfter.readyForReleaseAfter);
      expect(healEncounterSuite(esrKH.doc, "picket_cast", esrCat, esrDoctrineSources).changed).toBe(
        esrSec.picketAfter.secondRunChanged,
      );
    }

    // Unified Mind Suite Readiness Scorecard & 1-Click 3-Format Hygiene Healer (engine #92)
    {
      const msrSec = FIXTURE.mindSuiteReadinessAndHealer;

      // 1) Mind Script
      const msrScriptDoc: JsonValue = {
        kind: "mind_script",
        repo_path: "minds/broken.rhai",
        source: [
          "fn helper_live(v) { return contact(v, 1); }",
          "fn dead_legacy(v) { return range_to(v, 0); }",
          "/* unclosed note",
        ].join("\n"),
      };
      const msrSB = analyzeMindSuiteReadiness(msrScriptDoc, "mind_script");
      expect(msrSB.suiteKind).toBe(msrSec.scriptBefore.suiteKind);
      expect(msrSB.itemCount).toBe(msrSec.scriptBefore.itemCount);
      expect(msrSB.totalErrors).toBe(msrSec.scriptBefore.totalErrors);
      expect(msrSB.totalWarnings).toBe(msrSec.scriptBefore.totalWarnings);
      expect(msrSB.autoFixableCount).toBe(msrSec.scriptBefore.autoFixableCount);
      expect(msrSB.manualActionCount).toBe(msrSec.scriptBefore.manualActionCount);
      expect(msrSB.readinessScore).toBe(msrSec.scriptBefore.readinessScore);
      expect(msrSB.readyForRelease).toBe(msrSec.scriptBefore.readyForRelease);

      const msrSH = healMindSuite(msrScriptDoc, "mind_script");
      expect(msrSH.changed).toBe(msrSec.scriptAfter.changed);
      expect(msrSH.totalActions).toBe(msrSec.scriptAfter.totalActions);
      expect(msrSH.afterReadiness.itemCount).toBe(msrSec.scriptAfter.itemCountAfter);
      expect(msrSH.afterReadiness.totalErrors).toBe(msrSec.scriptAfter.totalErrorsAfter);
      expect(msrSH.afterReadiness.totalWarnings).toBe(msrSec.scriptAfter.totalWarningsAfter);
      expect(msrSH.afterReadiness.autoFixableCount).toBe(msrSec.scriptAfter.autoFixableCountAfter);
      expect(msrSH.afterReadiness.readinessScore).toBe(msrSec.scriptAfter.readinessScoreAfter);
      expect(msrSH.afterReadiness.readyForRelease).toBe(msrSec.scriptAfter.readyForReleaseAfter);
      expect(healMindSuite(msrSH.doc, "mind_script").changed).toBe(msrSec.scriptAfter.secondRunChanged);

      // 2) Mind Envelope
      const msrEnvDoc: JsonValue = {
        declared_class: "IV",
        mind_abi: "rhai=1.26.0;api=10;stock=3",
        schema: {
          sections: [
            {
              id: "helm",
              label: "Helm",
              station: "helm",
              fields: [
                {
                  id: "band_m",
                  label: "Band",
                  widget: { kind: "slider", min: 400, max: 100, step: 0, scale: 3, default: 999, unit: "m" },
                },
                {
                  id: "stance",
                  label: "Stance",
                  widget: { kind: "choice", choices: [], default: "hold" },
                },
              ],
            },
            {
              id: "helm",
              label: "Helm Dup",
              station: "helm",
              fields: [
                {
                  id: "band_m",
                  label: "Band Extra",
                  widget: { kind: "slider", min: 0, max: 5, step: 10, scale: 1, default: 0, unit: "m" },
                },
              ],
            },
          ],
        },
        presets: {
          Hold: { band_m: 9999, ghost: 1 },
          hold: { band_m: 200 },
        },
      };
      const msrEB = analyzeMindSuiteReadiness(msrEnvDoc, "mind_envelope");
      expect(msrEB.suiteKind).toBe(msrSec.envelopeBefore.suiteKind);
      expect(msrEB.declaredClass).toBe(msrSec.envelopeBefore.declaredClass);
      expect(msrEB.itemCount).toBe(msrSec.envelopeBefore.itemCount);
      expect(msrEB.presetCount).toBe(msrSec.envelopeBefore.presetCount);
      expect(msrEB.totalErrors).toBe(msrSec.envelopeBefore.totalErrors);
      expect(msrEB.totalWarnings).toBe(msrSec.envelopeBefore.totalWarnings);
      expect(msrEB.autoFixableCount).toBe(msrSec.envelopeBefore.autoFixableCount);
      expect(msrEB.manualActionCount).toBe(msrSec.envelopeBefore.manualActionCount);
      expect(msrEB.readinessScore).toBe(msrSec.envelopeBefore.readinessScore);
      expect(msrEB.readyForRelease).toBe(msrSec.envelopeBefore.readyForRelease);

      expect(healMindSuite(msrEnvDoc, "mind_envelope").changed).toBe(false);

      // 3) Mind Manifest (with companion triad)
      const msrTriad = {
        scriptSource: "fn think(v, c) { this.phase = 1; hold(); }\n",
        envelopeDoc: {
          declared_class: "II",
          mind_abi: "rhai=1.26.0;api=10;stock=3",
          schema: { sections: [] },
          presets: {},
        } as JsonValue,
        envelopeRawText: '{"declared_class":"II"}\n',
      };
      const msrManDoc: JsonValue = {
        name: "",
        content_id: "house.broken_drill",
        declared_class: "IV",
        ops_ceiling: 9000,
        mind_abi: "rhai=1.0.0",
        source_bytes: 10,
        source_sha256: "A".repeat(64),
        envelope_sha256: "f".repeat(64),
        functions: ["helper", "helper"],
        memory_keys: ["very_long_memory_key_name_exceeding_24_chars", "dup", "dup"],
      };
      const msrMB = analyzeMindSuiteReadiness(msrManDoc, "mind_manifest", msrTriad);
      expect(msrMB.suiteKind).toBe(msrSec.manifestBefore.suiteKind);
      expect(msrMB.declaredClass).toBe(msrSec.manifestBefore.declaredClass);
      expect(msrMB.totalErrors).toBe(msrSec.manifestBefore.totalErrors);
      expect(msrMB.totalWarnings).toBe(msrSec.manifestBefore.totalWarnings);
      expect(msrMB.autoFixableCount).toBe(msrSec.manifestBefore.autoFixableCount);
      expect(msrMB.manualActionCount).toBe(msrSec.manifestBefore.manualActionCount);
      expect(msrMB.readinessScore).toBe(msrSec.manifestBefore.readinessScore);
      expect(msrMB.readyForRelease).toBe(msrSec.manifestBefore.readyForRelease);

      expect(healMindSuite(msrManDoc, "mind_manifest").changed).toBe(false);
    }

    // Unified Goods Catalog Economy, Measures & Value-Chain Readiness Scorecard & Full Healer (engine #94)
    {
      const gcrSec = FIXTURE.goodsCatalogReadinessAndHealer;
      const gcrDoc: JsonValue = {
        version: 10,
        measures: [{ id: "si.mass_kg", unit: "kg", word: "mass" }],
        goods: [
          {
            id: "metal_ore",
            label: "Metal Ore",
            family: "metals",
            class: "trade",
            ledger_unit: "t",
            quote_unit: "t",
            stowage: "stow.ore",
            measures: { "si.mass_kg": 1000, "si.volume_l": 500 },
            reference_major: 70,
          },
          {
            id: "metals",
            label: "Metal Concentrate",
            family: "metals",
            class: "trade",
            ledger_unit: "t",
            quote_unit: "t",
            stowage: "stow.bulk",
            measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
            reference_major: 50,
          },
          {
            id: "osmium_brick",
            label: "Osmium Brick",
            family: "alloys",
            class: "trade",
            ledger_unit: "t",
            quote_unit: "t",
            stowage: "stow.bulk",
            measures: { "si.mass_kg": 1000, "si.volume_l": 20 },
            reference_major: 5000,
          },
          {
            id: "",
            label: "Bad Cargo",
            family: "parts",
            class: "trade",
            ledger_unit: "t",
            quote_unit: "t",
            stowage: "crate",
            measures: { "si.mass_kg": 0, "si.volume_l": -10 },
            reference_major: 0,
          },
        ],
      };

      const gcrBefore = analyzeGoodsCatalogReadiness(gcrDoc);
      expect(gcrBefore.isGoodsTable).toBe(gcrSec.beforeHeal.isGoodsTable);
      expect(gcrBefore.totalGoods).toBe(gcrSec.beforeHeal.totalGoods);
      expect(gcrBefore.hasRequiredMeasures).toBe(gcrSec.beforeHeal.hasRequiredMeasures);
      expect(gcrBefore.hasPropellant).toBe(gcrSec.beforeHeal.hasPropellant);
      expect(gcrBefore.hasProvisions).toBe(gcrSec.beforeHeal.hasProvisions);
      expect(gcrBefore.totalErrors).toBe(gcrSec.beforeHeal.totalErrors);
      expect(gcrBefore.totalWarnings).toBe(gcrSec.beforeHeal.totalWarnings);
      expect(gcrBefore.autoFixableCount).toBe(gcrSec.beforeHeal.autoFixableCount);
      expect(gcrBefore.manualActionCount).toBe(gcrSec.beforeHeal.manualActionCount);
      expect(gcrBefore.readinessScore).toBe(gcrSec.beforeHeal.readinessScore);
      expect(gcrBefore.readyForRelease).toBe(gcrSec.beforeHeal.readyForRelease);

    }

    // Unified Charter Contract & Passenger Economy Readiness Scorecard & 4-Stage Healer (engine #96)
    {
      const ccrSec = FIXTURE.charterContractReadinessAndHealer;
      const ccrPorts = [
        { id: "ceres", venue: "ceres", location: "ceres", area: "belt", rooms: {}, orgs: [], vendors: [] },
        { id: "stickney", venue: "stickney", location: "stickney", area: "mars", rooms: {}, orgs: [], vendors: [] },
      ];
      const ccrBrokenDoc: JsonValue = {
        manifest: { id: "tacsim.charters.broken_golden", version: 1, kind: "campaign_seed" },
        entries: {
          "crew.orphan": {
            kind: "crew_offer",
            def: {
              npc: "npc.missing_driller",
              terms: { schema: 1, port: "ghost_station", duties: ["mining", "mining", "piracy"] },
            },
          },
          "npc.nadia": {
            kind: "npc",
            def: {
              name: "Nadia",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c10_slack_line",
              tier: "minor",
              profile: { command_refs: [] },
            },
          },
          "passenger.nadia": {
            kind: "passenger",
            def: {
              npc: "npc.nadia",
              origin: "ceres",
              destination: "ghost_port",
              opening_fare_minor: 40000,
              max_fare_minor: 40000,
              funding_minor: 20000,
            },
          },
        },
      };

      const ccrBefore = analyzeCharterPackReadiness(ccrBrokenDoc, ccrPorts);
      expect(ccrBefore.crewCount).toBe(ccrSec.brokenBefore.crewCount);
      expect(ccrBefore.passengerCount).toBe(ccrSec.brokenBefore.passengerCount);
      expect(ccrBefore.orphanNpcCount).toBe(ccrSec.brokenBefore.orphanNpcCount);
      expect(ccrBefore.unknownPortCount).toBe(ccrSec.brokenBefore.unknownPortCount);
      expect(ccrBefore.flatFareCount).toBe(ccrSec.brokenBefore.flatFareCount);
      expect(ccrBefore.totalErrors).toBe(ccrSec.brokenBefore.totalErrors);
      expect(ccrBefore.totalWarnings).toBe(ccrSec.brokenBefore.totalWarnings);
      expect(ccrBefore.autoFixableCount).toBe(ccrSec.brokenBefore.autoFixableCount);
      expect(ccrBefore.readinessScore).toBe(ccrSec.brokenBefore.readinessScore);
      expect(ccrBefore.readyForRelease).toBe(ccrSec.brokenBefore.readyForRelease);

      // Empty pack bootstrap
      const ccrEmptyDoc: JsonValue = {
        manifest: { id: "tacsim.charters.empty", version: 1, kind: "campaign_seed" },
        entries: {},
      };
      const ccrEB = analyzeCharterPackReadiness(ccrEmptyDoc, ccrPorts);
      expect(ccrEB.hasCharters).toBe(ccrSec.emptyBefore.hasCharters);
      expect(ccrEB.totalErrors).toBe(ccrSec.emptyBefore.totalErrors);
      expect(ccrEB.totalWarnings).toBe(ccrSec.emptyBefore.totalWarnings);
      expect(ccrEB.autoFixableCount).toBe(ccrSec.emptyBefore.autoFixableCount);
      expect(ccrEB.readinessScore).toBe(ccrSec.emptyBefore.readinessScore);
      expect(ccrEB.readyForRelease).toBe(ccrSec.emptyBefore.readyForRelease);

    }

    // Live Studio Command Center (31-Domain + Quality Delta + Cross-Pack) & 1-Click Fix (engine #108)
    {
      const lccSec = FIXTURE.liveStudioCommandCenterAndOneClickFix;
      const lccStaged: StagedWorkspaceFile[] = [
        {
          id: lccSec.stationId,
          repoPath: lccSec.stationRepoPath,
          baselineDoc: lccSec.baseStation,
          currentDoc: lccSec.editedStation,
          checked: true,
          digest: "s1",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
        {
          id: lccSec.castId,
          repoPath: lccSec.castRepoPath,
          baselineDoc: lccSec.baseCast,
          currentDoc: lccSec.brokenCast,
          checked: true,
          digest: "c1",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
        {
          id: lccSec.regionId,
          repoPath: lccSec.regionRepoPath,
          baselineDoc: lccSec.baseRegion,
          currentDoc: lccSec.regressedRegion,
          checked: true,
          digest: "r1",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ];

      const lccBefore = buildLiveStudioCommandCenter(null, lccStaged);
      expect(lccBefore.stagedPackCount).toBe(lccSec.expectedBefore.stagedPackCount);
      expect(lccBefore.auditedStagedCount).toBe(lccSec.expectedBefore.auditedStagedCount);
      expect(lccBefore.regressedPackCount).toBe(lccSec.expectedBefore.regressedPackCount);
      expect(lccBefore.improvedPackCount).toBe(lccSec.expectedBefore.improvedPackCount);
      expect(lccBefore.crossPackBrokenCount).toBe(lccSec.expectedBefore.crossPackBrokenCount);
      expect(lccBefore.autoFixableTotal).toBe(lccSec.expectedBefore.autoFixableTotal);
      expect(lccBefore.blockerCount).toBe(lccSec.expectedBefore.blockerCount);
      expect(lccBefore.liveReadinessScore).toBe(lccSec.expectedBefore.liveReadinessScore);
      expect(lccBefore.releaseVerdict).toBe(lccSec.expectedBefore.releaseVerdict);
      expect(lccBefore.oneClickFixAvailable).toBe(lccSec.expectedBefore.oneClickFixAvailable);
      expect(lccBefore.oneClickFixSummary).toBe(lccSec.expectedBefore.oneClickFixSummary);
      expect(
        lccBefore.liveHotspots.map((h) => ({
          packId: h.packId,
          domain: h.domain,
          pillarId: h.pillarId,
          stagedErrorCount: h.stagedErrorCount,
          stagedWarningCount: h.stagedWarningCount,
          regressed: h.regressed,
          scoreDelta: h.scoreDelta,
          crossPackBreakCount: h.crossPackBreakCount,
          autoFixableCount: h.autoFixableCount,
          recommendedAction: h.recommendedAction,
          urgencyScore: h.urgencyScore,
          severityTier: h.severityTier,
        })),
      ).toEqual(lccSec.expectedBefore.hotspots);

      const lccFix1 = executeLiveStudioOneClickFix(null, lccStaged);
      expect(lccFix1.applied).toBe(lccSec.expectedFix1.applied);
      expect(lccFix1.healedDomainFilesCount).toBe(lccSec.expectedFix1.healedDomainFilesCount);
      expect(lccFix1.healedDomainActions).toBe(lccSec.expectedFix1.healedDomainActions);
      expect(lccFix1.syncedCrossPackFilesCount).toBe(lccSec.expectedFix1.syncedCrossPackFilesCount);
      expect(lccFix1.syncedCrossPackLinks).toBe(lccSec.expectedFix1.syncedCrossPackLinks);
      expect(lccFix1.updatedDocs.map((u) => u.id)).toEqual(lccSec.expectedFix1.updatedIds);
      expect(lccFix1.beforeScore).toBe(lccSec.expectedFix1.beforeScore);
      expect(lccFix1.afterScore).toBe(lccSec.expectedFix1.afterScore);
      expect(lccFix1.beforeVerdict).toBe(lccSec.expectedFix1.beforeVerdict);
      expect(lccFix1.afterVerdict).toBe(lccSec.expectedFix1.afterVerdict);
      expect(lccFix1.afterReport.regressedPackCount).toBe(lccSec.expectedFix1.afterRegressedPackCount);
      expect(lccFix1.afterReport.crossPackBrokenCount).toBe(lccSec.expectedFix1.afterCrossPackBrokenCount);
      expect(lccFix1.summary).toBe(lccSec.expectedFix1.summary);

      const lccAfterStaged = lccStaged.map((f) => {
        const upd = lccFix1.updatedDocs.find((u) => u.id === f.id);
        return upd ? { ...f, currentDoc: upd.nextDoc } : f;
      });
      const lccFix2 = executeLiveStudioOneClickFix(null, lccAfterStaged);
      expect(lccFix2.applied).toBe(lccSec.expectedFix2Applied);
    }

    // Pack Cloner Post-Clone Verification, Slug-Leak Scrubber & Auto-Heal (engine #109)
    {
      const pcvSec = FIXTURE.packClonerVerificationAndAutoHeal;
      const pcvProject = (c: ReturnType<typeof cloneWithFreshEntryIds>) => ({
        entryIds: Object.keys((c.result.primary.doc as { entries: object }).entries),
        renamedEntryCount: c.renamedEntryCount,
        integrityScore: c.verification.integrityScore,
        collidingEntryIds: c.verification.collidingEntryIds,
        leakedSlugPaths: c.verification.leakedSlugPaths,
        readyToStage: c.verification.readyToStage,
        summary: c.verification.summary,
      });
      const pcvSt = cloneWithFreshEntryIds(
        pcvSec.srcStationDoc,
        "neighborhood.ceres_dock",
        "atlas/neighborhood.ceres_dock.json",
        "pallas_dock",
        "Pallas Dock",
        null,
        [],
      );
      expect(pcvProject(pcvSt)).toEqual(pcvSec.expectedStationClone);
      const pcvReg = cloneWithFreshEntryIds(
        pcvSec.brokenRegionDoc,
        "region.old_crater",
        "atlas/region.old_crater.json",
        "juno_crater",
        "",
        null,
        [],
      );
      expect(pcvProject(pcvReg)).toEqual(pcvSec.expectedRegionClone);

      const pcvColDraft = cloneDocumentWithNewSlug(
        pcvSec.brokenRegionDoc,
        "region.old_crater",
        "atlas/region.old_crater.json",
        "juno_crater",
        "Juno Crater",
      );
      const pcvColVer = verifyClonedPack(
        pcvSec.brokenRegionDoc,
        "region.old_crater",
        "atlas/region.old_crater.json",
        pcvColDraft,
        null,
        [{ id: "region.juno_crater", repoPath: "atlas/region.juno_crater.json", currentDoc: null }],
      );
      expect(pcvColVer.packIdCollision).toBe(pcvSec.expectedCollision.packIdCollision);
      expect(pcvColVer.readyToStage).toBe(pcvSec.expectedCollision.readyToStage);
      expect(pcvColVer.integrityScore).toBe(pcvSec.expectedCollision.integrityScore);
      expect(pcvColVer.summary).toBe(pcvSec.expectedCollision.summary);
    }

    // Storefront 3-File Bundle Economics & 1-Click Auto-Tuner (engine #112)
    {
      const sbeSec = FIXTURE.storefrontBundleEconomicsAndAutoTune;
      const sbeCat: CatalogData = {
        ...emptyCatalog(),
        stations: [
          {
            pack_id: "neighborhood.ceres_freeport",
            name: "Ceres Freeport",
            version: 4,
            latched_version: 4,
            rooms: [
              { id: "room.c01_dock", name: "Dock", zone: "docks", tags: [], details: [] },
              { id: "room.c10_exchange", name: "Main Exchange", zone: "public", tags: [], details: [] },
            ],
          },
        ],
        ports: [
          {
            id: "ceres_port",
            venue: "ceres_freeport",
            location: "ceres_freeport",
            area: "neighborhood.ceres_freeport",
            rooms: {},
            orgs: [],
            vendors: [],
          },
        ],
        goods: [
          { id: "structural_alloys", label: "Structural Alloys", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 720 },
          { id: "water", label: "Water Ice", family: "volatiles", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 140 },
        ],
      };

      const sbeBefore = analyzeStorefrontBundleEconomics(sbeSec.riskySpec, sbeCat);
      expect(sbeBefore).toEqual(sbeSec.expectedBefore);

      const sbeTune1 = autoTuneStorefrontBundleSpec(sbeSec.riskySpec, sbeCat);
      expect(sbeTune1.changed).toBe(sbeSec.expectedTune1.changed);
      expect(sbeTune1.tunedCapital).toBe(sbeSec.expectedTune1.tunedCapital);
      expect(sbeTune1.tunedPricesCount).toBe(sbeSec.expectedTune1.tunedPricesCount);
      expect(sbeTune1.fixedRoomOrPortCount).toBe(sbeSec.expectedTune1.fixedRoomOrPortCount);
      expect(sbeTune1.totalActions).toBe(sbeSec.expectedTune1.totalActions);
      expect(sbeTune1.tunedSpec.roomId).toBe(sbeSec.expectedTune1.tunedRoomId);
      expect(sbeTune1.tunedSpec.portId).toBe(sbeSec.expectedTune1.tunedPortId);
      expect(sbeTune1.tunedSpec.capitalMajor).toBe(sbeSec.expectedTune1.tunedCapitalMajor);
      expect(sbeTune1.tunedSpec.goods).toEqual(sbeSec.expectedTune1.tunedGoods);
      expect(sbeTune1.afterReport).toEqual(sbeSec.expectedTune1.afterReport);
      expect(sbeTune1.summary).toBe(sbeSec.expectedTune1.summary);

      const sbeTune2 = autoTuneStorefrontBundleSpec(sbeTune1.tunedSpec, sbeCat);
      expect(sbeTune2.changed).toBe(sbeSec.expectedTune2Changed);
    }

    // Cast Pack Dialogue QA Battery, 2350 Lore Linter & 1-Click Auto-Grounder (engine #113)
    {
      const cdqSec = FIXTURE.castPackDialogueQaAndAutoGround;
      const cdqBefore = runCastPackDialogueQa(cdqSec.brokenCastDoc);
      expect(cdqBefore).toEqual(cdqSec.expectedBefore);

    }

    // Combat Unit Matchup Parity Gate & 1-Click Counter-Tuner (engine #115)
    {
      const umpSec = FIXTURE.unitMatchupParityAndCounterTuner;
      const umpLeft = extractUnitShipModel(umpSec.protoDoc)!;
      const umpParityOpp = buildBenchmarkOpponentModel(umpSec.parityTargetPreset);
      const umpParityBefore = analyzeUnitMatchupParity(umpLeft, umpParityOpp, {
        rangeM: 1000,
        facet: "front",
        goalMode: "parity",
      });
      expect(umpParityBefore).toEqual(umpSec.expectedParityBefore);

      const umpParityTune1 = autoTuneUnitDocForMatchup(umpSec.protoDoc, umpParityOpp, {
        rangeM: 1000,
        facet: "front",
        goalMode: "parity",
      });
      const umpParityTune2 = autoTuneUnitDocForMatchup(umpParityTune1.doc, umpParityOpp, {
        rangeM: 1000,
        facet: "front",
        goalMode: "parity",
      });
      expect(umpParityTune1.changed).toBe(umpSec.expectedParityTune1.changed);
      expect(umpParityTune1.fixesApplied).toBe(umpSec.expectedParityTune1.fixesApplied);
      expect(umpParityTune1.tunedThermal).toBe(umpSec.expectedParityTune1.tunedThermal);
      expect(umpParityTune1.tunedHullScale).toBe(umpSec.expectedParityTune1.tunedHullScale);
      expect(umpParityTune1.hullScaleFactor).toBe(umpSec.expectedParityTune1.hullScaleFactor);
      expect(umpParityTune1.heatDissipationBefore).toBe(umpSec.expectedParityTune1.heatDissipationBefore);
      expect(umpParityTune1.heatDissipationAfter).toBe(umpSec.expectedParityTune1.heatDissipationAfter);
      expect(umpParityTune1.afterReport).toEqual(umpSec.expectedParityTune1.afterReport);
      expect(umpParityTune2.changed).toBe(umpSec.expectedParityTune2Changed);

      const umpCounterOpp = buildBenchmarkOpponentModel(umpSec.counterTargetPreset);
      const umpCounterBefore = analyzeUnitMatchupParity(umpLeft, umpCounterOpp, {
        rangeM: 1000,
        facet: "front",
        goalMode: "counter",
      });
      expect(umpCounterBefore).toEqual(umpSec.expectedCounterBefore);
      const umpCounterTune1 = autoTuneUnitDocForMatchup(umpSec.protoDoc, umpCounterOpp, {
        rangeM: 1000,
        facet: "front",
        goalMode: "counter",
      });
      const umpCounterTune2 = autoTuneUnitDocForMatchup(umpCounterTune1.doc, umpCounterOpp, {
        rangeM: 1000,
        facet: "front",
        goalMode: "counter",
      });
      expect(umpCounterTune1.changed).toBe(umpSec.expectedCounterTune1.changed);
      expect(umpCounterTune1.fixesApplied).toBe(umpSec.expectedCounterTune1.fixesApplied);
      expect(umpCounterTune1.hullScaleFactor).toBe(umpSec.expectedCounterTune1.hullScaleFactor);
      expect(umpCounterTune1.afterReport).toEqual(umpSec.expectedCounterTune1.afterReport);
      expect(umpCounterTune2.changed).toBe(umpSec.expectedCounterTune2Changed);
    }

    // Workspace Semantic Breaking-Change Classifier & Reviewer Checklist (engine #117)
    {
      const sbcSec = FIXTURE.semanticBreakingChangeClassifier;
      const sbcRep = classifyWorkspaceBreakingChanges(sbcSec.stagedFiles);
      expect(sbcRep).toEqual(sbcSec.expectedReport);
      expect(formatWorkspaceMigrationMarkdown(sbcRep)).toBe(sbcSec.expectedMarkdown);
    }

    // In-World Live Context Inspector & Cross-Entity Jump Matrix (engine #121)
    {
      const iwSec = FIXTURE.inworldLiveContextInspector;
      const iwStaffed = resolveInworldEditContext(iwSec.staffedCase.room, iwSec.catalog, {
        activeUnitQuery: iwSec.staffedCase.activeUnitQuery,
        stagedPackIds: iwSec.staffedCase.stagedPackIds,
      });
      expect(iwStaffed).toEqual(iwSec.staffedCase.expected);

      const iwVacant = resolveInworldEditContext(iwSec.vacantCase.room, iwSec.catalog, {
        activeUnitQuery: iwSec.vacantCase.activeUnitQuery,
        stagedPackIds: iwSec.vacantCase.stagedPackIds,
      });
      expect(iwVacant).toEqual(iwSec.vacantCase.expected);
    }

    // Quest Giver Workload & Narrative Graph Rebalancer (engine #126)
    {
      const gwSec = FIXTURE.questGiverWorkloadRebalancer;
      const gwBefore = auditQuestGiverWorkload(
        extractQuestModels(gwSec.overloadedDoc),
        gwSec.catalog,
        gwSec.maxQuestsPerGiver,
      );
      expect(gwBefore).toEqual(gwSec.expectedBefore);

    }

    // Multi-Station Catalog Atmosphere & Sensory Depth Benchmark (engine #133)
    {
      const csaSec = FIXTURE.catalogStationAtmosphereBenchmark;
      expect(auditCatalogStationAtmosphere(csaSec.mixedCatalog)).toEqual(csaSec.expectedMixed);
      expect(auditCatalogStationAtmosphere(emptyCatalog())).toEqual(csaSec.expectedEmpty);
    }

    // Catalog-Wide NPC & Hub Staffing Coverage Matrix (engine #135)
    {
      const cccSec = FIXTURE.catalogCastCoverageMatrix;
      expect(auditCatalogCastCoverage(cccSec.gappedCatalog)).toEqual(cccSec.expectedGapped);
      expect(auditCatalogCastCoverage(cccSec.healthyCatalog)).toEqual(cccSec.expectedHealthy);
    }

    // Goods Economy Price-Tier, Value-Density & Stowage Balance Benchmark (engine #138)
    {
      const gedSec = FIXTURE.goodsEconomyDensityBenchmark;
      expect(benchmarkGoodsEconomyDensity(gedSec.diverseDoc)).toEqual(gedSec.expectedDiverse);
      expect(benchmarkGoodsEconomyDensity(gedSec.narrowDoc)).toEqual(gedSec.expectedNarrow);
    }

    // Multi-Pack Catalog Quest Suite & Port Coverage Auditor (engine #140)
    {
      const cqcSec = FIXTURE.catalogQuestCoverageMatrix;
      const hRep = auditCatalogQuestCoverage(cqcSec.healthyPacks, cqcSec.healthyCatalog);
      expect(hRep.packCount).toBe(cqcSec.expectedHealthy.packCount);
      expect(hRep.totalQuests).toBe(cqcSec.expectedHealthy.totalQuests);
      expect(hRep.totalPortCount).toBe(cqcSec.expectedHealthy.totalPortCount);
      expect(hRep.coveredPortCount).toBe(cqcSec.expectedHealthy.coveredPortCount);
      expect(hRep.portCoveragePct).toBe(cqcSec.expectedHealthy.portCoveragePct);
      expect(hRep.coveredPillarCount).toBe(cqcSec.expectedHealthy.coveredPillarCount);
      expect(hRep.missingPillars).toEqual(cqcSec.expectedHealthy.missingPillars);
      expect(hRep.crossPackEdgeCount).toBe(cqcSec.expectedHealthy.crossPackEdgeCount);
      expect(hRep.maxChainDepth).toBe(cqcSec.expectedHealthy.maxChainDepth);
      expect(hRep.overCapGiverCount).toBe(cqcSec.expectedHealthy.overCapGiverCount);
      expect(hRep.errorCount).toBe(cqcSec.expectedHealthy.errorCount);
      expect(hRep.warningCount).toBe(cqcSec.expectedHealthy.warningCount);
      expect(hRep.score).toBe(cqcSec.expectedHealthy.score);
      expect(hRep.summary).toBe(cqcSec.expectedHealthy.summary);
      expect(hRep.markdownReport).toBe(cqcSec.expectedHealthy.markdownReport);

      const dRep = auditCatalogQuestCoverage(cqcSec.degradedPacks, cqcSec.degradedCatalog);
      expect(dRep.packCount).toBe(cqcSec.expectedDegraded.packCount);
      expect(dRep.totalQuests).toBe(cqcSec.expectedDegraded.totalQuests);
      expect(dRep.totalPortCount).toBe(cqcSec.expectedDegraded.totalPortCount);
      expect(dRep.coveredPortCount).toBe(cqcSec.expectedDegraded.coveredPortCount);
      expect(dRep.portCoveragePct).toBe(cqcSec.expectedDegraded.portCoveragePct);
      expect(dRep.coveredPillarCount).toBe(cqcSec.expectedDegraded.coveredPillarCount);
      expect(dRep.missingPillars).toEqual(cqcSec.expectedDegraded.missingPillars);
      expect(dRep.crossPackEdgeCount).toBe(cqcSec.expectedDegraded.crossPackEdgeCount);
      expect(dRep.maxChainDepth).toBe(cqcSec.expectedDegraded.maxChainDepth);
      expect(dRep.overCapGiverCount).toBe(cqcSec.expectedDegraded.overCapGiverCount);
      expect(dRep.errorCount).toBe(cqcSec.expectedDegraded.errorCount);
      expect(dRep.warningCount).toBe(cqcSec.expectedDegraded.warningCount);
      expect(dRep.score).toBe(cqcSec.expectedDegraded.score);
      expect(dRep.findings.map((f) => f.code)).toEqual(cqcSec.expectedDegraded.findingCodes);
      expect(dRep.portRows.map((p) => `${p.portId}:${p.questCount}`)).toEqual(
        cqcSec.expectedDegraded.portOrder,
      );
      expect(dRep.giverRows.map((g) => `${g.npcId}:${g.questCount}:${g.overCap}`)).toEqual(
        cqcSec.expectedDegraded.giverOrder,
      );
      expect(dRep.summary).toBe(cqcSec.expectedDegraded.summary);
      expect(dRep.markdownReport).toBe(cqcSec.expectedDegraded.markdownReport);
    }

    // Multi-Leg Ship Convoy Voyage & Fuel-Stop Mission Planner (engine #141)
    {
      const smlSec = FIXTURE.shipMultiLegMissionPlanner;
      expect(
        planMultiLegShipMission(smlSec.drayDoc, {
          routeId: "inner_belt_milk_run",
          cargoLoadPct: 100,
          allowPortRefuel: true,
        }),
      ).toEqual(smlSec.expectedInnerBelt);
      expect(
        planMultiLegShipMission(smlSec.drayDoc, {
          routeId: "mars_corridor_express",
          cargoLoadPct: 100,
          allowPortRefuel: true,
        }),
      ).toEqual(smlSec.expectedMarsExpress);
      expect(
        planMultiLegShipMission(smlSec.shortTankDoc, {
          routeId: "outer_frontier_loop",
          cargoLoadPct: 100,
          allowPortRefuel: true,
        }),
      ).toEqual(smlSec.expectedOuterBlocked);
    }

  });
});
