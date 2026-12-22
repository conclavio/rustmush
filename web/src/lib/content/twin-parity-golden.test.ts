// T-11 (Content Studio): Shared Cross-Client Twin Parity Golden Suite (Web half).
// Reads `crates/tacsim/tests/fixtures/studio_twin_parity.json` — the EXACT same
// fixture file consumed by Unity's `TacSimTwinParityGoldenTests.cs` — and asserts
// bit-for-bit identical numeric, rounding, and diagnostic parity across clients.
import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { analyzeArenaPack, applyArenaScenarioPreset } from "./arena-studio";
import {
  analyzeArenaMatchFairness,
  analyzeArenaReadiness,
  auditArenaRoutes,
  autoBalanceArenaFairness,
  benchmarkArenaSuite,
  healArenaFull,
} from "./arena-route-audit";
import {
  analyzeAmmunition,
  analyzeBallisticsPowerPackReadiness,
  analyzeComputeCore,
  analyzePowerPlant,
  analyzeResolution,
  auditCatalogBallisticsPowerSuite,
  buildAmmunitionPresetPatch,
  buildComputeCorePresetPatch,
  buildPowerPlantPresetPatch,
  buildResolutionPresetPatch,
  evaluateReferenceEngagements,
  healBallisticsPowerPack,
  type AmmunitionPresetId,
  type ComputeCorePresetId,
  type PowerPlantPresetId,
} from "./ballistics-power-studio";
import {
  applyBatchWithRegressionHeal,
  evaluateBatchSafetyGuard,
  previewBatchBundle,
  previewBatchMacro,
} from "./batch-rebalance";
import {
  analyzeCastPackReleaseGate,
  analyzeCastTokenAndLoreBudget,
  auditCatalogCastCoverage,
  healCastPackFull,
  healCastPackHygieneAndBudget,
} from "./cast-pack-audit";
import {
  analyzeCharterCoverageAndYield,
  analyzeCharterPackReadiness,
  auditCatalogCharterPortfolio,
  auditCharterContracts,
  healCharterPackFull,
  seedMissingCharterCoverage,
} from "./charter-contract-audit";
import { computeEngineHitProbPct, evaluateEngineHitPermille } from "./catalog-editor";
import {
  buildBenchmarkOpponentModel,
  buildUnitCounterPickMatrix,
  evaluateUnitAgainstBenchmarks,
  resolveEngineHitDamage,
  runFleetRoundRobinTournament,
  simulateUnitDuel,
  sweepDuelAcrossRanges,
} from "./combat-duel-sim";
import {
  auditCorridorArbitrageStability,
  computeCorridorArbitrage,
  stabilizeCorridorArbitrage,
} from "./corridor-arbitrage";
import {
  analyzeCorridorServiceReadiness,
  auditCorridorNetwork,
  healCorridorNetworkServices,
} from "./corridor-network-audit";
import {
  buildFleetTradeAssignmentMatrix,
  planCorridorTradeLoops,
  seedBackhaulReturnLeg,
  simulateCorridorVoyages,
  upsertCorridorTradeLeg,
} from "./corridor-voyage-sim";
import {
  addProvingScenarioFromPreset,
  addRaiderWaveFromPreset,
  analyzeEncounterSuiteReadiness,
  analyzeProvingScenarios,
  analyzeRaiderCampaignCurve,
  analyzeRaidersDoc,
  applyPicketEngagementPreset,
  auditEncounterCatalogMatrix,
  auditPicketCast,
  auditProvingScenarios,
  auditRaidersEncounter,
  autoTuneRaiderEscalation,
  evaluateRaiderPartyBudget,
  healEncounterSuite,
  simulatePicketEngagement,
  type ProvingFormationPresetId,
  type RaiderWavePresetId,
} from "./encounter-studio";
import {
  auditFleetClassTiers,
  auditFleetRosterCoverage,
  buildFleetBalanceReport,
  normalizeUnitToClassBudget,
} from "./fleet-balance";
import {
  analyzeGoodsCatalogReadiness,
  analyzeGoodsValueChain,
  auditGoodsCatalog,
  benchmarkGoodsEconomyDensity,
  healGoodsCatalogFull,
  normalizeGoodsPriceTiers,
  planMixedHoldCargo,
  stampGoodPreset,
} from "./goods-catalog-audit";
import {
  auditCatalogOrphans,
  previewWorkspaceFindReplace,
} from "./global-search";
import {
  analyzeGroundWeaponPackReadiness,
  auditCatalogWeaponArsenal,
  healGroundWeaponPack,
} from "./ground-weapon-audit";
import {
  analyzeGovernedHardware,
  analyzeGovernedHardwarePackReadiness,
  analyzeHardwareRecipe,
  analyzeRelayNetwork,
  applyGovernedHardwarePreset,
  applyHardwareRecipePreset,
  auditCatalogRelayHardwareEcosystem,
  hardenRelayRedundancy,
  healGovernedHardwarePack,
  simulateGovernedFabMonth,
  simulateRelayFailover,
} from "./hardware-relay-studio";
import {
  analyzeHullLayupReadiness,
  auditHullLayupPack,
  healHullLayupFleetPack,
  scheduleShipyardQueue,
  stampHullLayupPreset,
} from "./hull-layup-audit";
import {
  analyzeIndustryPackReadiness,
  analyzeSupplyChainBottlenecks,
  auditIndustryPack,
  autoBalanceAllRecipeWorkUnits,
  healIndustryPackFull,
  stampIndustryRecipePreset,
  type IndustryRecipePresetId,
} from "./industry-facility-audit";
import {
  analyzeDollCoverage,
  auditCatalogLookCoverage,
  buildArchetypeDoll,
  mirrorLeftToRightDoll,
  paintDollCell,
} from "./look-editor";
import {
  analyzeLookVisualReadiness,
  auditLookSilhouette,
  healLookVisualQuality,
} from "./look-silhouette-audit";
import {
  analyzeDoctrineManifest,
  analyzeMindEnvelope,
  analyzeMindSuiteReadiness,
  applyDoctrineManifestClassPreset,
  auditDoctrineTriad,
  auditMindDoctrineFleetMatrix,
  generateEnvelopePosturePreset,
  healMindSuite,
  type EnvelopePostureKind,
} from "./mind-envelope-studio";
import {
  analyzeMindScript,
  auditMindCallGraph,
  buildMindStarterTemplate,
  pruneDeadMindFunctions,
  type MindStarterKind,
} from "./mind-script-editor";
import {
  analyzeQuestPacing,
  assembleNpcPromptPreview,
  autoGroundCastPackDialogue,
  createNpcFromRolePreset,
  qualifyBareQuestPrerequisites,
  runCastPackDialogueQa,
  runNpcDialogueBattery,
  simulateQuestCampaign,
} from "./npc-dialogue-sim";
import { createQuestFromTemplate, extractQuestModels } from "./quest-editor";
import { auditQuestGiverWorkload, rebalanceQuestGiverWorkload } from "./quest-npc-graph";
import {
  analyzeQuestPackCampaignReadiness,
  auditCatalogQuestCoverage,
  auditQuestPack,
  healQuestPackIntegrity,
} from "./quest-integrity-audit";
import {
  analyzeStationReleaseGate,
  auditCatalogStationPortfolioMatrix,
  healStationReleaseGateFull,
} from "./station-release-gate";
import {
  analyzeUnitReleaseGate,
  auditCatalogUnitFleetMatrix,
  healUnitReleaseGateFull,
} from "./unit-release-gate";
import {
  analyzeWorkspaceQualityDelta,
  analyzeWorkspaceQualityRollup,
  auditWorkspaceCatalogExecutiveMatrix,
  auditWorkspaceExecutiveMatrixDelta,
  healWorkspaceStagedPacks,
  runWorkspaceReleasePipeline,
  type WorkspaceExecutiveDeltaFileInput,
  type WorkspaceQualityFileInput,
} from "./workspace-quality-rollup";
import {
  auditWorkspaceCrossPackRefs,
  syncWorkspaceCrossPackRefs,
  type CrossPackOverlayFileInput,
} from "./staged-catalog-overlay";
import {
  analyzeOuterBodiesReadiness,
  auditOuterBodiesPack,
  computeOuterTransferMatrix,
  healOuterBodiesPack,
  planFrontierMiningCircuit,
  planOuterExpedition,
  stampOuterBodyPreset,
  type OuterBodyPresetId,
} from "./outer-bodies-studio";
import {
  analyzePrReleaseImpact,
  analyzeWorkspaceReleasePrep,
  buildWorkspacePrWaveStackExport,
  composePrVerificationMarkdown,
  evaluatePrReadiness,
  planWorkspacePrWaves,
  prepareWorkspaceForPr,
  suggestPrMetadata,
} from "./pr-readiness";
import {
  cloneAndHealDocumentWithNewSlug,
  cloneDocumentWithNewSlug,
  cloneVariantFamilyBatch,
  parseVariantFamilySpecs,
  verifyClonedPack,
} from "./pack-cloner";
import {
  analyzeWorkspaceBlastRadius,
  healPackReleaseGraph,
  planPackReleaseWaves,
} from "./pack-dependency-dag";
import { emptyCatalog, type CatalogData, type GoodCatalogEntry, type UnitCatalogEntry } from "./store";
import {
  extractLorePools,
  extractNpcModels,
  type LorePoolEditorModel,
  type NpcEditorModel,
} from "./npc-editor";
import {
  analyzeProvingConduct,
  analyzeRelayConductSuiteReadiness,
  applyProvingConductPreset,
  applyRelayServicePreset,
  auditProvingConduct,
  auditRelayServiceSla,
  estimateRelayDailyThroughput,
  healRelayConductSuite,
} from "./relay-conduct-studio";
import {
  buildWorkspaceReleaseDossier,
  compareReleaseDossiers,
  computeFnv1a32Hex,
  parseReleaseDossierManifest,
} from "./release-dossier";
import {
  analyzeRegionBiomeReadiness,
  auditCatalogRegionAtlas,
  healRegionBiomePack,
} from "./region-biome-audit";
import {
  buildNewArenaDraft,
  buildNewCastPackDraft,
  buildNewCorridorDraft,
  buildNewEncounterDraft,
  buildNewMindDoctrineDraft,
  buildNewQuestPackDraft,
  buildNewRegionBiomeDraft,
  buildNewStationDraft,
  previewWizardDraftQuality,
  type ArenaArchetype,
  type CastPackArchetype,
  type CorridorArchetype,
  type EncounterArchetype,
  type MindDoctrineArchetype,
  type QuestPackArchetype,
  type RegionBiomeArchetype,
} from "./studio-wizards";
import { resolveInworldEditContext } from "./inworld-shortcuts";
import {
  analyzeRelayCoverageReadiness,
  healRelayNetworkCoverage,
} from "./relay-coverage-audit";
import {
  analyzeMiningToolReadiness,
  analyzeResourceTableReadiness,
  analyzeToolSortie,
  applyMiningToolPreset,
  applyOptimalMiningPreset,
  auditResourceTable,
  benchmarkMiningToolMatrix,
  auditCatalogFieldOpsSuite,
  healMiningTool,
  healResourceTable,
  simulateMiningShift,
  stampResourcePreset,
  type MiningRichness,
} from "./resource-tool-audit";
import {
  analyzeShipInteriorResilience,
  healShipInteriorFull,
} from "./ship-interior-audit";
import {
  analyzeShipFlightReadiness,
  analyzeShipMissionEnvelope,
  auditShipLogisticsRail,
  autoSizeShipForMission,
  healShipFlightLogistics,
  planMultiLegShipMission,
} from "./ship-logistics-rail-audit";
import {
  analyzeSensorEwMatrix,
  analyzeSensorEwPackReadiness,
  applySensorEwPreset,
  auditCatalogSensorEwSuite,
  healSensorEwPack,
  simulateSensorDetectionEnvelope,
  type SensorEwPresetId,
} from "./sensor-ew-matrix";
import {
  analyzeSpaceMountBallistics,
  analyzeSpaceMountPackReadiness,
  applySpaceMountPreset,
  healSpaceMountPack,
  type SpaceMountPresetId,
} from "./space-mount-ballistics";
import {
  analyzeSpaceFit,
  analyzeSpaceFitPackReadiness,
  applySpaceFitPreset,
  auditCatalogSpaceOrdnanceSuite,
  healSpaceFitPack,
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
  analyzePortStorefrontReadiness,
  healPortStorefrontFull,
  simulatePortSolvencyStress,
  stabilizePortSolvency,
  stampStorefrontVendorPreset,
  type StorefrontVendorPresetId,
} from "./storefront-economics";
import {
  auditCatalogDomainCoverage,
  buildAuthoringBacklogPlan,
  buildLiveStudioCommandCenter,
  buildStudioTriageQueue,
  executeLiveStudioOneClickFix,
} from "./studio-health-dashboard";
import {
  auditCatalogEconomyNetwork,
  auditSupplyChainResilience,
  buildSupplyChainGraph,
  expandSupplyChainBom,
  formatSupplyChainResilienceMarkdown,
  rebalanceUnderwaterRecipes,
} from "./supply-chain-graph";
import {
  planLiveWorldDriftSync,
  reconcileStagedDriftVersions,
} from "./integrity-audit";
import {
  classifyWorkspaceBreakingChanges,
  formatWorkspaceMigrationMarkdown,
} from "./semantic-diff";
import {
  auditStationFloorplanGeometry,
  autoPackAndRepairStationGeometry,
  stampStationWingTemplate,
} from "./station-autolayout";
import {
  analyzeStationDetailReadiness,
  auditCatalogStationAtmosphere,
  healStationDetails,
} from "./station-detail-audit";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import { applyOccupancyRebalanceToCastDoc, planOccupancyRebalance } from "./station-occupancy";
import {
  analyzeStationPortAccessReadiness,
  optimizeStationPortAccess,
} from "./station-port-binding-audit";
import { autoSanitizeStationProse, lintStationProse } from "./station-prose-linter";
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
  buildBenchmarkComparisonUnit,
  compareUnits,
} from "./unit-compare";
import {
  analyzeUnitLoadoutReadiness,
  healUnitHardpointLoadout,
} from "./unit-hardpoint-audit";
import {
  applyArmorDistributionProfile,
  extractUnitShipModel,
  type UnitShipModel,
} from "./unit-ship-editor";
import {
  analyzeUnitSurvivabilityProfile,
  healUnitVulnerabilityIntegrity,
} from "./unit-vulnerability";
import {
  analyzeWeaponThermalEnvelope,
  autoTuneWeaponThermalEnvelope,
  compareWeaponDefs,
} from "./weapon-compare";
import {
  analyzeCabTemplatesReadiness,
  analyzeWorkshopTariffReadiness,
  applyWorkshopTariffPreset,
  auditCabTemplates,
  auditWorkshopTariff,
  autoAssignUncoveredCabUnits,
  estimateFleetRefitBill,
  healCabTemplatesFull,
  healWorkshopTariffCompliance,
  type WorkshopTariffPresetId,
} from "./workshop-cab-audit";
import {
  filterUnifiedDiffLines,
  parseAndVerifyOfflinePrBundle,
  sanitizePrFilePayloads,
  verifyPrFilePayloads,
  type DiffLine,
  type StagedWorkspaceFile,
} from "./workspace-pr";

const FIXTURE_PATH = path.resolve(
  __dirname,
  "../../../../crates/tacsim/tests/support/studio_twin_parity.json",
);

// The station wizard's decks are joined with the `lift` mode, which the atlas refuses. That fault is
// B-016 of doc 53a, and the documents below are read as if it were mended.
const mendLift = (json: string): string => json.replaceAll('"lift"', '"ladder"');
// eslint-disable-next-line @typescript-eslint/no-explicit-any
const FIXTURE = JSON.parse(mendLift(readFileSync(FIXTURE_PATH, "utf8"))) as any;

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

/** The ground every inline station here stands on, as the atlas rules want it (53a, B-153). */
const HULL = [[0, 0], [300, 0], [300, 300], [0, 300]];
const hullManifest = (slug: string) => ({
  id: `neighborhood.${slug}`,
  version: 1,
  kind: "neighborhood",
  requires: [{ id: `region.${slug}`, version: 1 }],
});
const hullNeighborhood = (slug: string, name: string) => ({
  kind: "neighborhood",
  def: {
    name,
    region: `region.${slug}`,
    locality: `locality.${slug}`,
    setting: "station",
    footprint: HULL,
    room_budget: { target: 4, maximum: 8 },
  },
});
const hullSite = (name: string) => ({
  kind: "site",
  def: { name, site_kind: "site.transit", footprint: HULL },
});

describe("T-11: Shared Cross-Client Twin Parity Golden Fixture (Web)", () => {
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

  it("matches exact combat duel simulator output with custom targetUnit", () => {
    const cfg = FIXTURE.duelSim;
    const baseUnit = (unitId: string, label: string): UnitShipModel => ({
      packId: unitId,
      unitId,
      label,
      unitClass: "armour",
      isShip: false,
      sensorHeightCm: 200,
      heatMax: 1000,
      heatDissipationPerS: 40,
      note: "",
      sections: [],
      components: [],
      facetBands: [],
      silhouettes: [],
      mobilityKind: "tracked",
      maxSpeedCms: 1000,
      accelCms2: 200,
      brakeCms2: 400,
      turnRateMdegS: 45000,
      reverseFactorPct: 50,
      hasLogistics: false,
      dryMassT: 40,
      berths: 1,
      occupantAllowanceKg: 100,
      payloadCeilingKg: 220,
      hasDrive: false,
      driveClass: "",
      accelMg: 0,
      exhaustKms: 0,
      landingAccelMg: 0,
      stowage: [],
      hasInterior: false,
      interiorSpace: "",
      interiorRooms: [],
      interiorExits: [],
      totalArmor: 0,
      totalInternals: 0,
      maxSectionArmor: 0,
    });
    const attacker: UnitShipModel = {
      ...baseUnit("attacker", "Twin Attacker"),
      sections: [
        {
          id: "hull",
          internals: 200,
          facets: [{ id: "front", armor: 300 }],
          consequences: [],
          struckThrough: null,
          totalArmor: 300,
        },
      ],
      components: cfg.attackerWeaponIds.map((wid: string, i: number) => ({
        index: i,
        id: `w_${i}`,
        section: "hull",
        roleKind: "weapon",
        refId: wid,
        coaxial: false,
      })),
    };
    const target: UnitShipModel = {
      ...baseUnit(cfg.target.unitId, cfg.target.label),
      sections: [
        {
          id: "hull",
          internals: cfg.target.internals,
          facets: [
            { id: "front", armor: cfg.target.frontArmor },
            { id: "left", armor: cfg.target.leftArmor },
            { id: "right", armor: cfg.target.rightArmor },
          ],
          consequences: [],
          struckThrough: null,
          totalArmor: cfg.target.frontArmor + cfg.target.leftArmor + cfg.target.rightArmor,
        },
      ],
      silhouettes: [{ band: "left", widthCm: cfg.target.leftWidthCm, heightCm: cfg.target.leftHeightCm }],
    };

    const res = simulateUnitDuel(attacker, {
      targetPresetId: "line_tank",
      rangeM: cfg.rangeM,
      targetFacet: cfg.facet,
      targetUnit: target,
    });
    expect(res.targetArmor).toBe(cfg.expected.targetArmor);
    expect(res.targetInternals).toBe(cfg.expected.targetInternals);
    expect(res.weapons).toHaveLength(cfg.expected.weaponCount);
    expect(res.weapons[0]!.hitProbPct).toBe(cfg.expected.cannonHitProbPct);
    expect(res.weapons[1]!.hitProbPct).toBe(cfg.expected.laserHitProbPct);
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

  it("matches exact inter-body corridor arbitrage, voyage intake cap, and network audit", () => {
    const laneDoc = FIXTURE.corridorEconomy.laneDoc as JsonValue;
    const net = auditCorridorNetwork(laneDoc);
    expect(net.asymmetricPairs).toHaveLength(FIXTURE.corridorEconomy.expected.asymmetricPairCount);

    const goods: GoodCatalogEntry[] = [
      {
        id: "metals",
        label: "Metals",
        family: null,
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 1000 },
        reference_major: 100,
      },
    ];
    const arb = computeCorridorArbitrage(laneDoc, goods);
    expect(arb).toHaveLength(FIXTURE.corridorEconomy.expected.arbitrageCount);
    expect(arb[0]!.fullHoldProfitCr).toBe(FIXTURE.corridorEconomy.expected.fullHoldProfitCr);
    expect(arb[0]!.routeDays).toBeGreaterThanOrEqual(FIXTURE.corridorEconomy.expected.routeDaysMin);
    expect(arb[0]!.routeDays).toBeLessThanOrEqual(FIXTURE.corridorEconomy.expected.routeDaysMax);

    const voy = simulateCorridorVoyages(laneDoc, goods, "dray");
    expect(voy.bestLeg?.unitsLoaded).toBe(FIXTURE.corridorEconomy.expected.bestLegUnitsLoaded);
  });

  it("matches exact NPC prompt assembly, public-only lore filtering, and out-of-scope heading", () => {
    const cfg = FIXTURE.npcDialogue;
    const npc: NpcEditorModel = {
      slug: "twin_factor",
      entryId: cfg.entryId,
      name: cfg.name,
      tier: cfg.tier,
      role: "station",
      roomPack: cfg.roomPack,
      room: cfg.room,
      enabled: true,
      cooldownS: null,
      dailyTokens: null,
      persona: cfg.persona,
      background: cfg.background,
      speechStyle: cfg.speechStyle,
      goals: cfg.goals,
      knows: cfg.knows,
      doesNotKnow: cfg.doesNotKnow,
      tags: cfg.tags,
      interfaces: cfg.interfaces,
      commandRefs: cfg.commandRefs,
      lore: cfg.lore,
      fallback: [],
      watch: [],
      crewTerms: null,
      passengerTerms: null,
    };
    const pools: LorePoolEditorModel[] = cfg.pools.map((p: Record<string, unknown>, i: number) => ({
      entryId: `pool_${i}`,
      tag: String(p.tag ?? ""),
      entries: (p.entries as LorePoolEditorModel["entries"]) ?? [],
    }));
    const preview = assembleNpcPromptPreview(npc, pools);
    expect(preview.attachedLoreCount).toBe(cfg.expected.attachedLoreCount);
    expect(preview.overBudget).toBe(cfg.expected.overBudget);
    expect(preview.missingCommands).toHaveLength(cfg.expected.missingCommandCount);
    expect(preview.assembledPrompt).toContain(cfg.expected.mustContain);
    for (const forbidden of cfg.expected.mustNotContain) {
      expect(preview.assembledPrompt).not.toContain(forbidden);
    }
  });

  it("matches exact Rhai mind API allowlist and unknown call detection", () => {
    const res = analyzeMindScript(FIXTURE.mindScript.source);
    expect(res.hasThinkFn).toBe(FIXTURE.mindScript.expected.hasThinkFn);
    expect(res.apiCalls).toEqual(FIXTURE.mindScript.expected.apiCalls);
    expect([...res.unknownCalls].sort()).toEqual(FIXTURE.mindScript.expected.unknownCalls);
  });

  it("matches exact relay service SLA strict tariff & policy checks", () => {
    const rep = auditRelayServiceSla(FIXTURE.relayServiceSla.doc as JsonValue);
    expect(rep.findings.filter((f) => f.severity === "error")).toHaveLength(
      FIXTURE.relayServiceSla.expected.errorCount,
    );
  });

  it("matches exact industry facility audit & supply-chain DAG (including hull-kit exemption)", () => {
    const goods = FIXTURE.industryAndSupplyChain.goods.map(toGoodEntry);
    const pack = FIXTURE.industryAndSupplyChain.pack as JsonValue;
    const audit = auditIndustryPack(pack, goods);
    expect(audit.recipeCount).toBe(FIXTURE.industryAndSupplyChain.expected.recipeCount);
    expect(audit.underwaterCount).toBe(FIXTURE.industryAndSupplyChain.expected.underwaterCount);
    expect(audit.errorCount).toBe(FIXTURE.industryAndSupplyChain.expected.errorCount);
    const errCodes = audit.findings
      .filter((f) => f.severity === "error")
      .map((f) => f.code)
      .sort();
    expect(errCodes).toEqual(FIXTURE.industryAndSupplyChain.expected.errorCodes);

    const dag = buildSupplyChainGraph(pack, goods);
    expect(dag.underwaterRecipeIds).toHaveLength(FIXTURE.industryAndSupplyChain.expected.dagUnderwaterCount);
    expect(dag.commodities).toHaveLength(FIXTURE.industryAndSupplyChain.expected.dagCommodityCount);
    expect(dag.bestMarginRecipeId).toBe(FIXTURE.industryAndSupplyChain.expected.dagBestMarginRecipeId);
  });

  it("matches exact workshop tariff div_ceil ceiling & fleet turnaround bills", () => {
    const rep = auditWorkshopTariff(FIXTURE.workshopTariff.doc as JsonValue);
    expect(rep.exceedsBayCeiling).toBe(FIXTURE.workshopTariff.expected.exceedsBayCeiling);
    expect(rep.refitMaxCr).toBe(FIXTURE.workshopTariff.expected.refitMaxCr);
    expect(rep.errorCount).toBe(FIXTURE.workshopTariff.expected.errorCount);
    expect(rep.estimates.find((e) => e.archetypeId === "line_tank")?.baseBillCr).toBe(
      FIXTURE.workshopTariff.expected.lineTankBaseBillCr,
    );
    expect(rep.estimates.find((e) => e.archetypeId === "biped_walker")?.baseBillCr).toBe(
      FIXTURE.workshopTariff.expected.bipedWalkerBaseBillCr,
    );
    expect(rep.estimates.find((e) => e.archetypeId === "dray_freighter")?.baseBillCr).toBe(
      FIXTURE.workshopTariff.expected.drayFreighterBaseBillCr,
    );
  });

  it("matches exact cab template version, class key, and duplicate checks", () => {
    const rep = auditCabTemplates(FIXTURE.cabTemplates.doc as JsonValue);
    expect(rep.templateCount).toBe(FIXTURE.cabTemplates.expected.templateCount);
    expect(rep.coveredUnitCount).toBe(FIXTURE.cabTemplates.expected.coveredUnitCount);
    expect(rep.errorCount).toBe(FIXTURE.cabTemplates.expected.errorCount);
    expect(rep.duplicateUnits).toEqual(FIXTURE.cabTemplates.expected.duplicateUnits);
    const errCodes = rep.findings
      .filter((f) => f.severity === "error")
      .map((f) => f.code)
      .sort();
    expect(errCodes).toEqual(FIXTURE.cabTemplates.expected.errorCodes);
  });

  it("matches exact governed hardware floor integration fee and look dynamic sRGB luminance span", () => {
    const hwGoods = FIXTURE.governedHardware.goods.map(toGoodEntry);
    const hwRep = analyzeGovernedHardware(FIXTURE.governedHardware.catalogueDef, hwGoods);
    expect(hwRep.warnings).toHaveLength(FIXTURE.governedHardware.expected.warningCount);
    expect(hwRep.tiers[0]!.integrationFeeCr).toBe(FIXTURE.governedHardware.expected.tier0IntegrationFeeCr);
    expect(hwRep.tiers[0]!.materialCostCr).toBe(FIXTURE.governedHardware.expected.tier0MaterialCostCr);
    expect(hwRep.tiers[0]!.grossMarginCr).toBe(FIXTURE.governedHardware.expected.tier0GrossMarginCr);
    expect(hwRep.tiers[2]!.monthlyCapValueCr).toBe(FIXTURE.governedHardware.expected.tier2MonthlyCapValueCr);

    const lookRep = auditLookSilhouette(FIXTURE.lookContrast.doc as JsonValue);
    expect(lookRep.errorCount).toBe(FIXTURE.lookContrast.expected.errorCount);
    expect(lookRep.luminanceSpan).toBe(FIXTURE.lookContrast.expected.luminanceSpan);
  });

  it("matches exact unit compare, weapon compare, station walk route time, and diff filter parity", () => {
    const uc = FIXTURE.unitCompare;
    const uRep = compareUnits(
      buildBenchmarkComparisonUnit(uc.leftPresetId),
      buildBenchmarkComparisonUnit(uc.rightPresetId),
      { rangeM: uc.rangeM, facet: uc.facet },
    );
    expect(uRep.verdict).toBe(uc.expected.verdict);
    expect(uRep.metrics.find((m) => m.key === "total_armor")?.delta).toBe(uc.expected.totalArmorDelta);
    expect(uRep.metrics.find((m) => m.key === "front_armor")?.delta).toBe(uc.expected.frontArmorDelta);
    expect(uRep.metrics.find((m) => m.key === "top_speed_kmh")?.delta).toBe(uc.expected.topSpeedDelta);
    expect(uRep.metrics.find((m) => m.key === "ttk_s")?.winner).toBe(uc.expected.ttkWinner);

    const wc = FIXTURE.weaponCompare;
    const wRep = compareWeaponDefs(
      wc.leftDef as JsonValue,
      wc.leftLabel,
      wc.compareTargetId,
      null,
      wc.targetWidthM,
    );
    expect(wRep.leftMaxRangeM).toBe(wc.expected.leftMaxRangeM);
    expect(wRep.rightMaxRangeM).toBe(wc.expected.rightMaxRangeM);
    expect(wRep.leftRpm).toBe(wc.expected.leftRpm);
    expect(wRep.rightRpm).toBe(wc.expected.rightRpm);
    expect(wRep.leftHeatPerMin).toBe(wc.expected.leftHeatPerMin);
    expect(wRep.rightHeatPerMin).toBe(wc.expected.rightHeatPerMin);
    expect(wRep.samples).toHaveLength(wc.expected.sampleCount);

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

    // Quest templates & auto-wire parity across live catalog stations/cast/goods
    const qCat = emptyCatalog();
    qCat.stations = [
      {
        pack_id: "neighborhood.stickney_yards",
        version: 4,
        latched_version: 4,
        rooms: [
          { id: "room.s01_dock", name: "Dock", zone: "hub", tags: [], details: ["dock manifest"] },
          { id: "room.s02_exchange", name: "Exchange", zone: "hub", tags: [], details: [] },
        ],
      },
    ];
    qCat.npcs = [
      {
        pack_id: "tacsim.cast.stickney_yards",
        entry_id: "npc.stickney_chief",
        name: "Chief",
        room_pack: "neighborhood.stickney_yards",
        room: "room.s01_dock",
        tier: "major",
        role: "station",
        interfaces: ["quest"],
        command_refs: ["+quest"],
        tags: [],
        quest_count: 1,
        code_bound: false,
        code_bindings: [],
        latched: false,
      },
    ];
    qCat.goods = [
      {
        id: "water",
        label: "Water",
        family: null,
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: {},
        reference_major: 20,
      },
    ];
    const qBase = {
      manifest: { id: "tacsim.quests.twin_pack", version: 1, requires: [] },
      entries: {},
    } as JsonValue;
    for (const tpl of FIXTURE.questTemplatesAndAutoWire.templates as Array<{
      id: string;
      checkpoints: number;
      estimatedMinutes: number;
      pacingScore: number;
    }>) {
      const created = createQuestFromTemplate(qBase, tpl.id, "tacsim.quests.twin_pack", qCat);
      const pacing = analyzeQuestPacing(created.model);
      const integrity = auditQuestPack([created.model], qCat, "tacsim.quests.twin_pack");
      expect(created.model.checkpoints, `tpl=${tpl.id}`).toHaveLength(tpl.checkpoints);
      expect(pacing.estimatedMinutes, `tpl=${tpl.id}`).toBe(tpl.estimatedMinutes);
      expect(pacing.pacingScore, `tpl=${tpl.id}`).toBe(tpl.pacingScore);
      expect(integrity.errorCount, `tpl=${tpl.id}`).toBe(0);
      expect(integrity.warningCount, `tpl=${tpl.id}`).toBe(0);
      expect(created.model.checkpoints[0]!.roomEntry, `tpl=${tpl.id}`).toBe("room.s01_dock");
    }

    // Corridor voyage sensitivity & quick trade leg upsert parity
    const cvs = FIXTURE.corridorVoyageSensitivity;
    const sensGoods: GoodCatalogEntry[] = [
      {
        id: "metals",
        label: "Metals",
        family: null,
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 1000 },
        reference_major: 100,
      },
      {
        id: "water",
        label: "Water",
        family: null,
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 1000 },
        reference_major: 30,
      },
    ];
    const sensRep = simulateCorridorVoyages(cvs.doc as JsonValue, sensGoods, "dray", {
      holdFillPct: cvs.holdFillPct,
      fuelCostMultiplier: cvs.fuelCostMultiplier,
    });
    expect(sensRep.bestLeg?.unitsLoaded).toBe(cvs.expected.unitsLoaded);
    expect(sensRep.bestLeg?.operatingCostCr).toBe(cvs.expected.operatingCostCr);
    expect(sensRep.bestLeg?.netProfitCr).toBe(cvs.expected.netProfitCr);
    expect(sensRep.bestLeg?.capitalRequiredCr).toBe(cvs.expected.capitalRequiredCr);
    expect(sensRep.bestLeg?.roiPct).toBe(cvs.expected.roiPct);
    expect(sensRep.bestLeg?.breakEvenFillPct).toBe(cvs.expected.breakEvenFillPct);

    const legRes = upsertCorridorTradeLeg(cvs.doc as JsonValue, {
      buyPortId: "ceres_port",
      sellPortId: "stickney_port",
      goodId: "water",
      askCr: 30,
      bidCr: 90,
      stockQty: 120,
      bidIntake: 75,
    });
    expect(legRes.applied).toBe(true);
    const afterRep = simulateCorridorVoyages(legRes.doc, sensGoods, "dray", {
      holdFillPct: cvs.holdFillPct,
      fuelCostMultiplier: cvs.fuelCostMultiplier,
    });
    expect(afterRep.legs).toHaveLength(cvs.expected.afterUpsertLegCount);
    expect(afterRep.profitableLegCount).toBe(cvs.expected.afterUpsertProfitableCount);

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

    // Station wing templates (all 8 wings including single port.dock guard & vertical_core multi-deck shaft)
    const baseStation = {
      manifest: hullManifest("twin_station"),
      entries: {
        neighborhood: hullNeighborhood("twin_station", "Twin Station"),
        "site.hub": hullSite("Twin Hub"),
        "structure.hub": {
          kind: "structure",
          def: { site: "site.hub", footprint: HULL, floors: [{ index: 0, name: "Main Deck", height_m: 4.5, z_offset_m: 0 }] },
        },
        "room.dock": {
          kind: "room",
          def: {
            name: "Main Dock",
            short_desc: "Dock",
            desc: "Dock",
            kind: "indoor",
            markers: ["port.dock"],
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[100, 100], [130, 120]] },
            details: {},
          },
        },
      },
    } as JsonValue;
    for (const w of FIXTURE.stationWingStamps.wings as Array<{
      kind: string;
      rooms: number;
      exits: number;
      hasManifold: boolean;
    }>) {
      const stamped = stampStationWingTemplate(
        baseStation,
        0,
        w.kind as Parameters<typeof stampStationWingTemplate>[2],
        "room.dock",
      );
      expect(stamped.createdRoomIds, `wing=${w.kind}`).toHaveLength(w.rooms);
      expect(stamped.createdExitCount, `wing=${w.kind}`).toBe(w.exits);
      expect(Boolean(stamped.createdManifoldId), `wing=${w.kind}`).toBe(w.hasManifold);
      const bp = extractStationBlueprint(
        JSON.parse(mendLift(JSON.stringify(stamped.doc))) as JsonValue,
      )!;
      const errors = validateStationBlueprint(bp).filter((i) => i.severity === "error");
      expect(errors, `wing=${w.kind} errors`).toHaveLength(0);
      expect(bp.rooms.filter((r) => r.markers.includes("port.dock")), `wing=${w.kind} dock count`).toHaveLength(1);
      if (w.kind === "vertical_core") {
        const stack = extractMultiDeckStack(bp);
        expect(stack.layers).toHaveLength(2);
        expect(stack.shafts).toHaveLength(1);
      }
    }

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

    // PR Readiness Gate, Unchanged File Detection, & Smart Metadata Parity (engine #25)
    const prFiles = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        baselineDoc: {
          manifest: { id: "tacsim.pack.line_tank", version: 4, requires: [] },
          entries: { "tacsim.unit.line_tank": { def: { note: "Old" } } },
        } as JsonValue,
        currentDoc: {
          manifest: { id: "tacsim.pack.line_tank", version: 4, requires: [] },
          entries: { "tacsim.unit.line_tank": { def: { note: "New prose" } } },
        } as JsonValue,
        checked: true,
        digest: "abcdef123456",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "tacsim.pack.noop",
        repoPath: "units/noop.json",
        baselineDoc: {
          manifest: { id: "tacsim.pack.noop", version: 1, requires: [] },
          entries: {},
        } as JsonValue,
        currentDoc: {
          manifest: { id: "tacsim.pack.noop", version: 1, requires: [] },
          entries: {},
        } as JsonValue,
        checked: true,
        digest: "111111111111",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "tacsim.cast.ceres_freeport",
        repoPath: "cast/ceres_freeport.json",
        baselineDoc: {
          manifest: { id: "tacsim.cast.ceres_freeport", version: 1, requires: [] },
          entries: { "npc.qureshi": { def: { room: "room.c05" } } },
        } as JsonValue,
        currentDoc: {
          manifest: { id: "tacsim.cast.ceres_freeport", version: 2, requires: [] },
          entries: { "npc.qureshi": { def: { room: "room.c09" } } },
        } as JsonValue,
        checked: true,
        digest: "222222222222",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: true,
      },
    ];
    const noPf = evaluatePrReadiness(prFiles, [], FIXTURE.prReadiness.codeBoundIds, null);
    expect(noPf.verdict).toBe(FIXTURE.prReadiness.expectedNoPreflight.verdict);
    expect(noPf.highestRisk).toBe(FIXTURE.prReadiness.expectedNoPreflight.highestRisk);
    expect(noPf.score).toBe(FIXTURE.prReadiness.expectedNoPreflight.score);
    expect(noPf.blockCount).toBe(FIXTURE.prReadiness.expectedNoPreflight.blockCount);
    expect(noPf.warnCount).toBe(FIXTURE.prReadiness.expectedNoPreflight.warnCount);
    expect(noPf.payloadFileCount).toBe(FIXTURE.prReadiness.expectedNoPreflight.payloadFileCount);
    expect(noPf.historicalSnapshotCount).toBe(FIXTURE.prReadiness.expectedNoPreflight.historicalSnapshotCount);
    expect(noPf.unchangedFileIds).toEqual(FIXTURE.prReadiness.expectedNoPreflight.unchangedFileIds);
    const meta = suggestPrMetadata(prFiles);
    expect(meta.title).toBe(FIXTURE.prReadiness.expectedNoPreflight.suggestedTitle);
    expect(meta.branchSlug).toBe(FIXTURE.prReadiness.expectedNoPreflight.suggestedBranchSlug);

    const cleanPf = {
      ok: true,
      base_branch: "main",
      base_sha: "abc1234",
      has_conflicts: false,
      has_errors: false,
      files: [],
      studio_branches: [],
    };
    const withPf = evaluatePrReadiness(prFiles, [], FIXTURE.prReadiness.codeBoundIds, cleanPf);
    expect(withPf.verdict).toBe(FIXTURE.prReadiness.expectedCleanPreflight.verdict);
    expect(withPf.score).toBe(FIXTURE.prReadiness.expectedCleanPreflight.score);
    expect(withPf.blockCount).toBe(FIXTURE.prReadiness.expectedCleanPreflight.blockCount);
    expect(withPf.warnCount).toBe(FIXTURE.prReadiness.expectedCleanPreflight.warnCount);

    const prunedProse = evaluatePrReadiness([prFiles[0]!], [], [], cleanPf);
    expect(prunedProse.verdict).toBe(FIXTURE.prReadiness.expectedPrunedCleanProse.verdict);
    expect(prunedProse.highestRisk).toBe(FIXTURE.prReadiness.expectedPrunedCleanProse.highestRisk);
    expect(prunedProse.score).toBe(FIXTURE.prReadiness.expectedPrunedCleanProse.score);
    expect(prunedProse.blockCount).toBe(FIXTURE.prReadiness.expectedPrunedCleanProse.blockCount);
    expect(prunedProse.warnCount).toBe(FIXTURE.prReadiness.expectedPrunedCleanProse.warnCount);

    // Batch Rebalance Macros: Passenger Fares & Port Org Capital Parity (engine #26)
    const batchFiles: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "tacsim.passengers.ceres",
        repoPath: "passengers/ceres.json",
        currentDoc: {
          entries: {
            "passenger.nadia": {
              kind: "passenger",
              def: { npc: "npc.nadia", origin: "ceres", destination: "stickney", opening_fare_minor: 30000, max_fare_minor: 50000, funding_minor: 50000 },
            },
            "passenger.edge": {
              kind: "passenger",
              def: { npc: "npc.edge", origin: "vesta", destination: "ceres", opening_fare_minor: 50, max_fare_minor: 50, funding_minor: 45 },
            },
          },
        },
      },
      {
        id: "tacsim.lane.ceres_phobos",
        repoPath: "lane/ceres_phobos.json",
        currentDoc: {
          entries: {
            ceres_port: {
              kind: "port",
              def: {
                venue: "ceres",
                location: "ceres_freeport",
                orgs: [
                  { id: "coop", name: "Belt Carriers", capital_major: 3100000, faction: "freeport" },
                  { id: "tycho_mutual", name: "Tycho Mutual", capital_major: 50000, faction: "concord" },
                ],
              },
            },
          },
        },
      },
    ];
    const nadiaPrev = previewBatchMacro(batchFiles, {
      kind: "scale_passenger_fares",
      deltaPct: FIXTURE.batchRebalance.passengerDeltaPct,
      filterText: FIXTURE.batchRebalance.passengerFilter,
    });
    expect(nadiaPrev.totalFieldsChanged).toBe(FIXTURE.batchRebalance.expectedNadia.fieldsChanged);
    const nadiaDef = (nadiaPrev.affectedFiles[0]!.nextDoc as { entries: Record<string, { def: Record<string, number> }> }).entries["passenger.nadia"]!.def;
    expect(nadiaDef.opening_fare_minor).toBe(FIXTURE.batchRebalance.expectedNadia.opening);
    expect(nadiaDef.max_fare_minor).toBe(FIXTURE.batchRebalance.expectedNadia.max);
    expect(nadiaDef.funding_minor).toBe(FIXTURE.batchRebalance.expectedNadia.funding);

    const edgePrev = previewBatchMacro(batchFiles, {
      kind: "scale_passenger_fares",
      deltaPct: FIXTURE.batchRebalance.edgeDeltaPct,
      filterText: FIXTURE.batchRebalance.edgeFilter,
    });
    expect(edgePrev.totalFieldsChanged).toBe(FIXTURE.batchRebalance.expectedEdge.fieldsChanged);
    const edgeDef = (edgePrev.affectedFiles[0]!.nextDoc as { entries: Record<string, { def: Record<string, number> }> }).entries["passenger.edge"]!.def;
    expect(edgeDef.opening_fare_minor).toBe(FIXTURE.batchRebalance.expectedEdge.opening);
    expect(edgeDef.max_fare_minor).toBe(FIXTURE.batchRebalance.expectedEdge.max);
    expect(edgeDef.funding_minor).toBe(FIXTURE.batchRebalance.expectedEdge.funding);

    const orgPrev = previewBatchMacro(batchFiles, {
      kind: "scale_port_org_capital",
      deltaPct: FIXTURE.batchRebalance.orgDeltaPct,
      filterText: FIXTURE.batchRebalance.orgFilter,
    });
    expect(orgPrev.totalFieldsChanged).toBe(FIXTURE.batchRebalance.expectedOrg.fieldsChanged);
    const orgs = (orgPrev.affectedFiles[0]!.nextDoc as { entries: { ceres_port: { def: { orgs: Array<{ capital_major: number }> } } } }).entries.ceres_port.def.orgs;
    expect(orgs[0]!.capital_major).toBe(FIXTURE.batchRebalance.expectedOrg.coopCapital);
    expect(orgs[1]!.capital_major).toBe(FIXTURE.batchRebalance.expectedOrg.tychoCapital);

    // Encounter Raider Wave Presets, Threat Budget, & 6v6 Proving Formations (engine #27)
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

    let provingDoc: JsonValue = {
      format: 1,
      ground: "tacsim.arena.proving_ground",
      chassis: { I: "tacsim.unit.line_tank", II: "tacsim.unit.line_tank", III: "tacsim.unit.heavy_mk1" },
      scenarios: [],
    };
    for (const f of FIXTURE.encounterPresetsAndBudget.provingFormations as Array<{
      id: ProvingFormationPresetId;
      mode: string;
      redCount: number;
      blueCount: number;
      engagementDistanceM: number;
    }>) {
      const added = addProvingScenarioFromPreset(provingDoc, f.id);
      provingDoc = added.doc;
      const rep = analyzeProvingScenarios(provingDoc);
      const sc = rep.scenarios[added.scenarioIndex]!;
      const audit = auditProvingScenarios(provingDoc, null);
      expect(sc.mode, `form=${f.id}`).toBe(f.mode);
      expect(sc.red.length, `form=${f.id}`).toBe(f.redCount);
      expect(sc.blue.length, `form=${f.id}`).toBe(f.blueCount);
      expect(sc.symmetryDelta, `form=${f.id}`).toBe(0);
      expect(sc.engagementDistanceM, `form=${f.id}`).toBe(f.engagementDistanceM);
      expect(audit.encounterScore, `form=${f.id} audit`).toBe(100);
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
    expect(outerAudit.bodyCount).toBe(expOuter.bodyCount);
    expect(outerAudit.errorCount).toBe(0);
    expect(outerAudit.warningCount).toBe(0);
    expect(outerAudit.healthScore).toBe(expOuter.healthScore);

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

    // Mind Combat Doctrine Templates & Envelope Posture Presets (engine #30)
    for (const t of FIXTURE.mindTemplatesAndEnvelopePostures.templates as Array<{
      kind: MindStarterKind;
      ops: number;
      recommendedClass: string;
      apis: number;
      memKeys: number;
      cardParams: number;
    }>) {
      const a = analyzeMindScript(buildMindStarterTemplate(t.kind));
      expect(a.hasThinkFn, `mind=${t.kind}`).toBe(true);
      expect(a.warnings, `mind=${t.kind} warnings`).toHaveLength(0);
      expect(a.unknownCalls, `mind=${t.kind} unknown`).toHaveLength(0);
      expect(a.forbiddenSymbols, `mind=${t.kind} forbidden`).toHaveLength(0);
      expect(a.estimatedOps, `mind=${t.kind} ops`).toBe(t.ops);
      expect(a.recommendedClass, `mind=${t.kind} cls`).toBe(t.recommendedClass);
      expect(a.apiCalls.length, `mind=${t.kind} apis`).toBe(t.apis);
      expect(a.memoryKeys.length, `mind=${t.kind} mem`).toBe(t.memKeys);
      expect(a.cardParams.length, `mind=${t.kind} card`).toBe(t.cardParams);
    }

    let envDoc: JsonValue = {
      declared_class: "II",
      mind_abi: "tacsim.mind.v2",
      schema: {
        sections: [
          {
            id: "combat",
            label: "Combat",
            station: "weapons",
            fields: [
              { id: "stand_off_m", label: "Stand-Off", widget: { kind: "slider", min: 200, max: 1000, step: 100, default: 600, unit: "m" } },
              { id: "doctrine_mode", label: "Mode", widget: { kind: "choice", choices: ["hold", "screen", "assault"], default: "screen" } },
              { id: "emcon_auto", label: "EMCON", widget: { kind: "toggle", default: true } },
            ],
          },
        ],
      },
      presets: {},
    };
    for (const p of ["aggressive", "balanced", "defensive"] as EnvelopePostureKind[]) {
      envDoc = generateEnvelopePosturePreset(envDoc, p).doc;
    }
    const envRep = analyzeMindEnvelope(envDoc);
    expect(envRep.score).toBe(100);
    expect(envRep.findings).toHaveLength(0);
    for (const p of ["aggressive", "balanced", "defensive"] as const) {
      expect(envRep.presets[p]).toEqual(FIXTURE.mindTemplatesAndEnvelopePostures.postures[p]);
    }

    // Storefront Vendor Archetype Presets & 30-Day Solvency Stress-Test (engine #31)
    const sfSec = FIXTURE.storefrontPresetsAndSolvency;
    let sfPort: Record<string, unknown> = {
      venue: "Pallas Outpost",
      area: "neighborhood.pallas_outpost",
      orgs: [],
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

    const balRes = autoBalanceAllRecipeWorkUnits(bnPack, indGoods, 120);
    expect(balRes.adjustedCount).toBe(indSec.expectedBottleneckHeal.adjustedCount);
    expect(balRes.nextMedianCrPerHour).toBe(indSec.expectedBottleneckHeal.nextMedianCrPerHour);
    const bnAfter = analyzeSupplyChainBottlenecks(balRes.doc);
    expect(bnAfter.bottleneckCount).toBe(indSec.expectedBottleneckHeal.afterBottleneckCount);
    expect(bnAfter.balancedChainScore).toBe(indSec.expectedBottleneckHeal.afterChainScore);
    expect(bnAfter.intermediates[0]?.coveragePct).toBe(indSec.expectedBottleneckHeal.afterMetalsCoveragePct);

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
    for (const pid of ewSec.presets as SensorEwPresetId[]) {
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
    expect(beforeFail.grade).toBe(relSec.starBefore.grade);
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
    expect(afterFail.grade).toBe(relSec.starHardened.grade);
    expect(afterFail.selectedScenario?.bandwidthRetentionPct).toBe(relSec.starHardened.ceresBandwidthRetentionPct);
    expect(hardenRelayRedundancy(hardened.def).addedPairs).toBe(0);

    const svcSeed: JsonValue = { policy: {}, retail: {}, billing: { tariff: {}, governments: [] } };
    for (const sp of relSec.servicePresets as Array<{
      id: string;
      burstBytesCap: number;
      windowCapacityUnits: number;
      utilizationPct: number;
      backlogUnits: number;
      congested: boolean;
      dailyRetailRevenueCr: number;
    }>) {
      const applied = applyRelayServicePreset(svcSeed, sp.id);
      const sla = auditRelayServiceSla(applied);
      expect(sla.findings, `svc=${sp.id} findings`).toHaveLength(0);
      expect(sla.slaScore).toBe(100);
      expect(sla.burstBytesCap).toBe(sp.burstBytesCap);
      const thr = estimateRelayDailyThroughput(applied, 100, 1024, 25);
      expect(thr.windowCapacityUnits).toBe(sp.windowCapacityUnits);
      expect(thr.utilizationPct).toBe(sp.utilizationPct);
      expect(thr.backlogUnits).toBe(sp.backlogUnits);
      expect(thr.congested).toBe(sp.congested);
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
    for (const cp of ghSec.conductPresets as Array<{
      id: string;
      escortCount: number;
      transitCount: number;
      seedCount: number;
      maximumS: number;
      conductScore: number;
    }>) {
      const applied = applyProvingConductPreset(conductSeed, cp.id);
      const rep = analyzeProvingConduct(applied);
      const aud = auditProvingConduct(applied, conductCatalog);
      expect(rep.warnings, `conduct=${cp.id} rep warnings`).toHaveLength(0);
      expect(aud.findings, `conduct=${cp.id} audit findings`).toHaveLength(0);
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

    const manifestSeed: JsonValue = { name: "picket.doctrine", mind_abi: "v1" };
    for (const mp of pmSec.manifestClassPresets as Array<{
      id: string;
      declaredClass: string;
      opsCeiling: number;
      functionCount: number;
      memoryKeyCount: number;
      profileCount: number;
    }>) {
      const applied = applyDoctrineManifestClassPreset(manifestSeed, mp.id);
      const rep = analyzeDoctrineManifest(applied);
      expect(rep.warnings, `manifest=${mp.id} warnings`).toHaveLength(0);
      expect(rep.declaredClass).toBe(mp.declaredClass);
      expect(rep.opsCeiling).toBe(mp.opsCeiling);
      expect(rep.functions).toHaveLength(mp.functionCount);
      expect(rep.memoryKeys).toHaveLength(mp.memoryKeyCount);
      expect(rep.profiles).toHaveLength(mp.profileCount);
    }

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
    expect(evBefore.safetyGrade).toBe(evSec.beforeEscape.safetyGrade);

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
    expect(evAfter.safetyGrade).toBe(evSec.afterEscape.safetyGrade);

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
    expect(composePrVerificationMarkdown(impBefore)).toContain("cargo test -p tacsim --test unit_catalog");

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

    // Corridor Multi-Hop Round-Trip & Triangular Trade Loop Optimizer + Backhaul Seeder (engine #48)
    const clSec = FIXTURE.corridorMultiHopTradeLoops;
    const loopGoods: Array<Pick<GoodCatalogEntry, "id" | "label" | "measures"> & { stowage: string }> = [
      { id: "metals", label: "Metals", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "electronics", label: "Electronics", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "fuel_cells", label: "Fuel Cells", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "machinery", label: "Machinery", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "polymers", label: "Polymers", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "industrial_parts", label: "Industrial Parts", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
    ];
    const loopCorridorDoc: JsonValue = {
      manifest: { id: "tacsim.lane.loop_test", version: 1 },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            venue: "Ceres Freeport",
            location: "ceres",
            vendors: [
              {
                asks: [
                  { good: "metals", price_major: 200 },
                  { good: "fuel_cells", price_major: 100 },
                  { good: "polymers", price_major: 120 },
                ],
                stock: [
                  { good: "metals", qty: 200 },
                  { good: "fuel_cells", qty: 200 },
                  { good: "polymers", qty: 200 },
                ],
                bids: [{ good: "electronics", price_major: 400, intake: 200 }],
              },
            ],
          },
        },
        mars_port: {
          kind: "port",
          def: {
            venue: "Mars Orbital",
            location: "mars",
            vendors: [
              {
                asks: [{ good: "electronics", price_major: 300 }],
                stock: [{ good: "electronics", qty: 200 }],
                bids: [
                  { good: "metals", price_major: 280, intake: 200 },
                  { good: "machinery", price_major: 310, intake: 200 },
                ],
              },
            ],
          },
        },
        stickney_port: {
          kind: "port",
          def: {
            venue: "Stickney Yards",
            location: "stickney",
            vendors: [
              {
                asks: [{ good: "machinery", price_major: 220 }],
                stock: [{ good: "machinery", qty: 200 }],
                bids: [{ good: "fuel_cells", price_major: 170, intake: 200 }],
              },
            ],
          },
        },
        vesta_port: {
          kind: "port",
          def: {
            venue: "Vesta Depot",
            location: "vesta",
            vendors: [
              {
                asks: [],
                stock: [],
                bids: [{ good: "polymers", price_major: 200, intake: 200 }],
              },
            ],
          },
        },
        "route.cm": { kind: "route", def: { from: "ceres", to: "mars", duration_days: 4, hazard: 2 } },
        "route.mc": { kind: "route", def: { from: "mars", to: "ceres", duration_days: 4, hazard: 2 } },
        "route.cs": { kind: "route", def: { from: "ceres", to: "stickney", duration_days: 4, hazard: 2 } },
        "route.sc": { kind: "route", def: { from: "stickney", to: "ceres", duration_days: 4, hazard: 2 } },
        "route.sm": { kind: "route", def: { from: "stickney", to: "mars", duration_days: 4, hazard: 2 } },
        "route.ms": { kind: "route", def: { from: "mars", to: "stickney", duration_days: 4, hazard: 2 } },
        "route.cv": { kind: "route", def: { from: "ceres", to: "vesta", duration_days: 4, hazard: 2 } },
        "route.vc": { kind: "route", def: { from: "vesta", to: "ceres", duration_days: 4, hazard: 2 } },
      },
    };
    const vBefore = simulateCorridorVoyages(loopCorridorDoc, loopGoods, "dray");
    const lBefore = planCorridorTradeLoops(vBefore);
    expect(lBefore.roundTripCount).toBe(clSec.beforeSeed.roundTripCount);
    expect(lBefore.triangularLoopCount).toBe(clSec.beforeSeed.triangularLoopCount);
    expect(lBefore.deadheadRoutes).toHaveLength(clSec.beforeSeed.deadheadCount);
    expect(lBefore.twoWayBalanceScore).toBe(clSec.beforeSeed.twoWayBalanceScore);
    expect(lBefore.bestLoop?.kind).toBe(clSec.beforeSeed.bestLoopKind);
    expect(lBefore.bestLoop?.portIds).toEqual(clSec.beforeSeed.bestLoopPorts);
    expect(lBefore.bestLoop?.totalDays).toBe(clSec.beforeSeed.bestLoopTotalDays);
    expect(lBefore.bestLoop?.totalNetProfitCr).toBe(clSec.beforeSeed.bestLoopTotalNetCr);
    expect(lBefore.bestLoop?.loopNetPerDayCr).toBe(clSec.beforeSeed.bestLoopNetPerDayCr);
    expect(lBefore.bestLoop?.riskAdjustedPerDayCr).toBe(clSec.beforeSeed.bestLoopRiskAdjPerDayCr);
    expect(lBefore.bestLoop?.peakCapitalRequiredCr).toBe(clSec.beforeSeed.bestLoopPeakCapitalCr);
    const tri = lBefore.loops.find((l) => l.kind === "triangular");
    expect(tri?.totalDays).toBe(clSec.beforeSeed.triangularTotalDays);
    expect(tri?.totalNetProfitCr).toBe(clSec.beforeSeed.triangularTotalNetCr);
    expect(tri?.loopNetPerDayCr).toBe(clSec.beforeSeed.triangularNetPerDayCr);
    expect(tri?.riskAdjustedPerDayCr).toBe(clSec.beforeSeed.triangularRiskAdjPerDayCr);
    expect(lBefore.deadheadRoutes[0]?.leg.buyPortId).toBe(clSec.beforeSeed.deadheadBuyPort);
    expect(lBefore.deadheadRoutes[0]?.leg.sellPortId).toBe(clSec.beforeSeed.deadheadSellPort);
    expect(lBefore.deadheadRoutes[0]?.deadheadRoundTripNetCr).toBe(clSec.beforeSeed.deadheadRoundTripNetCr);
    expect(lBefore.deadheadRoutes[0]?.deadheadNetPerDayCr).toBe(clSec.beforeSeed.deadheadNetPerDayCr);

    const seeded = seedBackhaulReturnLeg(loopCorridorDoc, lBefore.deadheadRoutes[0]!, "industrial_parts", 180, 35);
    expect(seeded.applied).toBe(true);
    const lAfter = planCorridorTradeLoops(simulateCorridorVoyages(seeded.doc, loopGoods, "dray"));
    expect(lAfter.roundTripCount).toBe(clSec.afterSeed.roundTripCount);
    expect(lAfter.triangularLoopCount).toBe(clSec.afterSeed.triangularLoopCount);
    expect(lAfter.deadheadRoutes).toHaveLength(clSec.afterSeed.deadheadCount);
    expect(lAfter.twoWayBalanceScore).toBe(clSec.afterSeed.twoWayBalanceScore);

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
    expect(afBefore.fairnessGrade).toBe(afSec.beforeBalance.fairnessGrade);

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
    expect(afAfter.fairnessGrade).toBe(afSec.afterBalance.fairnessGrade);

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
    expect(armBefore.balanceGrade).toBe(ftSec.beforeNormalize.armourGrade);
    expect(haulBefore.balanceGrade).toBe(ftSec.beforeNormalize.haulerGrade);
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
    expect(armAfter.balanceGrade).toBe(ftSec.afterNormalize.armourGrade);
    expect(ftAfter.fleetBalanceScore).toBe(ftSec.afterNormalize.fleetBalanceScore);

    // Station Theme Prose 1-Click Auto-Sanitizer & Cliche Replacer (engine #55)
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

    const psRes = autoSanitizeStationProse(dirtyProseDoc);
    expect(psRes.roomsTouched).toBe(psSec.roomsTouched);
    expect(psRes.termsReplaced).toBe(psSec.termsReplaced);
    expect(psRes.stubsFilled).toBe(psSec.stubsFilled);
    expect(psRes.shortExpanded).toBe(psSec.shortExpanded);
    expect(psRes.truncatedCount).toBe(psSec.truncatedCount);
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

    const sbFix = rebalanceUnderwaterRecipes(sbDoc, sbGoods, 25);
    expect(sbFix.fixedRecipeIds).toEqual(sbSec.afterFix.fixedRecipeIds);
    const sbGraphAfter = buildSupplyChainGraph(sbFix.doc, sbGoods);
    expect(sbGraphAfter.underwaterRecipeIds).toHaveLength(sbSec.afterFix.underwaterCount);
    const fixedAlloyOut = (
      sbFix.doc as { entries: { "rec.alloy": { def: { outputs: Array<{ units: number }> } } } }
    ).entries["rec.alloy"].def.outputs[0]!.units;
    expect(fixedAlloyOut).toBe(sbSec.afterFix.alloyOutUnitsAfter);
    const sbBomAfter = expandSupplyChainBom(sbGraphAfter, "fittings", 1);
    expect(sbBomAfter.rawFeedstock[0]?.units).toBe(sbSec.afterFix.rawOreUnits);
    expect(sbBomAfter.totalRawCostCr).toBe(sbSec.afterFix.totalRawCostCr);
    expect(sbBomAfter.endToEndMarginCr).toBe(sbSec.afterFix.endToEndMarginCr);
    expect(sbBomAfter.endToEndMarginPct).toBe(sbSec.afterFix.endToEndMarginPct);
    expect(sbBomAfter.totalChainWorkUnits).toBe(sbSec.afterFix.totalChainWorkUnits);
    expect(sbBomAfter.endToEndCrPerHour).toBe(sbSec.afterFix.endToEndCrPerHour);

    // Frontier Raider Campaign Escalation Curve & Director Pacing Tuner (engine #58)
    const rcSec = FIXTURE.raiderCampaignEscalationAndTuner;
    const rcDoc: JsonValue = {
      schema: 5,
      raiders: [
        {
          id: "raider_heavy",
          label: "Bastion Spearhead",
          leader: "Vex Korin",
          organization: "Red Bastion Reavers",
          resolve_permille: 800,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Bastion Barge", cell: [32, 0], heading_mdeg: 90000, ramp: [35, 0] },
          units: [
            { unit: "tacsim.unit.heavy_mk1", name: "Bastion One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.heavy_mk1", name: "Bastion Two", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Escort One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Escort Two", heading_mdeg: 90000 },
          ],
          director: { presence_flights: 2, ore_kg: 1000, cooldown_ic_s: 1800, threat: 2 },
        },
        {
          id: "raider_scout",
          label: "Outrider Probe",
          leader: "Dario Kest",
          organization: "Belt Outriders",
          resolve_permille: 400,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Outrider Skiff", cell: [24, 0], heading_mdeg: 90000, ramp: [27, 0] },
          units: [
            { unit: "tacsim.unit.line_tank", name: "Scout One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Scout Two", heading_mdeg: 90000 },
          ],
          director: { presence_flights: 1, ore_kg: 500, cooldown_ic_s: 28800, threat: 2 },
        },
        {
          id: "raider_mid",
          label: "Picket Lance",
          leader: "Sora Lind",
          organization: "Iron Picket Guild",
          resolve_permille: 500,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Picket Barge", cell: [28, 4], heading_mdeg: 90000, ramp: [31, 4] },
          units: [
            { unit: "tacsim.unit.line_tank", name: "Picket One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Picket Two", heading_mdeg: 90000 },
            { unit: "tacsim.unit.heavy_mk1", name: "Picket Hammer", heading_mdeg: 90000 },
          ],
          director: { presence_flights: 2, ore_kg: 1000, cooldown_ic_s: 36000, threat: 3 },
        },
      ],
    };
    const rcBefore = analyzeRaiderCampaignCurve(rcDoc, null);
    expect(rcBefore.waveCount).toBe(rcSec.beforeTune.waveCount);
    expect(rcBefore.minBudgetScore).toBe(rcSec.beforeTune.minBudgetScore);
    expect(rcBefore.maxBudgetScore).toBe(rcSec.beforeTune.maxBudgetScore);
    expect(rcBefore.maxStepRatio).toBe(rcSec.beforeTune.maxStepRatio);
    expect(rcBefore.invertedGateCount).toBe(rcSec.beforeTune.invertedGateCount);
    expect(rcBefore.spikeCount).toBe(rcSec.beforeTune.spikeCount);
    expect(rcBefore.cooldownWarningCount).toBe(rcSec.beforeTune.cooldownWarningCount);
    expect(rcBefore.duplicateGateCount).toBe(rcSec.beforeTune.duplicateGateCount);
    expect(rcBefore.campaignCurveScore).toBe(rcSec.beforeTune.campaignCurveScore);
    expect(rcBefore.curveGrade).toBe(rcSec.beforeTune.curveGrade);
    expect(rcBefore.orderedWaves.map((w) => w.id)).toEqual(rcSec.beforeTune.orderedWaveIds);
    expect(rcBefore.findings.map((f) => f.code)).toEqual(rcSec.beforeTune.findingCodes);

    const rcTuned = autoTuneRaiderEscalation(rcDoc, null);
    expect(rcTuned.tunedPartyCount).toBe(rcSec.afterTune.tunedPartyCount);
    expect(autoTuneRaiderEscalation(rcTuned.doc, null).tunedPartyCount).toBe(
      rcSec.afterTune.secondTuneCount,
    );
    const rcAfter = analyzeRaiderCampaignCurve(rcTuned.doc, null);
    expect(rcAfter.maxStepRatio).toBe(rcSec.afterTune.maxStepRatio);
    expect(rcAfter.invertedGateCount).toBe(rcSec.afterTune.invertedGateCount);
    expect(rcAfter.spikeCount).toBe(rcSec.afterTune.spikeCount);
    expect(rcAfter.cooldownWarningCount).toBe(rcSec.afterTune.cooldownWarningCount);
    expect(rcAfter.duplicateGateCount).toBe(rcSec.afterTune.duplicateGateCount);
    expect(rcAfter.campaignCurveScore).toBe(rcSec.afterTune.campaignCurveScore);
    expect(rcAfter.curveGrade).toBe(rcSec.afterTune.curveGrade);
    expect(rcAfter.orderedWaves.map((w) => w.id)).toEqual(rcSec.afterTune.orderedWaveIds);
    const gateOf = (id: string) => {
      const w = rcAfter.orderedWaves.find((x) => x.id === id)!;
      return [w.presenceFlights, w.oreKg, w.cooldownIcS, w.directorThreat];
    };
    expect(gateOf("raider_scout")).toEqual(rcSec.afterTune.scoutGate);
    expect(gateOf("raider_mid")).toEqual(rcSec.afterTune.midGate);
    expect(gateOf("raider_heavy")).toEqual(rcSec.afterTune.heavyGate);
    expect(auditRaidersEncounter(rcTuned.doc, null).findings).toHaveLength(0);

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
    expect(ccBefore.readinessGrade).toBe(ccSec.beforeSeed.readinessGrade);

    const ccSeeded = seedMissingCharterCoverage(ccDoc);
    expect(ccSeeded.seededCrewDuties).toEqual(ccSec.afterSeed.seededCrewDuties);
    expect(ccSeeded.seededReturnRoutes).toEqual(ccSec.afterSeed.seededReturnRoutes);
    expect(ccSeeded.totalSeeded).toBe(ccSec.afterSeed.totalSeeded);
    expect(seedMissingCharterCoverage(ccSeeded.doc).totalSeeded).toBe(ccSec.afterSeed.secondSeedTotal);

    const ccAfter = analyzeCharterCoverageAndYield(ccSeeded.doc);
    expect(ccAfter.crewCount).toBe(ccSec.afterSeed.crewCount);
    expect(ccAfter.passengerCount).toBe(ccSec.afterSeed.passengerCount);
    expect(ccAfter.coveredDutyCount).toBe(ccSec.afterSeed.coveredDutyCount);
    expect(ccAfter.dutyCoveragePct).toBe(ccSec.afterSeed.dutyCoveragePct);
    expect(ccAfter.distinctDirectedRouteCount).toBe(ccSec.afterSeed.distinctDirectedRouteCount);
    expect(ccAfter.returnCoveragePct).toBe(ccSec.afterSeed.returnCoveragePct);
    expect(ccAfter.totalOpeningFarePoolCr).toBe(ccSec.afterSeed.totalOpeningFarePoolCr);
    expect(ccAfter.totalMaxFarePoolCr).toBe(ccSec.afterSeed.totalMaxFarePoolCr);
    expect(ccAfter.totalFundingPoolCr).toBe(ccSec.afterSeed.totalFundingPoolCr);
    expect(ccAfter.avgOpeningFareCr).toBe(ccSec.afterSeed.avgOpeningFareCr);
    expect(ccAfter.avgMaxFareCr).toBe(ccSec.afterSeed.avgMaxFareCr);
    expect(ccAfter.avgHeadroomPct).toBe(ccSec.afterSeed.avgHeadroomPct);
    expect(ccAfter.charterReadinessScore).toBe(ccSec.afterSeed.charterReadinessScore);
    expect(ccAfter.readinessGrade).toBe(ccSec.afterSeed.readinessGrade);
    expect(auditCharterContracts(ccSeeded.doc).findings).toHaveLength(0);

    // Unit Matchup Matrix & Fleet Round-Robin Tournament Simulator (Milestone Engine #60)
    const umSec = FIXTURE.unitMatchupMatrixAndFleetTournament;
    const umLt = buildBenchmarkOpponentModel("line_tank");
    const umHv = buildBenchmarkOpponentModel("heavy_mk1");
    const umSc = buildBenchmarkOpponentModel("scout_mk1");
    const umBp = buildBenchmarkOpponentModel("biped_mk1");
    const umDray = buildBenchmarkOpponentModel("dray");

    const ltBench = evaluateUnitAgainstBenchmarks(umLt, { rangeM: 1000, targetFacet: "front" });
    expect(ltBench.winCount).toBe(umSec.lineTankBenchmark.winCount);
    expect(ltBench.drawCount).toBe(umSec.lineTankBenchmark.drawCount);
    expect(ltBench.lossCount).toBe(umSec.lineTankBenchmark.lossCount);
    expect(ltBench.winRatePct).toBe(umSec.lineTankBenchmark.winRatePct);
    expect(ltBench.avgAttackerTtkS).toBe(umSec.lineTankBenchmark.avgAttackerTtkS);
    expect(ltBench.fastestKillTargetId).toBe(umSec.lineTankBenchmark.fastestKillTargetId);
    expect(ltBench.toughestMatchupTargetId).toBe(umSec.lineTankBenchmark.toughestMatchupTargetId);
    expect(ltBench.metaVerdict).toBe(umSec.lineTankBenchmark.metaVerdict);
    expect(ltBench.rows.find((r) => r.opponentId === "biped_mk1")?.outcome).toBe(umSec.lineTankBenchmark.bipedOutcome);
    expect(ltBench.rows.find((r) => r.opponentId === "biped_mk1")?.ttkDeltaS).toBe(umSec.lineTankBenchmark.bipedDeltaS);
    expect(ltBench.rows.find((r) => r.opponentId === "heavy_mk1")?.outcome).toBe(umSec.lineTankBenchmark.heavyOutcome);
    expect(ltBench.rows.find((r) => r.opponentId === "heavy_mk1")?.ttkDeltaS).toBe(umSec.lineTankBenchmark.heavyDeltaS);
    expect(ltBench.rows.find((r) => r.opponentId === "corvette")?.outcome).toBe(umSec.lineTankBenchmark.corvetteOutcome);
    expect(ltBench.rows.find((r) => r.opponentId === "corvette")?.ttkDeltaS).toBe(umSec.lineTankBenchmark.corvetteDeltaS);

    const hvBench = evaluateUnitAgainstBenchmarks(umHv, { rangeM: 1000, targetFacet: "front" });
    expect(hvBench.winCount).toBe(umSec.heavyBenchmark.winCount);
    expect(hvBench.drawCount).toBe(umSec.heavyBenchmark.drawCount);
    expect(hvBench.lossCount).toBe(umSec.heavyBenchmark.lossCount);
    expect(hvBench.winRatePct).toBe(umSec.heavyBenchmark.winRatePct);
    expect(hvBench.avgAttackerTtkS).toBe(umSec.heavyBenchmark.avgAttackerTtkS);
    expect(hvBench.fastestKillTargetId).toBe(umSec.heavyBenchmark.fastestKillTargetId);
    expect(hvBench.toughestMatchupTargetId).toBe(umSec.heavyBenchmark.toughestMatchupTargetId);
    expect(hvBench.metaVerdict).toBe(umSec.heavyBenchmark.metaVerdict);

    const drayBench = evaluateUnitAgainstBenchmarks(umDray, { rangeM: 1000, targetFacet: "front" });
    expect(drayBench.winCount).toBe(umSec.drayBenchmark.winCount);
    expect(drayBench.drawCount).toBe(umSec.drayBenchmark.drawCount);
    expect(drayBench.lossCount).toBe(umSec.drayBenchmark.lossCount);
    expect(drayBench.winRatePct).toBe(umSec.drayBenchmark.winRatePct);
    expect(drayBench.avgAttackerTtkS).toBeNull();
    expect(drayBench.fastestKillTargetId).toBe(umSec.drayBenchmark.fastestKillTargetId);
    expect(drayBench.toughestMatchupTargetId).toBe(umSec.drayBenchmark.toughestMatchupTargetId);
    expect(drayBench.metaVerdict).toBe(umSec.drayBenchmark.metaVerdict);

    const rr = runFleetRoundRobinTournament([umLt, umHv, umSc, umBp], { rangeM: 1000, targetFacet: "front" });
    expect(rr.combatantCount).toBe(umSec.groundTournament.combatantCount);
    expect(rr.matchCount).toBe(umSec.groundTournament.matchCount);
    expect(rr.standings.map((s) => s.unitId)).toEqual(umSec.groundTournament.orderedUnitIds);
    expect(rr.standings.map((s) => s.winRatePct)).toEqual(umSec.groundTournament.winRates);
    expect(rr.standings.map((s) => s.avgOutgoingTtkS)).toEqual(umSec.groundTournament.avgOutgoingTtks);
    expect(rr.standings.map((s) => s.avgTtkDeltaS)).toEqual(umSec.groundTournament.avgTtkDeltas);
    expect(rr.overtunedIds).toEqual(umSec.groundTournament.overtunedIds);
    expect(rr.underpoweredIds).toEqual(umSec.groundTournament.underpoweredIds);
    expect(rr.winRateSpreadPct).toBe(umSec.groundTournament.winRateSpreadPct);
    expect(rr.metaBalanceScore).toBe(umSec.groundTournament.metaBalanceScore);
    expect(rr.metaGrade).toBe(umSec.groundTournament.metaGrade);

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
    expect(mbDrillB.efficiencyGrade).toBe(mbSec.drillBefore.efficiencyGrade);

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
    expect(mbDrillA.efficiencyGrade).toBe(mbSec.drillAfter.efficiencyGrade);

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
    expect(mbBatB.efficiencyGrade).toBe(mbSec.batteryBefore.efficiencyGrade);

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
    expect(mbBatA.efficiencyGrade).toBe(mbSec.batteryAfter.efficiencyGrade);

    // 1-Click Port Solvency & Stockout Auto-Stabilizer (engine #62)
    {
      const stabSec = FIXTURE.portSolvencyStabilizer;
      let stabPort: Record<string, unknown> = {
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
      stabPort = stampStorefrontVendorPreset(stabPort, "water_chandlery", "thin_hub").nextDef;
      const stabBefore = simulatePortSolvencyStress(stabPort, [], 30, 100);
      expect(stabBefore.solvencyHealthScore).toBe(stabSec.beforeScore);
      expect(stabBefore.vendors[0]?.minCashCr).toBe(stabSec.thinMinCashBefore);

      const stabRes = stabilizePortSolvency(stabPort, [], 30, 100, 20);
      expect(stabRes.vendorsStabilized).toBe(stabSec.vendorsStabilized);
      expect(stabRes.restockBidsAdded).toBe(stabSec.restockBidsAdded);
      expect(stabRes.capitalTopUpsApplied).toBe(stabSec.capitalTopUpsApplied);
      expect(stabRes.totalCapitalInjectedCr).toBe(stabSec.totalCapitalInjectedCr);
      expect(stabRes.afterScore).toBe(stabSec.afterScore);

      const stabAfter = simulatePortSolvencyStress(stabRes.nextDef, [], 30, 100);
      expect(stabAfter.healthyVendorCount).toBe(stabSec.afterHealthy);
      expect(stabAfter.totalNetDailyCashflowCr).toBe(stabSec.afterNetDailyCashflowCr);
      expect(stabAfter.totalProjectedEndingCapitalCr).toBe(stabSec.afterEndingCapitalCr);
      expect(stabAfter.vendors[0]?.projectedEndingCapitalCr).toBe(stabSec.thinEndingAfter);
      expect(stabAfter.vendors[1]?.projectedEndingCapitalCr).toBe(stabSec.chandleryEndingAfter);
      expect(analyzePortStorefrontEconomics(stabRes.nextDef, []).samePortArbitrageGoods).toHaveLength(0);
      expect(stabilizePortSolvency(stabRes.nextDef, [], 30, 100, 20).vendorsStabilized).toBe(
        stabSec.secondRunVendorsStabilized,
      );
    }

    // Rhai Mind Script Call-Graph Reachability, Memory Hygiene & Dead-Function Pruner (engine #63)
    {
      const cgSec = FIXTURE.mindScriptCallGraphAndPruner;
      const cgDirty = [
        "fn helper_live(v) {",
        "    return best_hostile(v);",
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
      expect(cgBefore.qualityGrade).toBe(cgSec.beforePrune.qualityGrade);

      const cgPruned = pruneDeadMindFunctions(cgDirty);
      expect(cgPruned.prunedFunctions).toEqual(cgSec.afterPrune.prunedFunctions);
      expect(cgPruned.bytesSaved).toBe(cgSec.afterPrune.bytesSaved);
      expect(pruneDeadMindFunctions(cgPruned.source).prunedFunctions).toHaveLength(
        cgSec.afterPrune.secondPruneCount,
      );
      const cgAfter = auditMindCallGraph(cgPruned.source);
      expect(cgAfter.deadFunctions).toHaveLength(0);
      expect(cgAfter.qualityScore).toBe(cgSec.afterPrune.qualityScore);
      expect(cgAfter.qualityGrade).toBe(cgSec.afterPrune.qualityGrade);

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
      expect(srBefore.resilienceGrade).toBe(srSec.beforeBypass.resilienceGrade);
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
      expect(srAfter1.resilienceGrade).toBe(srSec.afterFirstBypass.resilienceGrade);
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
      expect(srAfter2.resilienceGrade).toBe(srSec.afterSecondBypass.resilienceGrade);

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
      expect(srRing.resilienceGrade).toBe(srSec.dualEgressRing.resilienceGrade);
      expect(srRing.recommendedBypass).toBeNull();
    }

    // Ground Weapon Thermal Duty-Cycle, Multi-Range Effective Hit-Throughput & Auto-Tuner (engine #65)
    {
      const wtSec = FIXTURE.groundWeaponThermalEnvelopeAndAutoTuner;
      const laserPack: JsonValue = {
        manifest: { id: "tacsim.pack.laser_golden", version: 1 },
        entries: {
          "tacsim.weapon.laser_exp": {
            kind: "weapon",
            def: {
              label: "Experimental Pulse Laser",
              delivery: "beam",
              cycle_ms: 5000,
              burst_rounds: 1,
              muzzle_speed_cms: 0,
              heat_per_shot: 20,
              ammunition: "tacsim.ammunition.laser_charge",
              bands: [
                { max_range_cm: 120000, dispersion_mrad: 2 },
                { max_range_cm: 240000, dispersion_mrad: 4 },
              ],
            },
          },
        },
      };
      const lDef = (laserPack as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.laser_exp"]!.def;
      const lBefore = analyzeWeaponThermalEnvelope(lDef, 3.5);
      expect(lBefore.theoreticalPullsPerMin).toBe(wtSec.laserBefore.theoreticalPullsPerMin);
      expect(lBefore.sustainedPullsPerMin).toBe(wtSec.laserBefore.sustainedPullsPerMin);
      expect(lBefore.sustainedRoundsPerMin).toBe(wtSec.laserBefore.sustainedRoundsPerMin);
      expect(lBefore.thermalDutyCyclePct).toBe(wtSec.laserBefore.thermalDutyCyclePct);
      expect(lBefore.overheatLockoutsPerMin).toBe(wtSec.laserBefore.overheatLockoutsPerMin);
      expect(lBefore.peakHeat).toBe(wtSec.laserBefore.peakHeat);
      expect(lBefore.thermalStatus).toBe(wtSec.laserBefore.thermalStatus);
      expect(lBefore.optimalRangeM).toBe(wtSec.laserBefore.optimalRangeM);
      expect(lBefore.compositeEffectiveHitsPerMin).toBe(wtSec.laserBefore.compositeEffectiveHitsPerMin);
      expect(lBefore.closestBenchmarkId).toBe(wtSec.laserBefore.closestBenchmarkId);
      expect(lBefore.throughputRatioVsPeerPct).toBe(wtSec.laserBefore.throughputRatioVsPeerPct);
      expect(lBefore.balanceScore).toBe(wtSec.laserBefore.balanceScore);
      expect(lBefore.balanceGrade).toBe(wtSec.laserBefore.balanceGrade);

      const lHeatRes = autoTuneWeaponThermalEnvelope(laserPack, "tacsim.weapon.laser_exp", "preserve_cadence");
      expect(lHeatRes.tuned).toBe(true);
      expect(lHeatRes.nextHeatPerShot).toBe(wtSec.laserAfterHeatTune.nextHeatPerShot);
      expect(lHeatRes.nextCycleMs).toBe(wtSec.laserAfterHeatTune.nextCycleMs);
      const lHeatDef = (lHeatRes.doc as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.laser_exp"]!.def;
      const lHeatEnv = analyzeWeaponThermalEnvelope(lHeatDef, 3.5);
      expect(lHeatEnv.sustainedPullsPerMin).toBe(wtSec.laserAfterHeatTune.sustainedPullsPerMin);
      expect(lHeatEnv.thermalDutyCyclePct).toBe(wtSec.laserAfterHeatTune.thermalDutyCyclePct);
      expect(lHeatEnv.overheatLockoutsPerMin).toBe(wtSec.laserAfterHeatTune.overheatLockoutsPerMin);
      expect(lHeatEnv.peakHeat).toBe(wtSec.laserAfterHeatTune.peakHeat);
      expect(lHeatEnv.compositeEffectiveHitsPerMin).toBe(wtSec.laserAfterHeatTune.compositeEffectiveHitsPerMin);
      expect(lHeatEnv.throughputRatioVsPeerPct).toBe(wtSec.laserAfterHeatTune.throughputRatioVsPeerPct);
      expect(lHeatEnv.balanceScore).toBe(wtSec.laserAfterHeatTune.balanceScore);
      expect(lHeatEnv.balanceGrade).toBe(wtSec.laserAfterHeatTune.balanceGrade);
      expect(autoTuneWeaponThermalEnvelope(lHeatRes.doc, "tacsim.weapon.laser_exp", "preserve_cadence").tuned).toBe(false);

      const lCycRes = autoTuneWeaponThermalEnvelope(laserPack, "tacsim.weapon.laser_exp", "preserve_heat_per_shot");
      expect(lCycRes.tuned).toBe(true);
      expect(lCycRes.nextHeatPerShot).toBe(wtSec.laserAfterCycleTune.nextHeatPerShot);
      expect(lCycRes.nextCycleMs).toBe(wtSec.laserAfterCycleTune.nextCycleMs);
      const lCycDef = (lCycRes.doc as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.laser_exp"]!.def;
      const lCycEnv = analyzeWeaponThermalEnvelope(lCycDef, 3.5);
      expect(lCycEnv.sustainedPullsPerMin).toBe(wtSec.laserAfterCycleTune.sustainedPullsPerMin);
      expect(lCycEnv.thermalDutyCyclePct).toBe(wtSec.laserAfterCycleTune.thermalDutyCyclePct);
      expect(lCycEnv.overheatLockoutsPerMin).toBe(wtSec.laserAfterCycleTune.overheatLockoutsPerMin);
      expect(lCycEnv.peakHeat).toBe(wtSec.laserAfterCycleTune.peakHeat);
      expect(lCycEnv.compositeEffectiveHitsPerMin).toBe(wtSec.laserAfterCycleTune.compositeEffectiveHitsPerMin);
      expect(lCycEnv.throughputRatioVsPeerPct).toBe(wtSec.laserAfterCycleTune.throughputRatioVsPeerPct);
      expect(lCycEnv.balanceScore).toBe(wtSec.laserAfterCycleTune.balanceScore);
      expect(lCycEnv.balanceGrade).toBe(wtSec.laserAfterCycleTune.balanceGrade);

      const lockPack: JsonValue = {
        manifest: { id: "tacsim.pack.hot_ac_golden", version: 1 },
        entries: {
          "tacsim.weapon.hot_ac": {
            kind: "weapon",
            def: {
              label: "Overheated Autocannon",
              delivery: "direct",
              cycle_ms: 4000,
              burst_rounds: 4,
              muzzle_speed_cms: 110000,
              heat_per_shot: 18,
              ammunition: "tacsim.ammunition.ap_30",
              bands: [
                { max_range_cm: 80000, dispersion_mrad: 5 },
                { max_range_cm: 150000, dispersion_mrad: 10 },
              ],
            },
          },
        },
      };
      const kDef = (lockPack as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.hot_ac"]!.def;
      const kBefore = analyzeWeaponThermalEnvelope(kDef, 3.5);
      expect(kBefore.singlePullLockout).toBe(wtSec.lockoutBefore.singlePullLockout);
      expect(kBefore.thermalStatus).toBe(wtSec.lockoutBefore.thermalStatus);
      expect(kBefore.theoreticalPullsPerMin).toBe(wtSec.lockoutBefore.theoreticalPullsPerMin);
      expect(kBefore.sustainedPullsPerMin).toBe(wtSec.lockoutBefore.sustainedPullsPerMin);
      expect(kBefore.thermalDutyCyclePct).toBe(wtSec.lockoutBefore.thermalDutyCyclePct);
      expect(kBefore.compositeEffectiveHitsPerMin).toBe(wtSec.lockoutBefore.compositeEffectiveHitsPerMin);
      expect(kBefore.closestBenchmarkId).toBe(wtSec.lockoutBefore.closestBenchmarkId);
      expect(kBefore.balanceScore).toBe(wtSec.lockoutBefore.balanceScore);
      expect(kBefore.balanceGrade).toBe(wtSec.lockoutBefore.balanceGrade);

      const kHeatRes = autoTuneWeaponThermalEnvelope(lockPack, "tacsim.weapon.hot_ac", "preserve_cadence");
      expect(kHeatRes.nextHeatPerShot).toBe(wtSec.lockoutAfterHeatTune.nextHeatPerShot);
      expect(kHeatRes.nextCycleMs).toBe(wtSec.lockoutAfterHeatTune.nextCycleMs);
      const kHeatEnv = analyzeWeaponThermalEnvelope(
        (kHeatRes.doc as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.hot_ac"]!.def,
        3.5,
      );
      expect(kHeatEnv.sustainedRoundsPerMin).toBe(wtSec.lockoutAfterHeatTune.sustainedRoundsPerMin);
      expect(kHeatEnv.thermalDutyCyclePct).toBe(wtSec.lockoutAfterHeatTune.thermalDutyCyclePct);
      expect(kHeatEnv.overheatLockoutsPerMin).toBe(wtSec.lockoutAfterHeatTune.overheatLockoutsPerMin);
      expect(kHeatEnv.compositeEffectiveHitsPerMin).toBe(wtSec.lockoutAfterHeatTune.compositeEffectiveHitsPerMin);
      expect(kHeatEnv.closestBenchmarkId).toBe(wtSec.lockoutAfterHeatTune.closestBenchmarkId);
      expect(kHeatEnv.throughputRatioVsPeerPct).toBe(wtSec.lockoutAfterHeatTune.throughputRatioVsPeerPct);
      expect(kHeatEnv.balanceScore).toBe(wtSec.lockoutAfterHeatTune.balanceScore);
      expect(kHeatEnv.balanceGrade).toBe(wtSec.lockoutAfterHeatTune.balanceGrade);

      const kCycRes = autoTuneWeaponThermalEnvelope(lockPack, "tacsim.weapon.hot_ac", "preserve_heat_per_shot");
      expect(kCycRes.nextHeatPerShot).toBe(wtSec.lockoutAfterCycleTune.nextHeatPerShot);
      expect(kCycRes.nextCycleMs).toBe(wtSec.lockoutAfterCycleTune.nextCycleMs);
      const kCycEnv = analyzeWeaponThermalEnvelope(
        (kCycRes.doc as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.hot_ac"]!.def,
        3.5,
      );
      expect(kCycEnv.sustainedRoundsPerMin).toBe(wtSec.lockoutAfterCycleTune.sustainedRoundsPerMin);
      expect(kCycEnv.thermalDutyCyclePct).toBe(wtSec.lockoutAfterCycleTune.thermalDutyCyclePct);
      expect(kCycEnv.overheatLockoutsPerMin).toBe(wtSec.lockoutAfterCycleTune.overheatLockoutsPerMin);
      expect(kCycEnv.compositeEffectiveHitsPerMin).toBe(wtSec.lockoutAfterCycleTune.compositeEffectiveHitsPerMin);
      expect(kCycEnv.closestBenchmarkId).toBe(wtSec.lockoutAfterCycleTune.closestBenchmarkId);
      expect(kCycEnv.throughputRatioVsPeerPct).toBe(wtSec.lockoutAfterCycleTune.throughputRatioVsPeerPct);
      expect(kCycEnv.balanceScore).toBe(wtSec.lockoutAfterCycleTune.balanceScore);
      expect(kCycEnv.balanceGrade).toBe(wtSec.lockoutAfterCycleTune.balanceGrade);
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
      expect(smInB.enduranceGrade).toBe(smSec.innerBefore.enduranceGrade);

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
      expect(smInA.enduranceGrade).toBe(smSec.innerAfter.enduranceGrade);

      const smDeepB = analyzeShipMissionEnvelope(inSized.doc, "deep_roundtrip");
      expect(smDeepB.requiredPropellantT).toBe(smSec.deepBefore.requiredPropellantT);
      expect(smDeepB.propellantDeficitT).toBe(smSec.deepBefore.propellantDeficitT);
      expect(smDeepB.enduranceScore).toBe(smSec.deepBefore.enduranceScore);
      expect(smDeepB.enduranceGrade).toBe(smSec.deepBefore.enduranceGrade);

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
      expect(smDeepA.enduranceGrade).toBe(smSec.deepAfter.enduranceGrade);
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
      expect(gvBefore.valueChainGrade).toBe(gvSec.beforeNormalize.valueChainGrade);

      const gvNorm = normalizeGoodsPriceTiers(dirtyGoodsDoc);
      expect(gvNorm.adjustedCount).toBe(gvSec.afterNormalize.adjustedCount);
      expect(gvNorm.adjustedGoodIds).toEqual(gvSec.afterNormalize.adjustedGoodIds);
      const normGoods = (gvNorm.doc as { goods: Array<{ id: string; reference_major: number }> }).goods;
      expect(normGoods.find((g) => g.id === "metals")?.reference_major).toBe(gvSec.afterNormalize.metalsPriceAfter);
      expect(normGoods.find((g) => g.id === "volatiles")?.reference_major).toBe(gvSec.afterNormalize.volatilesPriceAfter);
      expect(normGoods.find((g) => g.id === "rare_ingot")?.reference_major).toBe(gvSec.afterNormalize.rareIngotPriceAfter);

      const gvAfter = analyzeGoodsValueChain(gvNorm.doc);
      expect(gvAfter.healthyLinkCount).toBe(gvSec.afterNormalize.healthyLinkCount);
      expect(gvAfter.underBreakEvenCount).toBe(gvSec.afterNormalize.underBreakEvenCount);
      expect(gvAfter.invertedLinkCount).toBe(gvSec.afterNormalize.invertedLinkCount);
      expect(gvAfter.holdOutlierCount).toBe(gvSec.afterNormalize.holdOutlierCount);
      expect(gvAfter.oreAvgCrPerTonne).toBe(gvSec.afterNormalize.oreAvgCrPerTonne);
      expect(gvAfter.refinedAvgCrPerTonne).toBe(gvSec.afterNormalize.refinedAvgCrPerTonne);
      expect(gvAfter.overallRefinedToOreRatio).toBe(gvSec.afterNormalize.overallRefinedToOreRatio);
      expect(gvAfter.valueChainScore).toBe(gvSec.afterNormalize.valueChainScore);
      expect(gvAfter.valueChainGrade).toBe(gvSec.afterNormalize.valueChainGrade);
      expect(normalizeGoodsPriceTiers(gvNorm.doc).adjustedCount).toBe(gvSec.afterNormalize.secondRunAdjustedCount);

      const luxDoc: JsonValue = {
        version: 10,
        goods: [
          { id: "lux_ore", label: "Luxury Ore", family: "lux", class: "trade", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 500 }, reference_major: 1200 },
          { id: "lux_bar", label: "Luxury Bar", family: "lux", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 400 }, reference_major: 1500 },
        ],
      };
      const luxNorm = normalizeGoodsPriceTiers(luxDoc);
      expect(luxNorm.adjustedCount).toBe(gvSec.highOreOutlierCase.adjustedCount);
      const luxGoods = (luxNorm.doc as { goods: Array<{ id: string; reference_major: number }> }).goods;
      expect(luxGoods.find((g) => g.id === "lux_bar")?.reference_major).toBe(gvSec.highOreOutlierCase.luxBarPriceAfter);
      expect(luxGoods.find((g) => g.id === "lux_ore")?.reference_major).toBe(gvSec.highOreOutlierCase.luxOrePriceAfter);
      const luxAfter = analyzeGoodsValueChain(luxNorm.doc);
      expect(luxAfter.links[0]?.millRatio).toBe(gvSec.highOreOutlierCase.millRatioAfter);
      expect(luxAfter.holdOutlierCount).toBe(gvSec.highOreOutlierCase.holdOutlierCountAfter);
      expect(luxAfter.valueChainScore).toBe(gvSec.highOreOutlierCase.valueChainScoreAfter);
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
      expect(csBefore.readinessGrade).toBe(csSec.beforeHeal.readinessGrade);

      const csHeal = healCorridorNetworkServices(dirtyLaneDoc);
      expect(csHeal.healed).toBe(true);
      expect(csHeal.asymmetricFixed).toBe(csSec.afterHeal.asymmetricFixed);
      expect(csHeal.returnRoutesAdded).toBe(csSec.afterHeal.returnRoutesAdded);
      expect(csHeal.essentialSuppliesAdded).toBe(csSec.afterHeal.essentialSuppliesAdded);
      expect(csHeal.hubsRecapitalized).toBe(csSec.afterHeal.hubsRecapitalized);

      const csAfter = analyzeCorridorServiceReadiness(csHeal.doc);
      const csAuditAfter = auditCorridorNetwork(csHeal.doc);
      expect(csAfter.routeCount).toBe(csSec.afterHeal.routeCount);
      expect(csAfter.bidirectionalPairs).toBe(csSec.afterHeal.bidirectionalPairs);
      expect(csAfter.routeSymmetryPct).toBe(csSec.afterHeal.routeSymmetryPct);
      expect(csAfter.fuelCoveragePct).toBe(csSec.afterHeal.fuelCoveragePct);
      expect(csAfter.provisionsCoveragePct).toBe(csSec.afterHeal.provisionsCoveragePct);
      expect(csAfter.networkErrorCount).toBe(csSec.afterHeal.networkErrorCount);
      expect(csAuditAfter.stronglyConnected).toBe(csSec.afterHeal.stronglyConnected);
      expect(csAuditAfter.totalCorridorCapitalCr).toBe(csSec.afterHeal.totalCorridorCapitalCr);
      expect(csAfter.readinessScore).toBe(csSec.afterHeal.readinessScore);
      expect(csAfter.readinessGrade).toBe(csSec.afterHeal.readinessGrade);
      expect(healCorridorNetworkServices(csHeal.doc).healed).toBe(csSec.afterHeal.secondRunHealed);
    }

    // Cast Pack Token Budget, Lore Hygiene & 1-Click Ops Readiness Healer (engine #69)
    {
      const cpSec = FIXTURE.castPackHygieneAndTokenBudget;
      const dirtyCastDoc: JsonValue = {
        manifest: { id: "tacsim.cast.ops_golden", version: 1, kind: "campaign_seed" },
        entries: {
          "lore.ceres_docks": {
            kind: "lore",
            def: {
              tag: "ceres_docks",
              entries: [
                { tier: "public", subject: "Berths", fact: "Docks stay open all shift.", source: "" },
                { tier: "guarded", subject: "Fees", fact: "Fuel surcharges vary.", source: "" },
              ],
            },
          },
          "lore.belt_smugglers": {
            kind: "lore",
            def: {
              tag: "belt_smugglers",
              entries: [
                { tier: "secret", subject: "Coves", fact: "Unlit caches orbit out-ecliptic.", source: "" },
              ],
            },
          },
          "npc.captain": {
            kind: "npc",
            def: {
              name: "Captain Vale",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c05_registry",
              tier: "major",
              tags: ["ceres_docks", "ghost_rumor"],
              profile: {
                enabled: true,
                daily_tokens: 4000,
                persona: "Seasoned dock captain.",
                background: "Twenty shifts on the Ceres quay.",
                speech_style: "Direct.",
                interfaces: ["quest"],
                command_refs: [],
                fallback: [],
              },
            },
          },
          "npc.broker": {
            kind: "npc",
            def: {
              name: "Broker Sien",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c05_registry",
              tier: "minor",
              tags: ["ceres_docks"],
              profile: {
                enabled: true,
                daily_tokens: 2400,
                persona: "Crew hiring broker.",
                background: "Tracks sortie rosters.",
                speech_style: "Clipped.",
                interfaces: ["hire"],
                command_refs: [],
                fallback: ["Keep moving."],
              },
            },
          },
          "npc.porter": {
            kind: "npc",
            def: {
              name: "Dock Porter",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c05_registry",
              tier: "extra",
              tags: [],
              profile: {
                enabled: true,
                daily_tokens: 800,
                persona: "Cargo loader.",
                background: "Hauls canisters.",
                speech_style: "Terse.",
                interfaces: [],
                command_refs: [],
                fallback: [],
              },
            },
          },
        },
      };

      const cpCap = cpSec.dailyTokenCap as number;
      const cpBefore = analyzeCastTokenAndLoreBudget(
        extractNpcModels(dirtyCastDoc),
        extractLorePools(dirtyCastDoc),
        null,
        cpCap,
      );
      expect(cpBefore.majorTokens).toBe(cpSec.beforeHeal.majorTokens);
      expect(cpBefore.minorTokens).toBe(cpSec.beforeHeal.minorTokens);
      expect(cpBefore.extraTokens).toBe(cpSec.beforeHeal.extraTokens);
      expect(cpBefore.totalDailyTokens).toBe(cpSec.beforeHeal.totalDailyTokens);
      expect(cpBefore.budgetUtilizationPct).toBe(cpSec.beforeHeal.budgetUtilizationPct);
      expect(cpBefore.overBudgetTokens).toBe(cpSec.beforeHeal.overBudgetTokens);
      expect(cpBefore.isOverBudget).toBe(cpSec.beforeHeal.isOverBudget);
      expect(cpBefore.missingFallbackNpcIds).toEqual(cpSec.beforeHeal.missingFallbackNpcIds);
      expect(cpBefore.fallbackCoveragePct).toBe(cpSec.beforeHeal.fallbackCoveragePct);
      expect(cpBefore.orphanPoolTags).toEqual(cpSec.beforeHeal.orphanPoolTags);
      expect(cpBefore.loreCoveragePct).toBe(cpSec.beforeHeal.loreCoveragePct);
      expect(cpBefore.danglingTagCount).toBe(cpSec.beforeHeal.danglingTagCount);
      expect(cpBefore.driftedCommandCount).toBe(cpSec.beforeHeal.driftedCommandCount);
      expect(cpBefore.opsReadinessScore).toBe(cpSec.beforeHeal.opsReadinessScore);
      expect(cpBefore.opsReadinessGrade).toBe(cpSec.beforeHeal.opsReadinessGrade);

      const cpHeal = healCastPackHygieneAndBudget(
        dirtyCastDoc,
        extractNpcModels(dirtyCastDoc),
        extractLorePools(dirtyCastDoc),
        null,
        cpCap,
      );
      expect(cpHeal.healed).toBe(true);
      expect(cpHeal.commandsFixed).toBe(cpSec.afterHeal.commandsFixed);
      expect(cpHeal.fallbacksAdded).toBe(cpSec.afterHeal.fallbacksAdded);
      expect(cpHeal.danglingTagsPruned).toBe(cpSec.afterHeal.danglingTagsPruned);
      expect(cpHeal.orphanPoolsBound).toBe(cpSec.afterHeal.orphanPoolsBound);
      expect(cpHeal.tokenBudgetsScaled).toBe(cpSec.afterHeal.tokenBudgetsScaled);

      const npcsAfter = extractNpcModels(cpHeal.doc);
      const poolsAfter = extractLorePools(cpHeal.doc);
      expect(npcsAfter.find((n) => n.entryId === "npc.captain")?.dailyTokens).toBe(cpSec.afterHeal.captainTokensAfter);
      expect(npcsAfter.find((n) => n.entryId === "npc.broker")?.dailyTokens).toBe(cpSec.afterHeal.brokerTokensAfter);
      expect(npcsAfter.find((n) => n.entryId === "npc.porter")?.dailyTokens).toBe(cpSec.afterHeal.porterTokensAfter);

      const cpAfter = analyzeCastTokenAndLoreBudget(npcsAfter, poolsAfter, null, cpCap);
      expect(cpAfter.totalDailyTokens).toBe(cpSec.afterHeal.totalDailyTokensAfter);
      expect(cpAfter.budgetUtilizationPct).toBe(cpSec.afterHeal.budgetUtilizationPctAfter);
      expect(cpAfter.fallbackCoveragePct).toBe(cpSec.afterHeal.fallbackCoveragePctAfter);
      expect(cpAfter.loreCoveragePct).toBe(cpSec.afterHeal.loreCoveragePctAfter);
      expect(cpAfter.opsReadinessScore).toBe(cpSec.afterHeal.opsReadinessScoreAfter);
      expect(cpAfter.opsReadinessGrade).toBe(cpSec.afterHeal.opsReadinessGradeAfter);
      expect(
        healCastPackHygieneAndBudget(cpHeal.doc, npcsAfter, poolsAfter, null, cpCap).healed,
      ).toBe(cpSec.afterHeal.secondRunHealed);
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
      expect(beforePlan.releaseReadinessGrade).toBe(prwSec.beforeHeal.releaseReadinessGrade);

      const healRes = healPackReleaseGraph(dirtyStaged, catPacks, true);
      expect(healRes.healed).toBe(true);
      expect(healRes.updates).toHaveLength(prwSec.afterHeal.filesTouched);
      expect(healRes.selfCyclesRemoved).toBe(prwSec.afterHeal.selfCyclesRemoved);
      expect(healRes.cyclesBroken).toBe(prwSec.afterHeal.cyclesBroken);
      expect(healRes.duplicatesRemoved).toBe(prwSec.afterHeal.duplicatesRemoved);
      expect(healRes.missingPruned).toBe(prwSec.afterHeal.missingPruned);
      expect(healRes.pinsSynced).toBe(prwSec.afterHeal.pinsSynced);
      expect(healRes.reorderedPacks).toBe(prwSec.afterHeal.reorderedPacks);

      const healedStaged = dirtyStaged.map((f) => {
        const upd = healRes.updates.find((u) => u.id === f.id);
        return upd ? { ...f, currentDoc: upd.nextDoc } : f;
      });
      const afterPlan = planPackReleaseWaves(healedStaged, catPacks);
      expect(afterPlan.waveCount).toBe(prwSec.afterHeal.waveCount);
      expect(afterPlan.maxParallelism).toBe(prwSec.afterHeal.maxParallelism);
      expect(afterPlan.waves[0]?.packIds).toEqual(prwSec.afterHeal.wave0);
      expect(afterPlan.waves[1]?.packIds).toEqual(prwSec.afterHeal.wave1);
      expect(afterPlan.waves[2]?.packIds).toEqual(prwSec.afterHeal.wave2);
      expect(afterPlan.criticalPath).toEqual(prwSec.afterHeal.criticalPath);
      expect(afterPlan.blockedPackIds).toHaveLength(prwSec.afterHeal.blockedPackCount);
      expect(afterPlan.diamondConflicts).toHaveLength(prwSec.afterHeal.diamondConflictCount);
      expect(afterPlan.cycleBackEdges).toHaveLength(prwSec.afterHeal.cycleBackEdgeCount);
      expect(afterPlan.unsortedRequiresPackIds).toHaveLength(prwSec.afterHeal.unsortedRequiresCount);
      expect(afterPlan.releaseReadinessScore).toBe(prwSec.afterHeal.releaseReadinessScore);
      expect(afterPlan.releaseReadinessGrade).toBe(prwSec.afterHeal.releaseReadinessGrade);
      expect(healPackReleaseGraph(healedStaged, catPacks, true).healed).toBe(
        prwSec.afterHeal.secondRunHealed,
      );
    }

    // Unit Directional Survivability Profile & 1-Click Vulnerability Integrity Healer (engine #71)
    {
      const uvSec = FIXTURE.unitSurvivabilityAndVulnerabilityHealer;
      const brokenIfvDoc: JsonValue = {
        manifest: { id: "tacsim.pack.broken_ifv", version: 1, kind: "rules_definition" },
        entries: {
          "tacsim.unit.broken_ifv": {
            kind: "unit",
            def: {
              label: "Broken IFV",
              class: "armour",
              sections: [
                {
                  id: "hull",
                  facets: [
                    { id: "front", armor: 300 },
                    { id: "left", armor: 200 },
                    { id: "right", armor: 200 },
                    { id: "rear", armor: 120 },
                    { id: "top", armor: 80 },
                  ],
                  internals: 200,
                  consequences: [],
                },
                {
                  id: "turret",
                  facets: [
                    { id: "front", armor: 260 },
                    { id: "left", armor: 180 },
                    { id: "right", armor: 180 },
                    { id: "rear", armor: 100 },
                    { id: "top", armor: 80 },
                  ],
                  internals: 140,
                  consequences: [{ kind: "remove_weapons", section: "ghost_turret" }],
                },
                {
                  id: "left_track",
                  facets: [{ id: "left", armor: 100 }],
                  internals: 80,
                  consequences: [
                    {
                      kind: "disable_motion_when_all_of",
                      sections: ["left_track", "missing_track"],
                    },
                  ],
                },
                {
                  id: "right_track",
                  facets: [{ id: "right", armor: 100 }],
                  internals: 80,
                  consequences: [
                    {
                      kind: "disable_motion_when_all_of",
                      sections: ["left_track", "right_track"],
                    },
                  ],
                },
                {
                  id: "engine",
                  facets: [],
                  internals: 100,
                  consequences: [{ kind: "disable_motion" }],
                  struck_through: { section: "hull", facet: "bad_facet" },
                },
              ],
              components: [],
              facets: [
                {
                  band: "front",
                  sections: [
                    { section: "hull", weight: 60 },
                    { section: "turret", weight: 60 },
                    { section: "phantom", weight: 20 },
                  ],
                },
                {
                  band: "left",
                  sections: [
                    { section: "hull", weight: 40 },
                    { section: "left_track", weight: 30 },
                    { section: "turret", weight: 30 },
                  ],
                },
                {
                  band: "rear",
                  sections: [
                    { section: "hull", weight: 50 },
                    { section: "engine", weight: 50 },
                  ],
                },
              ],
              silhouettes: [
                { band: "front", width_cm: 350, height_cm: 240 },
                { band: "left", width_cm: 650, height_cm: 240 },
                { band: "right", width_cm: 650, height_cm: 240 },
                { band: "rear", width_cm: 350, height_cm: 240 },
                { band: "top", width_cm: 650, height_cm: 350 },
              ],
            },
          },
        },
      };

      const uvBefore = analyzeUnitSurvivabilityProfile(brokenIfvDoc)!;
      expect(uvBefore.presentStandardBandCount).toBe(uvSec.beforeHeal.presentStandardBandCount);
      expect(uvBefore.missingStandardBands).toEqual(uvSec.beforeHeal.missingStandardBands);
      expect(uvBefore.unnormalizedBandCount).toBe(uvSec.beforeHeal.unnormalizedBandCount);
      expect(uvBefore.brokenRefCount).toBe(uvSec.beforeHeal.brokenRefCount);
      expect(uvBefore.zeroArmorExposureCount).toBe(uvSec.beforeHeal.zeroArmorExposureCount);
      expect(uvBefore.hasKillCondition).toBe(uvSec.beforeHeal.hasKillCondition);
      expect(uvBefore.bilateralLeftRightDeltaArmor).toBe(uvSec.beforeHeal.bilateralLeftRightDeltaArmor);
      expect(uvBefore.avgWeightedEffectiveArmor).toBe(uvSec.beforeHeal.avgWeightedEffectiveArmor);
      expect(uvBefore.avgWeightedEffectiveHp).toBe(uvSec.beforeHeal.avgWeightedEffectiveHp);
      expect(uvBefore.integrityErrorCount).toBe(uvSec.beforeHeal.integrityErrorCount);
      expect(uvBefore.integrityWarningCount).toBe(uvSec.beforeHeal.integrityWarningCount);
      expect(uvBefore.survivabilityScore).toBe(uvSec.beforeHeal.survivabilityScore);
      expect(uvBefore.survivabilityGrade).toBe(uvSec.beforeHeal.survivabilityGrade);

      const uvHeal = healUnitVulnerabilityIntegrity(brokenIfvDoc);
      expect(uvHeal.healed).toBe(true);
      expect(uvHeal.struckThroughFixed).toBe(uvSec.afterHeal.struckThroughFixed);
      expect(uvHeal.consequencesFixed).toBe(uvSec.afterHeal.consequencesFixed);
      expect(uvHeal.killConditionAdded).toBe(uvSec.afterHeal.killConditionAdded);
      expect(uvHeal.unknownFacetRefsRemoved).toBe(uvSec.afterHeal.unknownFacetRefsRemoved);
      expect(uvHeal.missingBandsAdded).toBe(uvSec.afterHeal.missingBandsAdded);
      expect(uvHeal.bandsNormalized).toBe(uvSec.afterHeal.bandsNormalized);
      expect(uvHeal.totalFixes).toBe(uvSec.afterHeal.totalFixes);

      const uvAfter = analyzeUnitSurvivabilityProfile(uvHeal.doc)!;
      expect(uvAfter.presentStandardBandCount).toBe(uvSec.afterHeal.presentStandardBandCount);
      expect(uvAfter.brokenRefCount).toBe(uvSec.afterHeal.brokenRefCount);
      expect(uvAfter.unnormalizedBandCount).toBe(uvSec.afterHeal.unnormalizedBandCount);
      expect(uvAfter.zeroArmorExposureCount).toBe(uvSec.afterHeal.zeroArmorExposureCount);
      expect(uvAfter.hasKillCondition).toBe(uvSec.afterHeal.hasKillCondition);
      expect(uvAfter.bilateralLeftRightDeltaArmor).toBe(uvSec.afterHeal.bilateralLeftRightDeltaArmor);
      expect(uvAfter.avgWeightedEffectiveArmor).toBe(uvSec.afterHeal.avgWeightedEffectiveArmor);
      expect(uvAfter.avgWeightedEffectiveHp).toBe(uvSec.afterHeal.avgWeightedEffectiveHp);
      expect(uvAfter.maxCatastrophicExposurePct).toBe(uvSec.afterHeal.maxCatastrophicExposurePct);
      expect(uvAfter.highestRiskBand).toBe(uvSec.afterHeal.highestRiskBand);
      expect(uvAfter.survivabilityScore).toBe(uvSec.afterHeal.survivabilityScore);
      expect(uvAfter.survivabilityGrade).toBe(uvSec.afterHeal.survivabilityGrade);
      expect(healUnitVulnerabilityIntegrity(uvHeal.doc).healed).toBe(uvSec.afterHeal.secondRunHealed);
    }

    // Quest Pack Campaign Readiness Auditor & 1-Click Prerequisite Cycle/Ref Healer (engine #72)
    {
      const qpSec = FIXTURE.questPackCampaignReadinessAndHealer;
      const qpCat = emptyCatalog();
      qpCat.stations.push({
        pack_id: "neighborhood.ceres_freeport",
        version: 4,
        latched_version: 4,
        rooms: [
          {
            id: "room.c05_registry",
            name: "Registry Desk",
            zone: "public",
            tags: [],
            details: ["registry board"],
          },
        ],
      });
      qpCat.npcs.push(
        {
          pack_id: "tacsim.cast.ceres_freeport",
          entry_id: "npc.oduya",
          name: "Oduya",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c05_registry",
          tier: "major",
          role: "station",
          interfaces: ["quest"],
          command_refs: ["+quest"],
          tags: [],
          quest_count: 1,
          code_bound: false,
          code_bindings: [],
          latched: false,
        },
        {
          pack_id: "tacsim.cast.ceres_freeport",
          entry_id: "npc.sien",
          name: "Sien",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c05_registry",
          tier: "minor",
          role: "station",
          interfaces: ["quest"],
          command_refs: ["+quest"],
          tags: [],
          quest_count: 1,
          code_bound: false,
          code_bindings: [],
          latched: false,
        },
      );
      qpCat.goods.push(
        {
          id: "metals",
          label: "Metals",
          family: "metals",
          class: "trade",
          ledger_unit: "t",
          quote_unit: "t",
          stowage: "stow.bulk",
          measures: { "si.mass_kg": 1000 },
          reference_major: 200,
        },
        {
          id: "propellant",
          label: "Propellant",
          family: "fuel",
          class: "trade",
          ledger_unit: "t",
          quote_unit: "t",
          stowage: "stow.tank",
          measures: { "si.mass_kg": 1000 },
          reference_major: 45,
        },
      );
      qpCat.units.push({
        pack_id: "tacsim.pack.dray_p",
        repo_path: "units/dray_p.json",
        unit_id: "tacsim.unit.dray_p",
        label: "Dray-P",
        class: "hauler",
        is_ship: true,
        total_armor: 100,
        total_internals: 100,
        section_count: 1,
        weapon_count: 0,
        interior_room_count: 1,
        dry_mass_t: 240,
      });

      const qpPackId = qpSec.packId as string;
      const dirtyQuestDoc: JsonValue = {
        manifest: { id: qpPackId, version: 1, kind: "campaign_seed" },
        entries: {
          "quest.alpha": {
            kind: "quest",
            def: {
              npc: "npc.oduya",
              npc_pack: "neighborhood.ceres_freeport",
              prerequisite: { completed: { quest: `${qpPackId}/quest.beta` } },
              title: "Alpha",
              destination: "ceres",
              introduction: "Inspect the board.",
              completion: "x".repeat(530),
              checkpoints: [
                {
                  id: "step_1",
                  title: "Observe",
                  room_pack: "neighborhood.ceres_freeport",
                  room_entry: "room.deleted",
                  detail: "",
                  instructions: "Look closely.",
                  objective: { kind: "observation" },
                },
              ],
            },
          },
          "quest.beta": {
            kind: "quest",
            def: {
              npc: "npc.ghost",
              npc_pack: "neighborhood.ceres_freeport",
              prerequisite: { completed: { quest: "quest.alpha" } },
              title: "Beta",
              destination: "ceres",
              introduction: "Deliver metals.",
              completion: "Done.",
              checkpoints: [
                {
                  id: "step_1",
                  title: "Deliver",
                  room_pack: "neighborhood.ceres_freeport",
                  room_entry: "room.c05_registry",
                  instructions: "Haul freight.",
                  objective: {
                    kind: "trade",
                    origin: "ceres",
                    destination: "ceres",
                    commodity: "unobtanium",
                    quantity: 0,
                  },
                },
              ],
            },
          },
          "quest.gamma": {
            kind: "quest",
            def: {
              npc: "npc.oduya",
              npc_pack: "neighborhood.ceres_freeport",
              prerequisite: { completed: { quest: `${qpPackId}/quest.missing` } },
              title: "Gamma",
              destination: "ceres",
              introduction: "Refit hull.",
              completion: "Refit done.",
              checkpoints: [
                {
                  id: "step_1",
                  title: "Refit",
                  room_pack: "neighborhood.ceres_freeport",
                  room_entry: "room.c05_registry",
                  instructions: "Upgrade ship.",
                  objective: { kind: "ship_refit", unit: "tacsim.unit.missing_hull" },
                },
              ],
            },
          },
          "quest.delta": {
            kind: "quest",
            def: {
              npc: "npc.sien",
              npc_pack: "neighborhood.ceres_freeport",
              prerequisite: "open",
              title: "Delta",
              destination: "ceres",
              introduction: "Talk to Oduya.",
              completion: "Reported.",
              checkpoints: [
                {
                  id: "step_1",
                  title: "Meet",
                  room_pack: "neighborhood.ceres_freeport",
                  room_entry: "room.c05_registry",
                  instructions: "Speak with Oduya.",
                  objective: {
                    kind: "contact",
                    npc_pack: "neighborhood.ceres_freeport",
                    npc: "npc.oduya",
                  },
                },
              ],
            },
          },
        },
      };

      const qpBefore = analyzeQuestPackCampaignReadiness(
        extractQuestModels(dirtyQuestDoc),
        qpCat,
        qpPackId,
      );
      expect(qpBefore.questCount).toBe(qpSec.beforeHeal.questCount);
      expect(qpBefore.rootQuestCount).toBe(qpSec.beforeHeal.rootQuestCount);
      expect(qpBefore.chainedQuestCount).toBe(qpSec.beforeHeal.chainedQuestCount);
      expect(qpBefore.choiceQuestCount).toBe(qpSec.beforeHeal.choiceQuestCount);
      expect(qpBefore.totalCheckpoints).toBe(qpSec.beforeHeal.totalCheckpoints);
      expect(qpBefore.avgCheckpointsPerQuest).toBe(qpSec.beforeHeal.avgCheckpointsPerQuest);
      expect(qpBefore.distinctObjectiveKinds).toEqual(qpSec.beforeHeal.distinctObjectiveKinds);
      expect(qpBefore.cycleQuestIds).toEqual(qpSec.beforeHeal.cycleQuestIds);
      expect(qpBefore.missingPrereqCount).toBe(qpSec.beforeHeal.missingPrereqCount);
      expect(qpBefore.unqualifiedPrereqCount).toBe(qpSec.beforeHeal.unqualifiedPrereqCount);
      expect(qpBefore.brokenRefCount).toBe(qpSec.beforeHeal.brokenRefCount);
      expect(qpBefore.byteOverflowCount).toBe(qpSec.beforeHeal.byteOverflowCount);
      expect(qpBefore.audit.errorCount).toBe(qpSec.beforeHeal.errorCount);
      expect(qpBefore.campaignReadinessScore).toBe(qpSec.beforeHeal.campaignReadinessScore);
      expect(qpBefore.campaignReadinessGrade).toBe(qpSec.beforeHeal.campaignReadinessGrade);

      const qpHeal = healQuestPackIntegrity(dirtyQuestDoc, qpCat, qpPackId);
      expect(qpHeal.healed).toBe(true);
      expect(qpHeal.questsTouched).toBe(qpSec.afterHeal.questsTouched);
      expect(qpHeal.structuralFixes).toBe(qpSec.afterHeal.structuralFixes);
      expect(qpHeal.refsRepaired).toBe(qpSec.afterHeal.refsRepaired);
      expect(qpHeal.proseClamped).toBe(qpSec.afterHeal.proseClamped);
      expect(qpHeal.prereqsRepaired).toBe(qpSec.afterHeal.prereqsRepaired);
      expect(qpHeal.cyclesBroken).toBe(qpSec.afterHeal.cyclesBroken);
      expect(qpHeal.giversRebalanced).toBe(qpSec.afterHeal.giversRebalanced);
      expect(qpHeal.totalFixes).toBe(qpSec.afterHeal.totalFixes);

      const qpAfter = analyzeQuestPackCampaignReadiness(
        extractQuestModels(qpHeal.doc),
        qpCat,
        qpPackId,
      );
      expect(qpAfter.rootQuestCount).toBe(qpSec.afterHeal.rootQuestCount);
      expect(qpAfter.chainedQuestCount).toBe(qpSec.afterHeal.chainedQuestCount);
      expect(qpAfter.audit.errorCount).toBe(qpSec.afterHeal.errorCount);
      expect(qpAfter.audit.warningCount).toBe(qpSec.afterHeal.warningCount);
      expect(qpAfter.campaignReadinessScore).toBe(qpSec.afterHeal.campaignReadinessScore);
      expect(qpAfter.campaignReadinessGrade).toBe(qpSec.afterHeal.campaignReadinessGrade);
      expect(healQuestPackIntegrity(qpHeal.doc, qpCat, qpPackId).healed).toBe(
        qpSec.afterHeal.secondRunHealed,
      );
    }

    // Unit Combat Hardpoint Loadout Readiness Auditor & 1-Click Optimizer/Healer (engine #73)
    {
      const hpSec = FIXTURE.unitHardpointLoadoutOptimizer;
      const dirtyLaserTank: JsonValue = {
        manifest: {
          id: "tacsim.pack.golden_laser_tank",
          version: 1,
          kind: "rules_definition",
          requires: [{ id: "tacsim.pack.missile_lr", version: 1 }],
        },
        entries: {
          "tacsim.unit.golden_laser_tank": {
            kind: "unit",
            def: {
              label: "Golden Laser Tank",
              class: "armour",
              sections: [
                { id: "hull", internals: 200, facets: [] },
                { id: "turret", internals: 150, facets: [] },
              ],
              components: [
                {
                  id: "main_beam",
                  section: "turret",
                  role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" },
                },
                {
                  id: "main_beam",
                  section: "ghost_pod",
                  role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" },
                },
                {
                  id: "aux_core",
                  section: "hull",
                  role: { kind: "core", core: "" },
                },
                {
                  id: "ecm_suite",
                  section: "hull",
                  role: { kind: "sensor", sensor: "tacsim.sensor.ecm_mk1" },
                },
              ],
            },
          },
        },
      };

      const hpBefore = analyzeUnitLoadoutReadiness(dirtyLaserTank);
      expect(hpBefore.componentCount).toBe(hpSec.beforeHeal.componentCount);
      expect(hpBefore.duplicateIdCount).toBe(hpSec.beforeHeal.duplicateIdCount);
      expect(hpBefore.orphanSectionCount).toBe(hpSec.beforeHeal.orphanSectionCount);
      expect(hpBefore.emptyRefCount).toBe(hpSec.beforeHeal.emptyRefCount);
      expect(hpBefore.audit.totalHeatPerS).toBe(hpSec.beforeHeal.totalHeatPerS);
      expect(hpBefore.audit.salvoHeat).toBe(hpSec.beforeHeal.salvoHeat);
      expect(hpBefore.sustainedThermalMarginPerS).toBe(
        hpSec.beforeHeal.sustainedThermalMarginPerS,
      );
      expect(hpBefore.recommendedHeatMax).toBe(hpSec.beforeHeal.recommendedHeatMax);
      expect(hpBefore.recommendedDissipationPerS).toBe(
        hpSec.beforeHeal.recommendedDissipationPerS,
      );
      expect(hpBefore.sensorSightCoveragePct).toBe(hpSec.beforeHeal.sensorSightCoveragePct);
      expect(hpBefore.ewProtectionTier).toBe(hpSec.beforeHeal.ewProtectionTier);
      expect(hpBefore.audit.missingRequires).toHaveLength(
        hpSec.beforeHeal.missingRequiresCount,
      );
      expect(hpBefore.audit.unusedRequires).toHaveLength(
        hpSec.beforeHeal.unusedRequiresCount,
      );
      expect(hpBefore.loadoutReadinessScore).toBe(hpSec.beforeHeal.loadoutReadinessScore);
      expect(hpBefore.loadoutReadinessGrade).toBe(hpSec.beforeHeal.loadoutReadinessGrade);

      const hpHeal = healUnitHardpointLoadout(dirtyLaserTank);
      expect(hpHeal.healed).toBe(true);
      expect(hpHeal.idsFixed).toBe(hpSec.afterHeal.idsFixed);
      expect(hpHeal.sectionsRebound).toBe(hpSec.afterHeal.sectionsRebound);
      expect(hpHeal.emptyRefsFixed).toBe(hpSec.afterHeal.emptyRefsFixed);
      expect(hpHeal.essentialsAdded).toBe(hpSec.afterHeal.essentialsAdded);
      expect(hpHeal.thermalSinkTuned).toBe(hpSec.afterHeal.thermalSinkTuned);
      expect(hpHeal.requiresAdded).toBe(hpSec.afterHeal.requiresAdded);
      expect(hpHeal.requiresRemoved).toBe(hpSec.afterHeal.requiresRemoved);
      expect(hpHeal.totalFixes).toBe(hpSec.afterHeal.totalFixes);

      const hpAfter = analyzeUnitLoadoutReadiness(hpHeal.doc);
      expect(hpAfter.componentCount).toBe(hpSec.afterHeal.componentCountAfter);
      expect(hpAfter.audit.heatMax).toBe(hpSec.afterHeal.heatMaxAfter);
      expect(hpAfter.audit.heatDissipationPerS).toBe(
        hpSec.afterHeal.heatDissipationPerSAfter,
      );
      expect(hpAfter.sustainedThermalMarginPerS).toBe(
        hpSec.afterHeal.sustainedThermalMarginPerSAfter,
      );
      expect(hpAfter.audit.sustainableDutyPct).toBe(
        hpSec.afterHeal.sustainableDutyPctAfter,
      );
      expect(hpAfter.sensorSightCoveragePct).toBe(
        hpSec.afterHeal.sensorSightCoveragePctAfter,
      );
      expect(hpAfter.audit.errorCount).toBe(hpSec.afterHeal.errorCountAfter);
      expect(hpAfter.audit.warningCount).toBe(hpSec.afterHeal.warningCountAfter);
      expect(hpAfter.loadoutReadinessScore).toBe(hpSec.afterHeal.loadoutReadinessScoreAfter);
      expect(hpAfter.loadoutReadinessGrade).toBe(hpSec.afterHeal.loadoutReadinessGradeAfter);
      expect(healUnitHardpointLoadout(hpHeal.doc).healed).toBe(
        hpSec.afterHeal.secondRunHealed,
      );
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
      expect(rcBefore.readinessGrade).toBe(rcSec.beforeHeal.readinessGrade);

      const rcHeal = healRelayNetworkCoverage(dirtyRelayDef, rcStations);
      expect(rcHeal.healed).toBe(true);
      expect(rcHeal.orphanPlacesRepaired).toBe(rcSec.afterHeal.orphanPlacesRepaired);
      expect(rcHeal.hostPlacesAdded).toBe(rcSec.afterHeal.hostPlacesAdded);
      expect(rcHeal.orphansRemoved).toBe(rcSec.afterHeal.orphansRemoved);
      expect(rcHeal.duplicatesRemoved).toBe(rcSec.afterHeal.duplicatesRemoved);
      expect(rcHeal.splitConflictsResolved).toBe(rcSec.afterHeal.splitConflictsResolved);
      expect(rcHeal.deadZonesFilled).toBe(rcSec.afterHeal.deadZonesFilled);
      expect(rcHeal.emptyOrMalformedRemoved).toBe(rcSec.afterHeal.emptyOrMalformedRemoved);
      expect(rcHeal.totalFixes).toBe(rcSec.afterHeal.totalFixes);

      const healedDef = rcHeal.def as {
        nodes: {
          ceres: { place: { entry: string }; coverage: unknown[] };
          malapert: { coverage: unknown[] };
        };
      };
      expect(healedDef.nodes.ceres.place.entry).toBe(rcSec.afterHeal.ceresPlaceEntryAfter);
      expect(healedDef.nodes.ceres.coverage).toHaveLength(
        rcSec.afterHeal.ceresCoverageCountAfter,
      );
      expect(healedDef.nodes.malapert.coverage).toHaveLength(
        rcSec.afterHeal.malapertCoverageCountAfter,
      );

      const rcAfter = analyzeRelayCoverageReadiness(
        rcHeal.def as Record<string, unknown>,
        rcStations,
      );
      expect(rcAfter.coveredStationCount).toBe(rcSec.afterHeal.coveredStationCountAfter);
      expect(rcAfter.darkStationPackIds).toEqual(rcSec.afterHeal.darkStationPackIdsAfter);
      expect(rcAfter.roomCoveragePct).toBe(rcSec.afterHeal.roomCoveragePctAfter);
      expect(rcAfter.orphanPlaceNodeIds).toHaveLength(
        rcSec.afterHeal.orphanPlaceNodeCountAfter,
      );
      expect(rcAfter.multiNodeStationPackIds).toHaveLength(
        rcSec.afterHeal.multiNodeStationCountAfter,
      );
      expect(rcAfter.audit.errorCount).toBe(rcSec.afterHeal.errorCountAfter);
      expect(rcAfter.audit.warningCount).toBe(rcSec.afterHeal.warningCountAfter);
      expect(rcAfter.readinessScore).toBe(rcSec.afterHeal.readinessScoreAfter);
      expect(rcAfter.readinessGrade).toBe(rcSec.afterHeal.readinessGradeAfter);
      expect(
        healRelayNetworkCoverage(rcHeal.def as Record<string, unknown>, rcStations).healed,
      ).toBe(rcSec.afterHeal.secondRunHealed);
    }

    // Station Detail Richness Readiness Auditor & 1-Click Polish Healer (engine #75)
    {
      const sdSec = FIXTURE.stationDetailRichnessAndPolishHealer;
      const sharedBoilerplate =
        "Heavy riveted steel bulkhead plate worn smooth by freight handlers.";
      const dirtyDetailStation: JsonValue = {
        manifest: { id: "neighborhood.detail_golden", version: 1, kind: "neighborhood" },
        entries: {
          "structure.hub": {
            kind: "structure",
            def: {
              name: "Detail Hub",
              floors: [{ index: 0, name: "Main Deck", z_offset_m: 0, height_m: 4.5 }],
            },
          },
          "room.a_dock": {
            kind: "room",
            def: {
              name: "Berth Alpha",
              kind: "docking",
              short_desc: "",
              desc: "",
              surface: { floor: ["structure.hub", 0] },
              footprint: { rect: [[0, 0], [20, 20]] },
              details: {},
            },
          },
          "room.b_concourse": {
            kind: "room",
            def: {
              name: "Central Concourse",
              kind: "exchange",
              short_desc: "Main gallery",
              desc: "Riveted trade concourse linking docks and shops.",
              surface: { floor: ["structure.hub", 0] },
              footprint: { rect: [[20, 0], [40, 20]] },
              details: {
                "   ": "Blank keyword entry.",
                beacon: "Dim lamp",
                plaque: sharedBoilerplate,
                sign: sharedBoilerplate,
              },
            },
          },
          "room.c_ops": {
            kind: "room",
            def: {
              name: "Ops Annex",
              kind: "ops",
              short_desc: "Control annex",
              desc: "Compact telemetry gallery overseeing berth traffic.",
              surface: { floor: ["structure.hub", 0] },
              footprint: { rect: [[40, 0], [60, 20]] },
              details: {
                console: sharedBoilerplate,
                manual: "m".repeat(8220),
              },
            },
          },
          "item.stall": {
            kind: "item",
            def: {
              name: "Cargo Desk",
              desc: "Trade desk",
              room: "room.a_dock",
            },
          },
        },
      };

      const sdBpBefore = extractStationBlueprint(dirtyDetailStation)!;
      const sdBefore = analyzeStationDetailReadiness(sdBpBefore);
      expect(sdBefore.audit.totalRooms).toBe(sdSec.beforeHeal.totalRooms);
      expect(sdBefore.richRoomCount).toBe(sdSec.beforeHeal.richRoomCount);
      expect(sdBefore.standardRoomCount).toBe(sdSec.beforeHeal.standardRoomCount);
      expect(sdBefore.sparseRoomCount).toBe(sdSec.beforeHeal.sparseRoomCount);
      expect(sdBefore.emptyRoomCount).toBe(sdSec.beforeHeal.emptyRoomCount);
      expect(sdBefore.audit.totalDetails).toBe(sdSec.beforeHeal.totalDetails);
      expect(sdBefore.audit.coveragePct).toBe(sdSec.beforeHeal.coveragePct);
      expect(sdBefore.missingRoomProseCount).toBe(sdSec.beforeHeal.missingRoomProseCount);
      expect(sdBefore.emptyKeywordCount).toBe(sdSec.beforeHeal.emptyKeywordCount);
      expect(sdBefore.overflowDetailCount).toBe(sdSec.beforeHeal.overflowDetailCount);
      expect(sdBefore.shortProseCount).toBe(sdSec.beforeHeal.shortProseCount);
      expect(sdBefore.intraRoomDuplicateCount).toBe(sdSec.beforeHeal.intraRoomDuplicateCount);
      expect(sdBefore.storefrontDetailGapCount).toBe(sdSec.beforeHeal.storefrontDetailGapCount);
      expect(sdBefore.crossRoomDuplicateCount).toBe(sdSec.beforeHeal.crossRoomDuplicateCount);
      expect(sdBefore.crossRoomDuplicateRoomIds).toEqual(
        sdSec.beforeHeal.crossRoomDuplicateRoomIds,
      );
      expect(sdBefore.uniqueDetailProseCount).toBe(sdSec.beforeHeal.uniqueDetailProseCount);
      expect(sdBefore.uniquenessPct).toBe(sdSec.beforeHeal.uniquenessPct);
      expect(sdBefore.readinessScore).toBe(sdSec.beforeHeal.readinessScore);
      expect(sdBefore.readinessGrade).toBe(sdSec.beforeHeal.readinessGrade);

      const sdHeal = healStationDetails(dirtyDetailStation, sdBpBefore);
      expect(sdHeal.healed).toBe(true);
      expect(sdHeal.roomsTouched).toBe(sdSec.afterHeal.roomsTouched);
      expect(sdHeal.roomProseFilled).toBe(sdSec.afterHeal.roomProseFilled);
      expect(sdHeal.blankKeywordsDropped).toBe(sdSec.afterHeal.blankKeywordsDropped);
      expect(sdHeal.shortDetailsExpanded).toBe(sdSec.afterHeal.shortDetailsExpanded);
      expect(sdHeal.longDetailsClamped).toBe(sdSec.afterHeal.longDetailsClamped);
      expect(sdHeal.duplicatesDifferentiated).toBe(sdSec.afterHeal.duplicatesDifferentiated);
      expect(sdHeal.emptyRoomsSeeded).toBe(sdSec.afterHeal.emptyRoomsSeeded);
      expect(sdHeal.detailsAdded).toBe(sdSec.afterHeal.detailsAdded);
      expect(sdHeal.totalFixes).toBe(sdSec.afterHeal.totalFixes);

      const sdBpAfter = extractStationBlueprint(sdHeal.doc)!;
      const sdAfter = analyzeStationDetailReadiness(sdBpAfter);
      expect(sdAfter.audit.totalDetails).toBe(sdSec.afterHeal.totalDetailsAfter);
      expect(sdAfter.audit.coveragePct).toBe(sdSec.afterHeal.coveragePctAfter);
      expect(sdAfter.uniquenessPct).toBe(sdSec.afterHeal.uniquenessPctAfter);
      expect(sdAfter.emptyRoomCount).toBe(sdSec.afterHeal.emptyRoomCountAfter);
      expect(sdAfter.audit.findings).toHaveLength(sdSec.afterHeal.findingCountAfter);
      expect(sdAfter.crossRoomDuplicateCount).toBe(
        sdSec.afterHeal.crossRoomDuplicateCountAfter,
      );
      const manualAfter = (
        sdHeal.doc as {
          entries: { "room.c_ops": { def: { details: { manual: string } } } };
        }
      ).entries["room.c_ops"].def.details.manual;
      expect(new TextEncoder().encode(manualAfter).length).toBe(
        sdSec.afterHeal.manualBytesAfter,
      );
      expect(sdAfter.readinessScore).toBe(sdSec.afterHeal.readinessScoreAfter);
      expect(sdAfter.readinessGrade).toBe(sdSec.afterHeal.readinessGradeAfter);
      expect(healStationDetails(sdHeal.doc, sdBpAfter).healed).toBe(
        sdSec.afterHeal.secondRunHealed,
      );
    }

    // Ship Interior Resilience Profiler & 1-Click Full Interior/Bay/Store/Payload Healer (engine #76)
    {
      const siSec = FIXTURE.shipInteriorResilienceAndFullHealer;
      const dirtyFreighterDoc: JsonValue = {
        manifest: { id: "tacsim.pack.golden_freighter", version: 1, kind: "rules_definition" },
        entries: {
          "tacsim.unit.golden_freighter": {
            kind: "unit",
            def: {
              label: "Golden Freighter",
              class: "hauler",
              sections: [{ id: "hull", internals: 400, facets: [] }],
              components: [],
              logistics: {
                dry_mass_t: 240,
                berths: 4,
                occupant_allowance_kg: 100,
                payload_ceiling_kg: 80000,
                stowage: {
                  cargo: { limits: { "si.mass_kg": 85000 } },
                  provisions: { limits: { "si.mass_kg": 480 } },
                },
              },
              interior: {
                space: "airlock",
                store: "bridge",
                berths_slot: { id: "berths", maximum_items: 2 },
                rooms: [
                  { id: "airlock", name: "Airlock", kind: "walkable" },
                  { id: "corridor", name: "Corridor", kind: "walkable" },
                  { id: "bridge", name: "Bridge", kind: "walkable" },
                  { id: "engine", name: "Engineering", kind: "walkable" },
                  { id: "bay_aft", name: "Aft Bay", kind: "bay" },
                  { id: "bay_side", name: "Side Bay", kind: "bay" },
                ],
                exits: [
                  { from: "airlock", to: "corridor", names: ["Corridor;c", "Airlock;a"] },
                  { from: "corridor", to: "bridge", names: ["Bridge;a", "Corridor;c"] },
                ],
                gauges: {
                  cargo: ["corridor", "bay_aft"],
                  ghost_fuel: ["bridge"],
                },
                bays: [
                  {
                    room: "bay_aft",
                    slot: { id: "berths", maximum_items: 6 },
                    egress: { x_cm: 12000, y_cm: -15000, heading_mdeg: -90000 },
                  },
                ],
              },
            },
          },
        },
      };

      const siBefore = analyzeShipInteriorResilience(dirtyFreighterDoc);
      expect(siBefore.audit.walkableRoomCount).toBe(siSec.beforeHeal.walkableRoomCount);
      expect(siBefore.audit.reachableWalkableCount).toBe(
        siSec.beforeHeal.reachableWalkableCount,
      );
      expect(siBefore.maxHopsFromAirlock).toBe(siSec.beforeHeal.maxHopsFromAirlock);
      expect(siBefore.avgHopsFromAirlock).toBe(siSec.beforeHeal.avgHopsFromAirlock);
      expect(siBefore.farthestRoomId).toBe(siSec.beforeHeal.farthestRoomId);
      expect(siBefore.chokePointRoomIds).toEqual(siSec.beforeHeal.chokePointRoomIds);
      expect(siBefore.deadEndRoomIds).toEqual(siSec.beforeHeal.deadEndRoomIds);
      expect(siBefore.storeRoomIssueCount).toBe(siSec.beforeHeal.storeRoomIssueCount);
      expect(siBefore.bayConfigIssueCount).toBe(siSec.beforeHeal.bayConfigIssueCount);
      expect(siBefore.gaugeIssueCount).toBe(siSec.beforeHeal.gaugeIssueCount);
      expect(siBefore.aliasCollisionCount).toBe(siSec.beforeHeal.aliasCollisionCount);
      expect(siBefore.payloadOverCeiling).toBe(siSec.beforeHeal.payloadOverCeiling);
      expect(siBefore.audit.errorCount).toBe(siSec.beforeHeal.errorCount);
      expect(siBefore.audit.warningCount).toBe(siSec.beforeHeal.warningCount);
      expect(siBefore.resilienceScore).toBe(siSec.beforeHeal.resilienceScore);
      expect(siBefore.resilienceGrade).toBe(siSec.beforeHeal.resilienceGrade);

      const siHeal = healShipInteriorFull(dirtyFreighterDoc);
      expect(siHeal.healed).toBe(true);
      expect(siHeal.baseFixes).toBe(siSec.afterHeal.baseFixes);
      expect(siHeal.payloadCeilingRaised).toBe(siSec.afterHeal.payloadCeilingRaised);
      expect(siHeal.storeRoomFixed).toBe(siSec.afterHeal.storeRoomFixed);
      expect(siHeal.aliasesFixed).toBe(siSec.afterHeal.aliasesFixed);
      expect(siHeal.baysFixed).toBe(siSec.afterHeal.baysFixed);
      expect(siHeal.totalFixes).toBe(siSec.afterHeal.totalFixes);

      const siAfter = analyzeShipInteriorResilience(siHeal.doc);
      expect(siAfter.audit.reachableWalkableCount).toBe(
        siSec.afterHeal.reachableWalkableCountAfter,
      );
      expect(siAfter.maxHopsFromAirlock).toBe(siSec.afterHeal.maxHopsFromAirlockAfter);
      expect(siAfter.avgHopsFromAirlock).toBe(siSec.afterHeal.avgHopsFromAirlockAfter);
      expect(siAfter.farthestRoomId).toBe(siSec.afterHeal.farthestRoomIdAfter);
      expect(siAfter.chokePointRoomIds).toEqual(siSec.afterHeal.chokePointRoomIdsAfter);
      expect(siAfter.deadEndRoomIds).toEqual(siSec.afterHeal.deadEndRoomIdsAfter);
      expect(siAfter.audit.storeRoomId).toBe(siSec.afterHeal.storeRoomIdAfter);
      expect(siAfter.audit.payloadCeilingKg).toBe(siSec.afterHeal.payloadCeilingKgAfter);
      const healedUnitDef = (
        siHeal.doc as {
          entries: {
            "tacsim.unit.golden_freighter": {
              def: {
                interior: {
                  bays: Array<{ room: string; egress: { heading_mdeg: number } }>;
                };
              };
            };
          };
        }
      ).entries["tacsim.unit.golden_freighter"].def;
      expect(healedUnitDef.interior.bays).toHaveLength(siSec.afterHeal.bayCountAfter);
      expect(healedUnitDef.interior.bays[0]?.egress.heading_mdeg).toBe(
        siSec.afterHeal.bayAftHeadingAfter,
      );
      expect(siAfter.audit.errorCount).toBe(siSec.afterHeal.errorCountAfter);
      expect(siAfter.audit.warningCount).toBe(siSec.afterHeal.warningCountAfter);
      expect(siAfter.resilienceScore).toBe(siSec.afterHeal.resilienceScoreAfter);
      expect(siAfter.resilienceGrade).toBe(siSec.afterHeal.resilienceGradeAfter);
      expect(healShipInteriorFull(siHeal.doc).healed).toBe(siSec.afterHeal.secondRunHealed);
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
      expect(paBefore.readinessGrade).toBe(paSec.beforeOptimize.readinessGrade);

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
      expect(paAfter.readinessGrade).toBe(paSec.afterOptimize.readinessGradeAfter);
      expect(optimizeStationPortAccess(paOpt.doc, paBpAfter, paCat).optimized).toBe(
        paSec.afterOptimize.secondRunOptimized,
      );
    }

    // Workspace PR Release-Prep Auditor & 1-Click Latched Version-Bump Cascade (engine #78)
    {
      const wpSec = FIXTURE.workspacePrReleasePrepAndVersionCascade;
      const wpCatalog = [
        { id: "neighborhood.ceres_freeport", repo_path: "world/neighborhood.ceres_freeport.json", version: 4 },
        { id: "tacsim.cast.ceres_freeport", repo_path: "cast/ceres_freeport.json", version: 2 },
      ];
      const wpFiles = [
        {
          id: "neighborhood.ceres_freeport",
          repoPath: "world/neighborhood.ceres_freeport.json",
          baselineDoc: {
            manifest: { id: "neighborhood.ceres_freeport", version: 4, requires: [] },
            entries: {
              "room.c01": { kind: "room", def: { name: "Berth" } },
              "room.c99_old": { kind: "room", def: { name: "Old" } },
            },
          } as JsonValue,
          currentDoc: {
            manifest: { id: "neighborhood.ceres_freeport", version: 4, digest: "olddigest", requires: [] },
            entries: {
              "room.c01": { kind: "room", def: { name: "Berth Gallery" } },
            },
          } as JsonValue,
          checked: true,
          digest: "olddigest",
          refusals: [],
          cascade: false,
          latchedVersion: 4,
          preserveHistorical: false,
        },
        {
          id: "tacsim.cast.ceres_freeport",
          repoPath: "cast/ceres_freeport.json",
          baselineDoc: {
            manifest: {
              id: "tacsim.cast.ceres_freeport",
              version: 2,
              requires: [{ id: "neighborhood.ceres_freeport", version: 4 }],
            },
            entries: { "npc.oduya": { def: { name: "Oduya" } } },
          } as JsonValue,
          currentDoc: {
            manifest: {
              id: "tacsim.cast.ceres_freeport",
              version: 3,
              requires: [{ id: "neighborhood.ceres_freeport", version: 4 }],
            },
            entries: { "npc.oduya": { def: { name: "Oduya" } } },
          } as JsonValue,
          checked: true,
          digest: "castdigest",
          refusals: [],
          cascade: false,
          latchedVersion: 2,
          preserveHistorical: false,
        },
        {
          id: "tacsim.pack.untouched",
          repoPath: "units/untouched.json",
          baselineDoc: {
            manifest: { id: "tacsim.pack.untouched", version: 1, requires: [] },
            entries: {},
          } as JsonValue,
          currentDoc: {
            manifest: { id: "tacsim.pack.untouched", version: 1, requires: [] },
            entries: {},
          } as JsonValue,
          checked: true,
          digest: "noopdigest",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ];

      const wpBefore = analyzeWorkspaceReleasePrep(wpFiles, wpCatalog);
      expect(wpBefore.latchedNeedsBumpIds).toEqual(wpSec.beforePrep.latchedNeedsBumpIds);
      expect(wpBefore.latchedNeedsSnapshotIds).toEqual(
        wpSec.beforePrep.latchedNeedsSnapshotIds,
      );
      expect(wpBefore.projectedDriftedPinCount).toBe(
        wpSec.beforePrep.projectedDriftedPinCount,
      );
      expect(wpBefore.projectedDriftedPackIds).toEqual(
        wpSec.beforePrep.projectedDriftedPackIds,
      );
      expect(wpBefore.unchangedPrunableIds).toEqual(wpSec.beforePrep.unchangedPrunableIds);
      expect(wpBefore.breakingRemovalFileIds).toEqual(
        wpSec.beforePrep.breakingRemovalFileIds,
      );
      expect(wpBefore.breakingRemovedEntriesCount).toBe(
        wpSec.beforePrep.breakingRemovedEntriesCount,
      );
      expect(wpBefore.prepScore).toBe(wpSec.beforePrep.prepScore);
      expect(wpBefore.prepGrade).toBe(wpSec.beforePrep.prepGrade);
      expect(wpBefore.needsAutoPrep).toBe(wpSec.beforePrep.needsAutoPrep);

      const wpRes = prepareWorkspaceForPr(wpFiles, wpCatalog);
      expect(wpRes.prepared).toBe(true);
      expect(wpRes.prunedIds).toEqual(wpSec.afterPrep.prunedIds);
      expect(wpRes.bumpedVersions).toHaveLength(wpSec.afterPrep.bumpedCount);
      expect(wpRes.bumpedVersions[0]?.id).toBe(wpSec.afterPrep.bumpedPackId);
      expect(wpRes.bumpedVersions[0]?.fromVersion).toBe(wpSec.afterPrep.bumpedFromVersion);
      expect(wpRes.bumpedVersions[0]?.toVersion).toBe(wpSec.afterPrep.bumpedToVersion);
      expect(wpRes.snapshotsEnabledIds).toEqual(wpSec.afterPrep.snapshotsEnabledIds);
      expect(wpRes.pinsSyncedCount).toBe(wpSec.afterPrep.pinsSyncedCount);
      expect(wpRes.pinsSyncedFileIds).toEqual(wpSec.afterPrep.pinsSyncedFileIds);
      expect(wpRes.totalActions).toBe(wpSec.afterPrep.totalActions);
      expect(wpRes.files).toHaveLength(wpSec.afterPrep.remainingFileCountAfter);

      const ceresAfterDoc = wpRes.files.find((f) => f.id === "neighborhood.ceres_freeport")
        ?.currentDoc as { manifest: { version: number; digest?: string } };
      expect(ceresAfterDoc.manifest.version).toBe(wpSec.afterPrep.ceresVersionAfter);
      expect(ceresAfterDoc.manifest.digest).toBeUndefined();
      const castAfterDoc = wpRes.files.find((f) => f.id === "tacsim.cast.ceres_freeport")
        ?.currentDoc as { manifest: { requires: Array<{ id: string; version: number }> } };
      expect(castAfterDoc.manifest.requires[0]?.version).toBe(
        wpSec.afterPrep.castCeresPinAfter,
      );

      const wpAfter = analyzeWorkspaceReleasePrep(wpRes.files, wpCatalog);
      expect(wpAfter.latchedNeedsBumpIds).toHaveLength(
        wpSec.afterPrep.latchedNeedsBumpCountAfter,
      );
      expect(wpAfter.latchedNeedsSnapshotIds).toHaveLength(
        wpSec.afterPrep.latchedNeedsSnapshotCountAfter,
      );
      expect(wpAfter.projectedDriftedPinCount).toBe(
        wpSec.afterPrep.projectedDriftedPinCountAfter,
      );
      expect(wpAfter.unchangedPrunableIds).toHaveLength(
        wpSec.afterPrep.unchangedPrunableCountAfter,
      );
      expect(wpAfter.breakingRemovalFileIds).toHaveLength(
        wpSec.afterPrep.breakingRemovalFileCountAfter,
      );
      expect(wpAfter.prepScore).toBe(wpSec.afterPrep.prepScoreAfter);
      expect(wpAfter.prepGrade).toBe(wpSec.afterPrep.prepGradeAfter);
      expect(wpAfter.needsAutoPrep).toBe(wpSec.afterPrep.needsAutoPrepAfter);
      expect(prepareWorkspaceForPr(wpRes.files, wpCatalog).prepared).toBe(
        wpSec.afterPrep.secondRunPrepared,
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
      expect(lvSpriteBefore.grade).toBe(lvSec.spriteBefore.grade);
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

      const lvSpriteHeal = healLookVisualQuality(lvSpriteDoc, lvModels);
      expect(lvSpriteHeal.changed).toBe(lvSec.spriteAfter.changed);
      expect(lvSpriteHeal.totalFixes).toBe(lvSec.spriteAfter.totalFixes);
      expect(lvSpriteHeal.modelRepaired).toBe(lvSec.spriteAfter.modelRepaired);
      expect(lvSpriteHeal.modelSizeSnapped).toBe(lvSec.spriteAfter.modelSizeSnapped);
      expect(lvSpriteHeal.dollCentered).toBe(lvSec.spriteAfter.dollCentered);
      expect(lvSpriteHeal.dollMirrored).toBe(lvSec.spriteAfter.dollMirrored);
      expect(lvSpriteHeal.unknownGlyphsRegistered).toBe(
        lvSec.spriteAfter.unknownGlyphsRegistered,
      );
      expect(lvSpriteHeal.emptyFacingsRepaired).toBe(lvSec.spriteAfter.emptyFacingsRepaired);
      expect(lvSpriteHeal.missingFacingsSeeded).toBe(lvSec.spriteAfter.missingFacingsSeeded);
      expect(lvSpriteHeal.spriteFramesCentered).toBe(lvSec.spriteAfter.spriteFramesCentered);
      expect(lvSpriteHeal.teamLiveryBoosted).toBe(lvSec.spriteAfter.teamLiveryBoosted);
      expect(lvSpriteHeal.contrastEnhanced).toBe(lvSec.spriteAfter.contrastEnhanced);
      const lvHealedObj = lvSpriteHeal.doc as {
        doll: { rows: string[] };
        sprites: {
          anchor: [number, number];
          facings: { front: { muzzles: { cannon: [number, number] } } };
        };
      };
      expect(lvHealedObj.sprites.facings.front.muzzles.cannon).toEqual([
        lvSec.spriteAfter.frontMuzzleX,
        lvSec.spriteAfter.frontMuzzleY,
      ]);
      expect(lvHealedObj.sprites.anchor).toEqual([
        lvSec.spriteAfter.anchorX,
        lvSec.spriteAfter.anchorY,
      ]);
      expect(lvHealedObj.doll.rows[0]).toBe(lvSec.spriteAfter.dollRow0);
      const lvSpriteAfter = analyzeLookVisualReadiness(lvSpriteHeal.doc, lvModels);
      expect(lvSpriteAfter.readinessScore).toBe(lvSec.spriteAfter.readinessScoreAfter);
      expect(lvSpriteAfter.grade).toBe(lvSec.spriteAfter.gradeAfter);
      expect(lvSpriteAfter.readyForRelease).toBe(lvSec.spriteAfter.readyForReleaseAfter);
      expect(lvSpriteAfter.autoFixableCount).toBe(lvSec.spriteAfter.autoFixableCountAfter);
      expect(healLookVisualQuality(lvSpriteHeal.doc, lvModels).changed).toBe(
        lvSec.spriteAfter.secondRunChanged,
      );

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
      expect(lvModelBefore.grade).toBe(lvSec.modelOnlyBefore.grade);
      expect(lvModelBefore.readyForRelease).toBe(lvSec.modelOnlyBefore.readyForRelease);
      expect(lvModelBefore.autoFixableCount).toBe(lvSec.modelOnlyBefore.autoFixableCount);
      const lvModelHeal = healLookVisualQuality(lvModelOnlyDoc, lvModels);
      expect(lvModelHeal.changed).toBe(lvSec.modelOnlyAfter.changed);
      expect(lvModelHeal.totalFixes).toBe(lvSec.modelOnlyAfter.totalFixes);
      expect(lvModelHeal.modelRepaired).toBe(lvSec.modelOnlyAfter.modelRepaired);
      expect(lvModelHeal.modelSizeSnapped).toBe(lvSec.modelOnlyAfter.modelSizeSnapped);
      const lvModelObj = lvModelHeal.doc as { model: string; size_cm: [number, number] };
      expect(lvModelObj.model).toBe(lvSec.modelOnlyAfter.modelAfter);
      expect(lvModelObj.size_cm).toEqual([
        lvSec.modelOnlyAfter.sizeWidthAfter,
        lvSec.modelOnlyAfter.sizeHeightAfter,
      ]);
      const lvModelAfter = analyzeLookVisualReadiness(lvModelHeal.doc, lvModels);
      expect(lvModelAfter.readinessScore).toBe(lvSec.modelOnlyAfter.readinessScoreAfter);
      expect(lvModelAfter.grade).toBe(lvSec.modelOnlyAfter.gradeAfter);
      expect(lvModelAfter.readyForRelease).toBe(lvSec.modelOnlyAfter.readyForReleaseAfter);
      expect(healLookVisualQuality(lvModelHeal.doc, lvModels).changed).toBe(
        lvSec.modelOnlyAfter.secondRunChanged,
      );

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
      const lvLcHeal = healLookVisualQuality(lvLowContrastDoc, lvModels);
      expect(lvLcHeal.changed).toBe(lvSec.lowContrastAfter.changed);
      expect(lvLcHeal.totalFixes).toBe(lvSec.lowContrastAfter.totalFixes);
      expect(lvLcHeal.contrastEnhanced).toBe(lvSec.lowContrastAfter.contrastEnhanced);
      expect(lvLcHeal.teamLiveryBoosted).toBe(lvSec.lowContrastAfter.teamLiveryBoosted);
      const lvLcAfter = analyzeLookVisualReadiness(lvLcHeal.doc, lvModels);
      expect(lvLcAfter.audit.luminanceSpan).toBe(lvSec.lowContrastAfter.luminanceSpanAfter);
      expect(lvLcAfter.readinessScore).toBe(lvSec.lowContrastAfter.readinessScoreAfter);
      expect(lvLcAfter.autoFixableCount).toBe(lvSec.lowContrastAfter.autoFixableCountAfter);
      expect(healLookVisualQuality(lvLcHeal.doc, lvModels).changed).toBe(
        lvSec.lowContrastAfter.secondRunChanged,
      );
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
      expect(wcTariffBefore.grade).toBe(wcSec.tariffBefore.grade);
      expect(wcTariffBefore.readyForRelease).toBe(wcSec.tariffBefore.readyForRelease);

      const wcTariffHeal = healWorkshopTariffCompliance(wcBrokenTariff);
      expect(wcTariffHeal.changed).toBe(wcSec.tariffAfter.changed);
      expect(wcTariffHeal.totalFixes).toBe(wcSec.tariffAfter.totalFixes);
      expect(wcTariffHeal.versionFixed).toBe(wcSec.tariffAfter.versionFixed);
      expect(wcTariffHeal.missingFieldsAdded).toBe(wcSec.tariffAfter.missingFieldsAdded);
      expect(wcTariffHeal.ratesRepaired).toBe(wcSec.tariffAfter.ratesRepaired);
      expect(wcTariffHeal.multiplierBandFixed).toBe(wcSec.tariffAfter.multiplierBandFixed);
      expect(wcTariffHeal.bayCeilingClamped).toBe(wcSec.tariffAfter.bayCeilingClamped);
      const wcTariffAfter = analyzeWorkshopTariffReadiness(wcTariffHeal.doc);
      expect(wcTariffAfter.audit.maxMultPermille).toBe(wcSec.tariffAfter.maxMultAfter);
      expect(wcTariffAfter.bayCeilingHeadroomCr).toBe(
        wcSec.tariffAfter.bayCeilingHeadroomCrAfter,
      );
      expect(wcTariffAfter.bayCeilingUtilizationPct).toBe(
        wcSec.tariffAfter.bayCeilingUtilizationPctAfter,
      );
      expect(wcTariffAfter.readinessScore).toBe(wcSec.tariffAfter.readinessScoreAfter);
      expect(wcTariffAfter.grade).toBe(wcSec.tariffAfter.gradeAfter);
      expect(wcTariffAfter.readyForRelease).toBe(wcSec.tariffAfter.readyForReleaseAfter);
      expect(wcTariffAfter.autoFixableCount).toBe(wcSec.tariffAfter.autoFixableCountAfter);
      expect(healWorkshopTariffCompliance(wcTariffHeal.doc).changed).toBe(
        wcSec.tariffAfter.secondRunChanged,
      );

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
      expect(wcCabBefore.grade).toBe(wcSec.cabBefore.grade);
      expect(wcCabBefore.readyForRelease).toBe(wcSec.cabBefore.readyForRelease);

      const wcCabHeal = healCabTemplatesFull(wcBrokenCab, wcUnits);
      expect(wcCabHeal.changed).toBe(wcSec.cabAfter.changed);
      expect(wcCabHeal.totalFixes).toBe(wcSec.cabAfter.totalFixes);
      expect(wcCabHeal.versionFixed).toBe(wcSec.cabAfter.versionFixed);
      expect(wcCabHeal.unknownClassesRemoved).toBe(wcSec.cabAfter.unknownClassesRemoved);
      expect(wcCabHeal.migratedFromUnknown).toBe(wcSec.cabAfter.migratedFromUnknown);
      expect(wcCabHeal.templatesSynthesized).toBe(wcSec.cabAfter.templatesSynthesized);
      expect(wcCabHeal.duplicatesRemoved).toBe(wcSec.cabAfter.duplicatesRemoved);
      expect(wcCabHeal.misclassifiedReassigned).toBe(wcSec.cabAfter.misclassifiedReassigned);
      expect(wcCabHeal.uncoveredAssigned).toBe(wcSec.cabAfter.uncoveredAssigned);
      expect(wcCabHeal.payloadCeilingsRaised).toBe(wcSec.cabAfter.payloadCeilingsRaised);
      expect(wcCabHeal.interiorsSeeded).toBe(wcSec.cabAfter.interiorsSeeded);
      expect(wcCabHeal.anchorsRepaired).toBe(wcSec.cabAfter.anchorsRepaired);
      const wcHealedCabObj = wcCabHeal.doc as {
        templates: {
          armour_cab: { applies: string[]; logistics: { payload_ceiling_kg: number } };
          walker_cab: { applies: string[] };
        };
      };
      expect(wcHealedCabObj.templates.armour_cab.applies).toEqual(wcSec.cabAfter.armourAppliesAfter);
      expect(wcHealedCabObj.templates.walker_cab.applies).toEqual(wcSec.cabAfter.walkerAppliesAfter);
      expect(wcHealedCabObj.templates.armour_cab.logistics.payload_ceiling_kg).toBe(
        wcSec.cabAfter.armourPayloadAfter,
      );
      const wcCabAfter = analyzeCabTemplatesReadiness(wcCabHeal.doc, wcUnits);
      expect(wcCabAfter.fleetCoveragePct).toBe(wcSec.cabAfter.fleetCoveragePctAfter);
      expect(wcCabAfter.minCargoMarginKg).toBe(wcSec.cabAfter.minCargoMarginKgAfter);
      expect(wcCabAfter.readinessScore).toBe(wcSec.cabAfter.readinessScoreAfter);
      expect(wcCabAfter.grade).toBe(wcSec.cabAfter.gradeAfter);
      expect(wcCabAfter.readyForRelease).toBe(wcSec.cabAfter.readyForReleaseAfter);
      expect(wcCabAfter.autoFixableCount).toBe(wcSec.cabAfter.autoFixableCountAfter);
      expect(healCabTemplatesFull(wcCabHeal.doc, wcUnits).changed).toBe(
        wcSec.cabAfter.secondRunChanged,
      );
    }

    // Shipyard Hull Layup Fleet Coverage & Slipway Readiness + 1-Click Full Fleet Healer (engine #81)
    {
      const hlSec = FIXTURE.hullLayupFleetReadinessAndHealer;
      const hlUnits: UnitCatalogEntry[] = [
        { pack_id: "tacsim.pack.dray", repo_path: "units/dray.json", unit_id: "tacsim.unit.dray", label: "Dray", class: "hauler", is_ship: true, total_armor: 570, total_internals: 1250, section_count: 3, weapon_count: 0, interior_room_count: 7, dry_mass_t: 240 },
        { pack_id: "tacsim.pack.biped_mk1", repo_path: "units/biped_mk1.json", unit_id: "tacsim.unit.biped_mk1", label: "Biped Mk1", class: "walker", is_ship: false, total_armor: 320, total_internals: 180, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 54 },
        { pack_id: "tacsim.pack.heavy_mk2", repo_path: "units/heavy_mk2.json", unit_id: "tacsim.unit.heavy_mk2", label: "Heavy Mk2", class: "vehicle", is_ship: false, total_armor: 600, total_internals: 300, section_count: 4, weapon_count: 3, interior_room_count: 2, dry_mass_t: 65 },
        { pack_id: "tacsim.pack.tv_prospector", repo_path: "units/tv_prospector.json", unit_id: "tacsim.unit.tv_prospector", label: "Prospector", class: "vehicle", is_ship: false, total_armor: 120, total_internals: 80, section_count: 3, weapon_count: 0, interior_room_count: 1, dry_mass_t: 8 },
        { pack_id: "tacsim.pack.corvette", repo_path: "units/corvette.json", unit_id: "tacsim.unit.corvette", label: "Corvette", class: "capital", is_ship: true, total_armor: 2000, total_internals: 1600, section_count: 5, weapon_count: 4, interior_room_count: 8, dry_mass_t: 600 },
        { pack_id: "tacsim.pack.drone_mk1", repo_path: "units/drone_mk1.json", unit_id: "tacsim.unit.drone_mk1", label: "Drone", class: "drone", is_ship: false, total_armor: 40, total_internals: 20, section_count: 1, weapon_count: 1, interior_room_count: 0, dry_mass_t: 4 },
      ];
      const hlGoods: GoodCatalogEntry[] = [
        { id: "structural_alloys", label: "Structural Alloys", family: "refined", class: "bulk", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 450 },
        { id: "industrial_parts", label: "Industrial Parts", family: "manufactured", class: "bulk", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 520 },
      ];
      const hlDoc: JsonValue = {
        manifest: { id: "tacsim.industry.hulls", version: 3 },
        entries: {
          dray: {
            kind: "recipe",
            def: {
              label: "Dray hull",
              output_lots: "pooled",
              inputs: [
                { commodity: "structural_alloys", units: 300 },
                { commodity: "industrial_parts", units: 10 },
              ],
              outputs: [{ commodity: "tacsim.hull_kit.wrong", units: 2 }],
              requires: ["tacsim.yard", "tacsim.yard.heavy"],
              work_units: 48,
            },
          },
          biped_mk1: {
            kind: "recipe",
            def: {
              label: "Mk1 biped hull",
              output_lots: "each",
              inputs: [
                { commodity: "structural_alloys", units: 34 },
                { commodity: "industrial_parts", units: 15 },
              ],
              outputs: [{ commodity: "tacsim.hull_kit.biped_mk1", units: 1 }],
              requires: ["tacsim.yard", "tacsim.yard.heavy"],
              work_units: 72,
            },
          },
          ghost_hull: {
            kind: "recipe",
            def: {
              label: "Ghost hull",
              output_lots: "each",
              inputs: [
                { commodity: "structural_alloys", units: 20 },
                { commodity: "industrial_parts", units: 7 },
              ],
              outputs: [{ commodity: "tacsim.hull_kit.ghost_hull", units: 1 }],
              requires: ["tacsim.yard", "tacsim.yard.heavy"],
              work_units: 48,
            },
          },
        },
      };

      const hlBefore = analyzeHullLayupReadiness(hlDoc, hlUnits, hlGoods, 2, 1);
      expect(hlBefore.eligibleFleetUnitIds).toEqual(hlSec.beforeHeal.eligibleFleetUnitIds);
      expect(hlBefore.uncoveredUnitIds).toEqual(hlSec.beforeHeal.uncoveredUnitIds);
      expect(hlBefore.orphanHullEntryIds).toEqual(hlSec.beforeHeal.orphanHullEntryIds);
      expect(hlBefore.fleetCoveragePct).toBe(hlSec.beforeHeal.fleetCoveragePct);
      expect(hlBefore.audit.errorCount).toBe(hlSec.beforeHeal.errorCount);
      expect(hlBefore.audit.warningCount).toBe(hlSec.beforeHeal.warningCount);
      expect(hlBefore.bomFindingsCount).toBe(hlSec.beforeHeal.bomFindingsCount);
      expect(hlBefore.autoFixableCount).toBe(hlSec.beforeHeal.autoFixableCount);
      expect(hlBefore.readinessScore).toBe(hlSec.beforeHeal.readinessScore);
      expect(hlBefore.grade).toBe(hlSec.beforeHeal.grade);
      expect(hlBefore.readyForRelease).toBe(hlSec.beforeHeal.readyForRelease);

      const hlHeal = healHullLayupFleetPack(hlDoc, hlUnits, hlGoods);
      expect(hlHeal.changed).toBe(hlSec.afterHeal.changed);
      expect(hlHeal.totalFixes).toBe(hlSec.afterHeal.totalFixes);
      expect(hlHeal.bomFixes).toBe(hlSec.afterHeal.bomFixes);
      expect(hlHeal.prunedOrphanIds).toEqual(hlSec.afterHeal.prunedOrphanIds);
      expect(hlHeal.synthesizedEntryIds).toEqual(hlSec.afterHeal.synthesizedEntryIds);

      const hlAfter = analyzeHullLayupReadiness(hlHeal.doc, hlUnits, hlGoods, 2, 1);
      expect(hlAfter.audit.hullCount).toBe(hlSec.afterHeal.hullCountAfter);
      expect(hlAfter.audit.lightHullCount).toBe(hlSec.afterHeal.lightHullCountAfter);
      expect(hlAfter.audit.heavyHullCount).toBe(hlSec.afterHeal.heavyHullCountAfter);
      expect(hlAfter.fleetCoveragePct).toBe(hlSec.afterHeal.fleetCoveragePctAfter);
      expect(hlAfter.stdSlipwayUtilizationPct).toBe(hlSec.afterHeal.stdSlipwayUtilizationPctAfter);
      expect(hlAfter.heavySlipwayUtilizationPct).toBe(
        hlSec.afterHeal.heavySlipwayUtilizationPctAfter,
      );
      const heavyRow = hlAfter.audit.rows.find((r) => r.entryId === "heavy_mk2")!;
      expect(heavyRow.alloysT).toBe(hlSec.afterHeal.heavyMk2AlloysAfter);
      expect(heavyRow.fittingsT).toBe(hlSec.afterHeal.heavyMk2FittingsAfter);
      expect(heavyRow.workUnits).toBe(hlSec.afterHeal.heavyMk2WorkUnitsAfter);
      const prospRow = hlAfter.audit.rows.find((r) => r.entryId === "tv_prospector")!;
      expect(prospRow.alloysT).toBe(hlSec.afterHeal.prospectorAlloysAfter);
      expect(prospRow.fittingsT).toBe(hlSec.afterHeal.prospectorFittingsAfter);
      expect(prospRow.workUnits).toBe(hlSec.afterHeal.prospectorWorkUnitsAfter);
      expect(hlAfter.readinessScore).toBe(hlSec.afterHeal.readinessScoreAfter);
      expect(hlAfter.grade).toBe(hlSec.afterHeal.gradeAfter);
      expect(hlAfter.readyForRelease).toBe(hlSec.afterHeal.readyForReleaseAfter);
      expect(hlAfter.autoFixableCount).toBe(hlSec.afterHeal.autoFixableCountAfter);
      expect(healHullLayupFleetPack(hlHeal.doc, hlUnits, hlGoods).changed).toBe(
        hlSec.afterHeal.secondRunChanged,
      );
    }

    // Ground Weapon Pack Arsenal Readiness & 1-Click Full Compliance Healer (engine #82)
    {
      const gwSec = FIXTURE.groundWeaponArsenalReadinessAndHealer;
      const gwDoc: JsonValue = {
        manifest: {
          id: "tacsim.pack.arsenal_mix",
          version: 1,
          kind: "rules_definition",
          requires: [],
        },
        entries: {
          "tacsim.weapon.hot_laser": {
            kind: "weapon",
            def: {
              label: "Overcharged Pulse Laser",
              delivery: "beam",
              bands: [
                { max_range_cm: 240000, dispersion_mrad: 0 },
                { max_range_cm: 120000, dispersion_mrad: 5 },
              ],
              cycle_ms: 2000,
              ammunition: "tacsim.ammunition.ghost_cell",
              burst_rounds: 2,
              muzzle_speed_cms: 50000,
              heat_per_shot: 40,
              automatic_defence: true,
            },
          },
          "tacsim.weapon.field_autocannon": {
            kind: "weapon",
            def: {
              label: "30 mm Field Autocannon",
              delivery: "direct",
              bands: [
                { max_range_cm: 150000, dispersion_mrad: 4 },
                { max_range_cm: 250000, dispersion_mrad: 8 },
              ],
              cycle_ms: 5000,
              ammunition: "tacsim.ammunition.ap_30",
              burst_rounds: 4,
              muzzle_speed_cms: 90000,
              heat_per_shot: 20,
            },
          },
          "tacsim.ammunition.custom_slug": {
            kind: "ammunition",
            def: { label: "Custom Slug", damage: 40 },
          },
          "tacsim.weapon.custom_rail": {
            kind: "weapon",
            def: {
              label: "Custom Rail",
              delivery: "direct",
              bands: [{ max_range_cm: 200000, dispersion_mrad: 3 }],
              cycle_ms: 10000,
              ammunition: "tacsim.ammunition.custom_slug",
              burst_rounds: 1,
              muzzle_speed_cms: 150000,
              heat_per_shot: 10,
            },
          },
        },
      };

      const gwBefore = analyzeGroundWeaponPackReadiness(gwDoc);
      expect(gwBefore.isWeaponPack).toBe(gwSec.beforeHeal.isWeaponPack);
      expect(gwBefore.weaponCount).toBe(gwSec.beforeHeal.weaponCount);
      expect(gwBefore.directCount).toBe(gwSec.beforeHeal.directCount);
      expect(gwBefore.beamCount).toBe(gwSec.beforeHeal.beamCount);
      expect(gwBefore.sustainableCount).toBe(gwSec.beforeHeal.sustainableCount);
      expect(gwBefore.maxArsenalRangeM).toBe(gwSec.beforeHeal.maxArsenalRangeM);
      expect(gwBefore.weaponErrorCount).toBe(gwSec.beforeHeal.weaponErrorCount);
      expect(gwBefore.weaponWarningCount).toBe(gwSec.beforeHeal.weaponWarningCount);
      expect(gwBefore.unknownAmmoWeaponIds).toEqual(gwSec.beforeHeal.unknownAmmoWeaponIds);
      expect(gwBefore.missingAmmoPackRequires).toEqual(gwSec.beforeHeal.missingAmmoPackRequires);
      expect(gwBefore.overheatingWeaponIds).toEqual(gwSec.beforeHeal.overheatingWeaponIds);
      expect(gwBefore.autoFixableCount).toBe(gwSec.beforeHeal.autoFixableCount);
      expect(gwBefore.readinessScore).toBe(gwSec.beforeHeal.readinessScore);
      expect(gwBefore.grade).toBe(gwSec.beforeHeal.grade);
      expect(gwBefore.readyForRelease).toBe(gwSec.beforeHeal.readyForRelease);

      const gwHeal = healGroundWeaponPack(gwDoc);
      expect(gwHeal.changed).toBe(gwSec.afterHeal.changed);
      expect(gwHeal.totalFixes).toBe(gwSec.afterHeal.totalFixes);
      expect(gwHeal.boundsFixed).toBe(gwSec.afterHeal.boundsFixed);
      expect(gwHeal.overheatClamped).toBe(gwSec.afterHeal.overheatClamped);
      expect(gwHeal.ammoRefsRepaired).toBe(gwSec.afterHeal.ammoRefsRepaired);
      expect(gwHeal.ammoRequiresAdded).toEqual(gwSec.afterHeal.ammoRequiresAdded);

      const gwEntries = (gwHeal.doc as {
        entries: {
          "tacsim.weapon.hot_laser": { def: { ammunition: string; heat_per_shot: number; cycle_ms: number } };
          "tacsim.weapon.field_autocannon": { def: { heat_per_shot: number } };
        };
      }).entries;
      expect(gwEntries["tacsim.weapon.hot_laser"].def.ammunition).toBe(
        gwSec.afterHeal.hotLaserAmmoAfter,
      );
      expect(gwEntries["tacsim.weapon.hot_laser"].def.heat_per_shot).toBe(
        gwSec.afterHeal.hotLaserHeatAfter,
      );
      expect(gwEntries["tacsim.weapon.hot_laser"].def.cycle_ms).toBe(
        gwSec.afterHeal.hotLaserCycleAfter,
      );
      expect(gwEntries["tacsim.weapon.field_autocannon"].def.heat_per_shot).toBe(
        gwSec.afterHeal.autocannonHeatAfter,
      );

      const gwAfter = analyzeGroundWeaponPackReadiness(gwHeal.doc);
      expect(gwAfter.weaponErrorCount).toBe(gwSec.afterHeal.weaponErrorCountAfter);
      expect(gwAfter.weaponWarningCount).toBe(gwSec.afterHeal.weaponWarningCountAfter);
      expect(gwAfter.readinessScore).toBe(gwSec.afterHeal.readinessScoreAfter);
      expect(gwAfter.grade).toBe(gwSec.afterHeal.gradeAfter);
      expect(gwAfter.readyForRelease).toBe(gwSec.afterHeal.readyForReleaseAfter);
      expect(gwAfter.autoFixableCount).toBe(gwSec.afterHeal.autoFixableCountAfter);
      expect(healGroundWeaponPack(gwHeal.doc).changed).toBe(gwSec.afterHeal.secondRunChanged);
    }

    // Space Fit Fleet Readiness Scorecard & 1-Click 6-Stage Pack Healer (engine #83)
    {
      const sfSec = FIXTURE.spaceFitFleetReadinessAndPackHealer;
      const sfUnits: UnitCatalogEntry[] = [
        { pack_id: "tacsim.pack.dray", repo_path: "units/dray.json", unit_id: "tacsim.unit.dray", label: "Dray-class bulk hauler", class: "hauler", is_ship: true, total_armor: 500, total_internals: 1250, section_count: 3, weapon_count: 0, interior_room_count: 7, dry_mass_t: 240 },
        { pack_id: "tacsim.pack.corvette", repo_path: "units/corvette.json", unit_id: "tacsim.unit.corvette", label: "Republic Customs corvette", class: "capital", is_ship: true, total_armor: 1200, total_internals: 1600, section_count: 4, weapon_count: 6, interior_room_count: 8, dry_mass_t: 450 },
        { pack_id: "tacsim.pack.frigate_mk1", repo_path: "units/frigate_mk1.json", unit_id: "tacsim.unit.frigate_mk1", label: "Frontier Frigate Mk1", class: "capital", is_ship: true, total_armor: 1500, total_internals: 2000, section_count: 5, weapon_count: 6, interior_room_count: 9, dry_mass_t: 700 },
        { pack_id: "tacsim.pack.tycho_lifter", repo_path: "units/tycho_lifter.json", unit_id: "tacsim.unit.tycho_lifter", label: "Tycho heavy lifter", class: "hauler", is_ship: true, total_armor: 500, total_internals: 1250, section_count: 3, weapon_count: 0, interior_room_count: 8, dry_mass_t: 600 },
        { pack_id: "tacsim.pack.line_tank", repo_path: "units/line_tank.json", unit_id: "tacsim.unit.line_tank", label: "Line tank", class: "armour", is_ship: false, total_armor: 400, total_internals: 300, section_count: 3, weapon_count: 2, interior_room_count: 0, dry_mass_t: 52 },
      ];
      const sfDoc: JsonValue = {
        manifest: {
          id: "tacsim.pack.space_fits",
          version: 1,
          kind: "rules_definition",
          requires: [],
        },
        entries: {
          "tacsim.space_fit.corvette": {
            kind: "space_fit",
            def: {
              label: "Broken Corvette",
              unit: "tacsim.unit.ghost_hull",
              decoys: 0,
              rcs: {
                trans_dv_mmps_per_frame: 40,
                attitude_rate_mdeg_s_per_frame: 200,
                roll_rate_mdeg_s_per_frame: 240,
                damp_trans_mmps_per_frame: 4,
                damp_attitude_mdeg_s_per_frame: 100,
                damp_roll_mdeg_s_per_frame: 120,
              },
              mounts: [
                { id: "laser_1", mount: "tacsim.space_mount.old_beam", modes: ["offence", "defence"], mode: "offence" },
                { id: "torp_bow", mount: "tacsim.space_mount.twin_tubes", magazine: 0 },
                { id: "rail_spinal", mount: "tacsim.space_mount.spinal_gun", magazine: 24 },
              ],
            },
          },
          "tacsim.space_fit.dray": {
            kind: "space_fit",
            def: {
              label: "Dray bulk hauler",
              unit: "tacsim.unit.dray",
              decoys: 4,
              rcs: {
                trans_dv_mmps_per_frame: 30,
                attitude_rate_mdeg_s_per_frame: 180,
                roll_rate_mdeg_s_per_frame: 240,
                damp_trans_mmps_per_frame: 15,
                damp_attitude_mdeg_s_per_frame: 90,
                damp_roll_mdeg_s_per_frame: 120,
              },
              mounts: [
                { id: "pdc_dorsal", mount: "tacsim.space_mount.legacy_pd", magazine: 2000 },
              ],
            },
          },
        },
      };

      const sfBefore = analyzeSpaceFitPackReadiness(sfDoc, sfUnits);
      expect(sfBefore.isSpaceFitPack).toBe(sfSec.beforeHeal.isSpaceFitPack);
      expect(sfBefore.fitCount).toBe(sfSec.beforeHeal.fitCount);
      expect(sfBefore.warshipCount).toBe(sfSec.beforeHeal.warshipCount);
      expect(sfBefore.haulerCount).toBe(sfSec.beforeHeal.haulerCount);
      expect(sfBefore.unscreenedCount).toBe(sfSec.beforeHeal.unscreenedCount);
      expect(sfBefore.unscreenedFitIds).toEqual(sfSec.beforeHeal.unscreenedFitIds);
      expect(sfBefore.unbalancedRcsFitIds).toEqual(sfSec.beforeHeal.unbalancedRcsFitIds);
      expect(sfBefore.unknownMountRefCount).toBe(sfSec.beforeHeal.unknownMountRefCount);
      expect(sfBefore.unknownMountFitIds).toEqual(sfSec.beforeHeal.unknownMountFitIds);
      expect(sfBefore.unknownUnitRefFitIds).toEqual(sfSec.beforeHeal.unknownUnitRefFitIds);
      expect(sfBefore.missingSpaceMountsRequire).toBe(sfSec.beforeHeal.missingSpaceMountsRequire);
      expect(sfBefore.eligibleShipUnitCount).toBe(sfSec.beforeHeal.eligibleShipUnitCount);
      expect(sfBefore.coveredShipUnitCount).toBe(sfSec.beforeHeal.coveredShipUnitCount);
      expect(sfBefore.uncoveredShipUnitIds).toEqual(sfSec.beforeHeal.uncoveredShipUnitIds);
      expect(sfBefore.fleetCoveragePct).toBe(sfSec.beforeHeal.fleetCoveragePct);
      expect(sfBefore.totalErrors).toBe(sfSec.beforeHeal.totalErrors);
      expect(sfBefore.totalWarnings).toBe(sfSec.beforeHeal.totalWarnings);
      expect(sfBefore.autoFixableCount).toBe(sfSec.beforeHeal.autoFixableCount);
      expect(sfBefore.readinessScore).toBe(sfSec.beforeHeal.readinessScore);
      expect(sfBefore.grade).toBe(sfSec.beforeHeal.grade);
      expect(sfBefore.readyForRelease).toBe(sfSec.beforeHeal.readyForRelease);

      const sfHeal = healSpaceFitPack(sfDoc, sfUnits);
      expect(sfHeal.changed).toBe(sfSec.afterHeal.changed);
      expect(sfHeal.repairedMountRefs).toBe(sfSec.afterHeal.repairedMountRefs);
      expect(sfHeal.repairedUnitRefs).toBe(sfSec.afterHeal.repairedUnitRefs);
      expect(sfHeal.repairedFitFields).toBe(sfSec.afterHeal.repairedFitFields);
      expect(sfHeal.screenedHulls).toBe(sfSec.afterHeal.screenedHulls);
      expect(sfHeal.synthesizedFits).toBe(sfSec.afterHeal.synthesizedFits);
      expect(sfHeal.pinnedManifestRequires).toBe(sfSec.afterHeal.pinnedManifestRequires);
      expect(sfHeal.totalActions).toBe(sfSec.afterHeal.totalActions);

      const sfEntries = (sfHeal.doc as {
        entries: {
          "tacsim.space_fit.corvette": { def: { unit: string; mounts: Array<{ mode?: string }> } };
          "tacsim.space_fit.dray": { def: { mounts: Array<{ id: string }> } };
          "tacsim.space_fit.frigate_mk1": { def: { label: string } };
        };
      }).entries;
      expect(sfEntries["tacsim.space_fit.corvette"].def.unit).toBe(sfSec.afterHeal.corvetteUnitAfter);
      expect(sfEntries["tacsim.space_fit.corvette"].def.mounts[0]!.mode).toBe(
        sfSec.afterHeal.corvetteLaserModeAfter,
      );
      expect(sfEntries["tacsim.space_fit.dray"].def.mounts.length).toBe(
        sfSec.afterHeal.drayMountCountAfter,
      );
      expect(sfEntries["tacsim.space_fit.frigate_mk1"].def.label).toBe(
        sfSec.afterHeal.frigateLabelAfter,
      );

      const sfAfter = analyzeSpaceFitPackReadiness(sfHeal.doc, sfUnits);
      expect(sfAfter.fitCount).toBe(sfSec.afterHeal.fitCountAfter);
      expect(sfAfter.warshipCount).toBe(sfSec.afterHeal.warshipCountAfter);
      expect(sfAfter.haulerCount).toBe(sfSec.afterHeal.haulerCountAfter);
      expect(sfAfter.unscreenedCount).toBe(sfSec.afterHeal.unscreenedCountAfter);
      expect(sfAfter.fleetCoveragePct).toBe(sfSec.afterHeal.fleetCoveragePctAfter);
      expect(sfAfter.totalErrors).toBe(sfSec.afterHeal.totalErrorsAfter);
      expect(sfAfter.totalWarnings).toBe(sfSec.afterHeal.totalWarningsAfter);
      expect(sfAfter.readinessScore).toBe(sfSec.afterHeal.readinessScoreAfter);
      expect(sfAfter.grade).toBe(sfSec.afterHeal.gradeAfter);
      expect(sfAfter.readyForRelease).toBe(sfSec.afterHeal.readyForReleaseAfter);
      expect(sfAfter.autoFixableCount).toBe(sfSec.afterHeal.autoFixableCountAfter);
      expect(healSpaceFitPack(sfHeal.doc, sfUnits).changed).toBe(sfSec.afterHeal.secondRunChanged);
    }

    // Space Mount Ordnance Pack Readiness Scorecard & 1-Click 4-Stage Pack Healer (engine #84)
    {
      const smpSec = FIXTURE.spaceMountOrdnanceReadinessAndHealer;
      const smpDoc: JsonValue = {
        manifest: {
          id: "tacsim.pack.space_mounts",
          version: 1,
          kind: "rules_definition",
          requires: [],
        },
        entries: {
          "tacsim.space_mount.overheated_laser": {
            kind: "space_mount",
            def: {
              label: "Overheated Turret Laser",
              family: {
                laser: {
                  base_damage: 35,
                  falloff_half_m: 25000,
                  max_range_m: 100000,
                  defence_range_m: 120000,
                  heat_per_shot_permille: 250,
                  modes: {
                    offence: { cycle_ms: 2000 },
                    defence: { cycle_ms: 4000 },
                  },
                },
              },
            },
          },
          "tacsim.space_mount.weak_tubes": {
            kind: "space_mount",
            def: {
              label: "Weak Torpedo Tubes",
              family: {
                tubes: {
                  salvo: 2,
                  reload_ms: 3000,
                  accel_mps2: 250,
                  dv_mps: 2500,
                  warhead_damage: 180,
                },
              },
            },
          },
          "tacsim.space_mount.broken_spinal": {
            kind: "space_mount",
            def: {
              label: "Broken Spinal Gun",
              family: {},
            },
          },
        },
      };

      const smpBefore = analyzeSpaceMountPackReadiness(smpDoc);
      expect(smpBefore.isSpaceMountPack).toBe(smpSec.beforeHeal.isSpaceMountPack);
      expect(smpBefore.mountCount).toBe(smpSec.beforeHeal.mountCount);
      expect(smpBefore.tubesCount).toBe(smpSec.beforeHeal.tubesCount);
      expect(smpBefore.laserCount).toBe(smpSec.beforeHeal.laserCount);
      expect(smpBefore.spinalCount).toBe(smpSec.beforeHeal.spinalCount);
      expect(smpBefore.pointDefenceCount).toBe(smpSec.beforeHeal.pointDefenceCount);
      expect(smpBefore.unknownFamilyMountIds).toEqual(smpSec.beforeHeal.unknownFamilyMountIds);
      expect(smpBefore.missingFamilies).toEqual(smpSec.beforeHeal.missingFamilies);
      expect(smpBefore.familyCoveragePct).toBe(smpSec.beforeHeal.familyCoveragePct);
      expect(smpBefore.maxReachKm).toBe(smpSec.beforeHeal.maxReachKm);
      expect(smpBefore.peakSustainedDpm).toBe(smpSec.beforeHeal.peakSustainedDpm);
      expect(smpBefore.overheatingLaserIds).toEqual(smpSec.beforeHeal.overheatingLaserIds);
      expect(smpBefore.totalErrors).toBe(smpSec.beforeHeal.totalErrors);
      expect(smpBefore.totalWarnings).toBe(smpSec.beforeHeal.totalWarnings);
      expect(smpBefore.autoFixableCount).toBe(smpSec.beforeHeal.autoFixableCount);
      expect(smpBefore.readinessScore).toBe(smpSec.beforeHeal.readinessScore);
      expect(smpBefore.grade).toBe(smpSec.beforeHeal.grade);
      expect(smpBefore.readyForRelease).toBe(smpSec.beforeHeal.readyForRelease);

      const smpHeal = healSpaceMountPack(smpDoc);
      expect(smpHeal.changed).toBe(smpSec.afterHeal.changed);
      expect(smpHeal.repairedUnknownFamilies).toBe(smpSec.afterHeal.repairedUnknownFamilies);
      expect(smpHeal.normalizedBoundFields).toBe(smpSec.afterHeal.normalizedBoundFields);
      expect(smpHeal.clampedThermalLasers).toBe(smpSec.afterHeal.clampedThermalLasers);
      expect(smpHeal.synthesizedFamilyMounts).toBe(smpSec.afterHeal.synthesizedFamilyMounts);
      expect(smpHeal.synthesizedMountIds).toEqual(smpSec.afterHeal.synthesizedMountIds);
      expect(smpHeal.totalActions).toBe(smpSec.afterHeal.totalActions);

      const smpEntries = (smpHeal.doc as {
        entries: {
          "tacsim.space_mount.overheated_laser": { def: JsonValue };
          "tacsim.space_mount.weak_tubes": { def: { family: { tubes: { reload_ms: number; dv_mps: number } } } };
          "tacsim.space_mount.broken_spinal": { def: JsonValue };
        };
      }).entries;
      const laserDef = smpEntries["tacsim.space_mount.overheated_laser"].def as {
        family: { laser: { heat_per_shot_permille: number } };
      };
      expect(laserDef.family.laser.heat_per_shot_permille).toBe(
        smpSec.afterHeal.overheatedLaserHeatAfter,
      );
      expect(
        analyzeSpaceMountBallistics(smpEntries["tacsim.space_mount.overheated_laser"].def)
          .heatPerMinPermille,
      ).toBe(smpSec.afterHeal.overheatedLaserHeatPerMinAfter);
      expect(smpEntries["tacsim.space_mount.weak_tubes"].def.family.tubes.reload_ms).toBe(
        smpSec.afterHeal.weakTubesReloadAfter,
      );
      expect(smpEntries["tacsim.space_mount.weak_tubes"].def.family.tubes.dv_mps).toBe(
        smpSec.afterHeal.weakTubesDvAfter,
      );
      expect(
        analyzeSpaceMountBallistics(smpEntries["tacsim.space_mount.broken_spinal"].def).familyKind,
      ).toBe(smpSec.afterHeal.brokenSpinalFamilyAfter);

      const smpAfter = analyzeSpaceMountPackReadiness(smpHeal.doc);
      expect(smpAfter.mountCount).toBe(smpSec.afterHeal.mountCountAfter);
      expect(smpAfter.tubesCount).toBe(smpSec.afterHeal.tubesCountAfter);
      expect(smpAfter.laserCount).toBe(smpSec.afterHeal.laserCountAfter);
      expect(smpAfter.spinalCount).toBe(smpSec.afterHeal.spinalCountAfter);
      expect(smpAfter.pointDefenceCount).toBe(smpSec.afterHeal.pointDefenceCountAfter);
      expect(smpAfter.familyCoveragePct).toBe(smpSec.afterHeal.familyCoveragePctAfter);
      expect(smpAfter.totalErrors).toBe(smpSec.afterHeal.totalErrorsAfter);
      expect(smpAfter.totalWarnings).toBe(smpSec.afterHeal.totalWarningsAfter);
      expect(smpAfter.readinessScore).toBe(smpSec.afterHeal.readinessScoreAfter);
      expect(smpAfter.grade).toBe(smpSec.afterHeal.gradeAfter);
      expect(smpAfter.readyForRelease).toBe(smpSec.afterHeal.readyForReleaseAfter);
      expect(smpAfter.autoFixableCount).toBe(smpSec.afterHeal.autoFixableCountAfter);
      expect(healSpaceMountPack(smpHeal.doc).changed).toBe(smpSec.afterHeal.secondRunChanged);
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
      expect(sewBefore.grade).toBe(sewSec.beforeHeal.grade);
      expect(sewBefore.readyForRelease).toBe(sewSec.beforeHeal.readyForRelease);

      const sewHeal = healSensorEwPack(sewDoc);
      expect(sewHeal.changed).toBe(sewSec.afterHeal.changed);
      expect(sewHeal.resolvedDualRoleConflicts).toBe(sewSec.afterHeal.resolvedDualRoleConflicts);
      expect(sewHeal.repairedEwFloorFields).toBe(sewSec.afterHeal.repairedEwFloorFields);
      expect(sewHeal.normalizedSensorFields).toBe(sewSec.afterHeal.normalizedSensorFields);
      expect(sewHeal.cappedOverCancellingFilters).toBe(sewSec.afterHeal.cappedOverCancellingFilters);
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
      expect(sewAfter.grade).toBe(sewSec.afterHeal.gradeAfter);
      expect(sewAfter.readyForRelease).toBe(sewSec.afterHeal.readyForReleaseAfter);
      expect(sewAfter.autoFixableCount).toBe(sewSec.afterHeal.autoFixableCountAfter);
      expect(healSensorEwPack(sewHeal.doc).changed).toBe(sewSec.afterHeal.secondRunChanged);
    }

    // Unified Ship Flight & Logistics Readiness Scorecard & 5-Stage Healer (engine #86)
    {
      const sflSec = FIXTURE.shipFlightLogisticsReadinessAndHealer;
      const sflDoc: JsonValue = {
        manifest: { id: "tacsim.pack.frontier_hauler", version: 1, kind: "rules_definition" },
        entries: {
          "tacsim.unit.frontier_hauler": {
            kind: "unit",
            def: {
              label: "Frontier Hauler",
              class: "hauler",
              logistics: {
                dry_mass_t: 0,
                berths: 0,
                occupant_allowance_kg: 1500,
                payload_ceiling_kg: 90000,
                stowage: {
                  cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 120000 } },
                  propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 5000 } },
                  provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 10, "si.volume_l": 25 } },
                },
                drive: {
                  class: "coast_hauler",
                  law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 20 } },
                },
              },
            },
          },
        },
      };

      const sflBefore = analyzeShipFlightReadiness(sflDoc, "inner_corridor");
      expect(sflBefore.hasLogistics).toBe(sflSec.beforeHeal.hasLogistics);
      expect(sflBefore.dryMassInvalid).toBe(sflSec.beforeHeal.dryMassInvalid);
      expect(sflBefore.cannotLandOnCeres).toBe(sflSec.beforeHeal.cannotLandOnCeres);
      expect(sflBefore.missingDriveLaw).toBe(sflSec.beforeHeal.missingDriveLaw);
      expect(sflBefore.totalErrors).toBe(sflSec.beforeHeal.totalErrors);
      expect(sflBefore.totalWarnings).toBe(sflSec.beforeHeal.totalWarnings);
      expect(sflBefore.autoFixableCount).toBe(sflSec.beforeHeal.autoFixableCount);
      expect(sflBefore.readinessScore).toBe(sflSec.beforeHeal.readinessScore);
      expect(sflBefore.grade).toBe(sflSec.beforeHeal.grade);
      expect(sflBefore.readyForFlight).toBe(sflSec.beforeHeal.readyForFlight);

      const sflHeal = healShipFlightLogistics(sflDoc, "inner_corridor");
      expect(sflHeal.changed).toBe(sflSec.afterHeal.changed);
      expect(sflHeal.repairedDryMass).toBe(sflSec.afterHeal.repairedDryMass);
      expect(sflHeal.synthesizedDriveLaw).toBe(sflSec.afterHeal.synthesizedDriveLaw);
      expect(sflHeal.repairedRailFields).toBe(sflSec.afterHeal.repairedRailFields);
      expect(sflHeal.boostedLandingThrusters).toBe(sflSec.afterHeal.boostedLandingThrusters);
      expect(sflHeal.missionResized).toBe(sflSec.afterHeal.missionResized);
      expect(sflHeal.totalActions).toBe(sflSec.afterHeal.totalActions);

      const sflAfter = analyzeShipFlightReadiness(sflHeal.doc, "inner_corridor");
      expect(sflAfter.rail.dryMassT).toBe(sflSec.afterHeal.dryMassTAfter);
      expect(sflAfter.rail.effectiveLandingMg).toBe(sflSec.afterHeal.effectiveLandingMgAfter);
      expect(sflAfter.envelope.propellantTankT).toBe(sflSec.afterHeal.propellantTankTAfter);
      expect(sflAfter.envelope.provisionsKg).toBe(sflSec.afterHeal.provisionsKgAfter);
      expect(sflAfter.rail.payloadCeilingKg).toBe(sflSec.afterHeal.payloadCeilingKgAfter);
      expect(sflAfter.totalErrors).toBe(sflSec.afterHeal.totalErrorsAfter);
      expect(sflAfter.totalWarnings).toBe(sflSec.afterHeal.totalWarningsAfter);
      expect(sflAfter.readinessScore).toBe(sflSec.afterHeal.readinessScoreAfter);
      expect(sflAfter.grade).toBe(sflSec.afterHeal.gradeAfter);
      expect(sflAfter.readyForFlight).toBe(sflSec.afterHeal.readyForFlightAfter);
      expect(sflAfter.autoFixableCount).toBe(sflSec.afterHeal.autoFixableCountAfter);
      expect(healShipFlightLogistics(sflHeal.doc, "inner_corridor").changed).toBe(
        sflSec.afterHeal.secondRunChanged,
      );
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
      expect(rtmResBefore.grade).toBe(rtmSec.resourceBefore.grade);
      expect(rtmResBefore.readyForRelease).toBe(rtmSec.resourceBefore.readyForRelease);

      const rtmResHeal = healResourceTable(rtmResDoc, rtmGoods);
      expect(rtmResHeal.changed).toBe(rtmSec.resourceAfter.changed);
      expect(rtmResHeal.repairedMetadataRows).toBe(rtmSec.resourceAfter.repairedMetadataRows);
      expect(rtmResHeal.normalizedScaleRows).toBe(rtmSec.resourceAfter.normalizedScaleRows);
      expect(rtmResHeal.normalizedCodeRows).toBe(rtmSec.resourceAfter.normalizedCodeRows);
      expect(rtmResHeal.synthesizedFamilyRows).toBe(rtmSec.resourceAfter.synthesizedFamilyRows);
      expect(rtmResHeal.synthesizedFamilies).toEqual(rtmSec.resourceAfter.synthesizedFamilies);
      expect(rtmResHeal.totalActions).toBe(rtmSec.resourceAfter.totalActions);

      const rtmResAfter = analyzeResourceTableReadiness(rtmResHeal.doc, rtmGoods);
      expect(rtmResAfter.resourceCount).toBe(rtmSec.resourceAfter.resourceCountAfter);
      expect(rtmResAfter.goodsFamilyCoveragePct).toBe(rtmSec.resourceAfter.goodsFamilyCoveragePctAfter);
      expect(rtmResAfter.totalErrors).toBe(rtmSec.resourceAfter.totalErrorsAfter);
      expect(rtmResAfter.totalWarnings).toBe(rtmSec.resourceAfter.totalWarningsAfter);
      expect(rtmResAfter.readinessScore).toBe(rtmSec.resourceAfter.readinessScoreAfter);
      expect(rtmResAfter.grade).toBe(rtmSec.resourceAfter.gradeAfter);
      expect(rtmResAfter.readyForRelease).toBe(rtmSec.resourceAfter.readyForReleaseAfter);
      expect(rtmResAfter.autoFixableCount).toBe(rtmSec.resourceAfter.autoFixableCountAfter);
      expect(healResourceTable(rtmResHeal.doc, rtmGoods).changed).toBe(
        rtmSec.resourceAfter.secondRunChanged,
      );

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
      expect(rtmToolBefore.grade).toBe(rtmSec.toolBefore.grade);
      expect(rtmToolBefore.readyForRelease).toBe(rtmSec.toolBefore.readyForRelease);

      const rtmToolHeal = healMiningTool(rtmToolDoc, 8);
      expect(rtmToolHeal.changed).toBe(rtmSec.toolAfter.changed);
      expect(rtmToolHeal.repairedMetadata).toBe(rtmSec.toolAfter.repairedMetadata);
      expect(rtmToolHeal.synthesizedRole).toBe(rtmSec.toolAfter.synthesizedRole);
      expect(rtmToolHeal.repairedRoleParams).toBe(rtmSec.toolAfter.repairedRoleParams);
      expect(rtmToolHeal.normalizedSortieFields).toBe(rtmSec.toolAfter.normalizedSortieFields);
      expect(rtmToolHeal.totalActions).toBe(rtmSec.toolAfter.totalActions);

      const healedBat = rtmToolHeal.doc as {
        id: string;
        role: {
          battery: {
            capacity_cu: number;
            bay_recharge_cu_per_ic_hour: number;
            drive_cu_per_nominal_cell: number;
            reserve_permille: number;
          };
        };
      };
      expect(healedBat.id).toBe(rtmSec.toolAfter.toolIdAfter);
      expect(healedBat.role.battery.capacity_cu).toBe(rtmSec.toolAfter.capacityAfter);
      expect(healedBat.role.battery.bay_recharge_cu_per_ic_hour).toBe(rtmSec.toolAfter.rechargeAfter);
      expect(healedBat.role.battery.drive_cu_per_nominal_cell).toBe(rtmSec.toolAfter.driveDrawAfter);
      expect(healedBat.role.battery.reserve_permille).toBe(rtmSec.toolAfter.reserveAfter);

      const rtmToolAfter = analyzeMiningToolReadiness(rtmToolHeal.doc, 8);
      expect(rtmToolAfter.totalErrors).toBe(rtmSec.toolAfter.totalErrorsAfter);
      expect(rtmToolAfter.totalWarnings).toBe(rtmSec.toolAfter.totalWarningsAfter);
      expect(rtmToolAfter.readinessScore).toBe(rtmSec.toolAfter.readinessScoreAfter);
      expect(rtmToolAfter.grade).toBe(rtmSec.toolAfter.gradeAfter);
      expect(rtmToolAfter.readyForRelease).toBe(rtmSec.toolAfter.readyForReleaseAfter);
      expect(rtmToolAfter.autoFixableCount).toBe(rtmSec.toolAfter.autoFixableCountAfter);
      expect(healMiningTool(rtmToolHeal.doc, 8).changed).toBe(rtmSec.toolAfter.secondRunChanged);
    }

    // Outer Bodies & Asteroid Cluster Pack Readiness Scorecard & 6-Stage Healer (engine #88)
    {
      const obhSec = FIXTURE.outerBodiesAndClusterReadinessHealer;
      const obhDoc: JsonValue = {
        manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
        entries: {
          broken_cluster: {
            kind: "body",
            def: {
              outer_kind: "asteroid_cluster",
              orbit_au: 0,
              period_days: 0,
              phase_deg_at_epoch: 15,
              radius_km: 0,
              surface_mg: 0,
              zone: "deep_void",
              ore_families: ["unobtainium"],
              spectral_classes: ["z_type"],
              elements: [],
            },
          },
          rogue_moon: {
            kind: "body",
            def: {
              outer_kind: "moon",
              parent: "planet_x",
              orbit_au: 0.01,
              period_days: 0,
              phase_deg_at_epoch: 90,
              epoch_ic: 74152540800,
              radius_km: 1200,
              surface_mg: 90,
              elements: [[74152540800, 0.01, 0.01, 1.0, 0, 0, 90, 50.0]],
            },
          },
          sub_moon: {
            kind: "body",
            def: {
              outer_kind: "moon",
              parent: "rogue_moon",
              orbit_au: 0.002,
              period_days: 2.0,
              phase_deg_at_epoch: 45,
              epoch_ic: 74152540800,
              radius_km: 300,
              surface_mg: 15,
              elements: [[74152540800, 0.002, 0.01, 1.0, 0, 0, 45, 180.0]],
            },
          },
        },
      };

      const obhBefore = analyzeOuterBodiesReadiness(obhDoc);
      expect(obhBefore.bodyCount).toBe(obhSec.beforeHeal.bodyCount);
      expect(obhBefore.planetCount).toBe(obhSec.beforeHeal.planetCount);
      expect(obhBefore.moonCount).toBe(obhSec.beforeHeal.moonCount);
      expect(obhBefore.clusterCount).toBe(obhSec.beforeHeal.clusterCount);
      expect(obhBefore.coreClusterCount).toBe(obhSec.beforeHeal.coreClusterCount);
      expect(obhBefore.frontierClusterCount).toBe(obhSec.beforeHeal.frontierClusterCount);
      expect(obhBefore.coveredOreFamilies).toEqual(obhSec.beforeHeal.coveredOreFamilies);
      expect(obhBefore.missingOreFamilies).toEqual(obhSec.beforeHeal.missingOreFamilies);
      expect(obhBefore.coveredSpectralClasses).toEqual(obhSec.beforeHeal.coveredSpectralClasses);
      expect(obhBefore.missingSpectralClasses).toEqual(obhSec.beforeHeal.missingSpectralClasses);
      expect(obhBefore.schemaErrorCount).toBe(obhSec.beforeHeal.schemaErrorCount);
      expect(obhBefore.schemaWarningCount).toBe(obhSec.beforeHeal.schemaWarningCount);
      expect(obhBefore.coverageGapCount).toBe(obhSec.beforeHeal.coverageGapCount);
      expect(obhBefore.totalErrorCount).toBe(obhSec.beforeHeal.totalErrorCount);
      expect(obhBefore.totalWarningCount).toBe(obhSec.beforeHeal.totalWarningCount);
      expect(obhBefore.autoFixableCount).toBe(obhSec.beforeHeal.autoFixableCount);
      expect(obhBefore.readinessScore).toBe(obhSec.beforeHeal.readinessScore);
      expect(obhBefore.readinessGrade).toBe(obhSec.beforeHeal.readinessGrade);
      expect(obhBefore.readyForRelease).toBe(obhSec.beforeHeal.readyForRelease);

      const obhHeal = healOuterBodiesPack(obhDoc);
      expect(obhHeal.repairedParents).toBe(obhSec.afterHeal.repairedParents);
      expect(obhHeal.repairedOrbitsAndPeriods).toBe(obhSec.afterHeal.repairedOrbitsAndPeriods);
      expect(obhHeal.repairedElements).toBe(obhSec.afterHeal.repairedElements);
      expect(obhHeal.repairedMetadata).toBe(obhSec.afterHeal.repairedMetadata);
      expect(obhHeal.synthesizedPresets).toBe(obhSec.afterHeal.synthesizedPresets);
      expect(obhHeal.filledCoverageGaps).toBe(obhSec.afterHeal.filledCoverageGaps);
      expect(obhHeal.totalChanges).toBe(obhSec.afterHeal.totalChanges);

      const obhAfter = obhHeal.afterReadiness;
      expect(obhAfter.bodyCount).toBe(obhSec.afterHeal.bodyCountAfter);
      expect(obhAfter.planetCount).toBe(obhSec.afterHeal.planetCountAfter);
      expect(obhAfter.moonCount).toBe(obhSec.afterHeal.moonCountAfter);
      expect(obhAfter.clusterCount).toBe(obhSec.afterHeal.clusterCountAfter);
      expect(obhAfter.coreClusterCount).toBe(obhSec.afterHeal.coreClusterCountAfter);
      expect(obhAfter.frontierClusterCount).toBe(obhSec.afterHeal.frontierClusterCountAfter);
      expect(obhAfter.coveredOreFamilies).toEqual(obhSec.afterHeal.coveredOreFamiliesAfter);
      expect(obhAfter.coveredSpectralClasses).toEqual(obhSec.afterHeal.coveredSpectralClassesAfter);
      expect(obhAfter.totalErrorCount).toBe(obhSec.afterHeal.totalErrorCountAfter);
      expect(obhAfter.totalWarningCount).toBe(obhSec.afterHeal.totalWarningCountAfter);
      expect(obhAfter.autoFixableCount).toBe(obhSec.afterHeal.autoFixableCountAfter);
      expect(obhAfter.readinessScore).toBe(obhSec.afterHeal.readinessScoreAfter);
      expect(obhAfter.readinessGrade).toBe(obhSec.afterHeal.readinessGradeAfter);
      expect(obhAfter.readyForRelease).toBe(obhSec.afterHeal.readyForReleaseAfter);

      const obhEntries = (
        obhHeal.doc as {
          entries: Record<string, { def: { orbit_au: number; period_days: number; parent?: string } }>;
        }
      ).entries;
      expect(obhEntries.broken_cluster!.def.orbit_au).toBe(obhSec.afterHeal.brokenClusterOrbitAfter);
      expect(obhEntries.broken_cluster!.def.period_days).toBe(obhSec.afterHeal.brokenClusterPeriodAfter);
      expect(obhEntries.rogue_moon!.def.parent).toBe(obhSec.afterHeal.rogueMoonParentAfter);
      expect(obhEntries.rogue_moon!.def.period_days).toBe(obhSec.afterHeal.rogueMoonPeriodAfter);
      expect(obhEntries.sub_moon!.def.parent).toBe(obhSec.afterHeal.subMoonParentAfter);
      expect(healOuterBodiesPack(obhHeal.doc).totalChanges).toBe(obhSec.afterHeal.secondRunTotalChanges);
    }

    // Governed Hardware Pack Compliance Readiness Scorecard & 5-Stage Healer (engine #89)
    {
      const ghpSec = FIXTURE.governedHardwarePackReadinessAndHealer;
      const ghpGoods: GoodCatalogEntry[] = [
        { id: "instrument_boards", label: "Instrument Boards", family: "electronics", class: "manufactured", ledger_unit: "unit", quote_unit: "unit", stowage: "stow.general", measures: { "si.mass_kg": 10 }, reference_major: 500 },
        { id: "strategic_ore", label: "Strategic Ore", family: "strategic_ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 200 },
      ];
      const ghpDoc: JsonValue = {
        manifest: { id: "tacsim.pack.governed_hardware", version: 1, kind: "rules_definition" },
        entries: {
          "tacsim.hardware.catalogue": {
            kind: "hardware_catalogue",
            def: {
              format: 1,
              instrument: "tacsim.credit",
              scale: 2,
              tank: "",
              tank_minor: 0,
              core_minor: [50000, 40000, 30000],
              integration_permille: 1500,
              fitting_minor: 5000,
              ungovern_minor: 0,
              monthly_dies: [0, 8, 16],
              die_chain: [
                [
                  { good: "tacsim.electronics", units: 1 },
                  { good: "bogus_chip", units: 2 },
                ],
                [
                  { good: "strategic_ore", units: 2 },
                  { good: "instrument_boards", units: 2 },
                ],
                [],
              ],
            },
          },
          core_weird: {
            kind: "hardware_recipe",
            def: {
              format: 1,
              label: "",
              process: "overclock",
              work_units: [8, 4, 0],
            },
          },
        },
      };

      const ghpBefore = analyzeGovernedHardwarePackReadiness(ghpDoc, ghpGoods);
      expect(ghpBefore.isGovernedHardwarePack).toBe(ghpSec.beforeHeal.isGovernedHardwarePack);
      expect(ghpBefore.catalogueCount).toBe(ghpSec.beforeHeal.catalogueCount);
      expect(ghpBefore.recipeCount).toBe(ghpSec.beforeHeal.recipeCount);
      expect(ghpBefore.coveredProcesses).toEqual(ghpSec.beforeHeal.coveredProcesses);
      expect(ghpBefore.missingProcesses).toEqual(ghpSec.beforeHeal.missingProcesses);
      expect(ghpBefore.duplicateProcesses).toEqual(ghpSec.beforeHeal.duplicateProcesses);
      expect(ghpBefore.catalogueWarningCount).toBe(ghpSec.beforeHeal.catalogueWarningCount);
      expect(ghpBefore.recipeWarningCount).toBe(ghpSec.beforeHeal.recipeWarningCount);
      expect(ghpBefore.emptyDieChainTierCount).toBe(ghpSec.beforeHeal.emptyDieChainTierCount);
      expect(ghpBefore.unknownDieChainGoodCount).toBe(ghpSec.beforeHeal.unknownDieChainGoodCount);
      expect(ghpBefore.totalErrors).toBe(ghpSec.beforeHeal.totalErrors);
      expect(ghpBefore.totalWarnings).toBe(ghpSec.beforeHeal.totalWarnings);
      expect(ghpBefore.autoFixableCount).toBe(ghpSec.beforeHeal.autoFixableCount);
      expect(ghpBefore.readinessScore).toBe(ghpSec.beforeHeal.readinessScore);
      expect(ghpBefore.grade).toBe(ghpSec.beforeHeal.grade);
      expect(ghpBefore.readyForRelease).toBe(ghpSec.beforeHeal.readyForRelease);

      const ghpHeal = healGovernedHardwarePack(ghpDoc, ghpGoods);
      expect(ghpHeal.changed).toBe(ghpSec.afterHeal.changed);
      expect(ghpHeal.synthesizedCatalogue).toBe(ghpSec.afterHeal.synthesizedCatalogue);
      expect(ghpHeal.repairedCatalogues).toBe(ghpSec.afterHeal.repairedCatalogues);
      expect(ghpHeal.seededDieChainTiers).toBe(ghpSec.afterHeal.seededDieChainTiers);
      expect(ghpHeal.repairedRecipes).toBe(ghpSec.afterHeal.repairedRecipes);
      expect(ghpHeal.synthesizedRecipes).toBe(ghpSec.afterHeal.synthesizedRecipes);
      expect(ghpHeal.totalActions).toBe(ghpSec.afterHeal.totalActions);

      const ghpAfter = ghpHeal.afterReadiness;
      expect(ghpAfter.catalogueCount).toBe(ghpSec.afterHeal.catalogueCountAfter);
      expect(ghpAfter.recipeCount).toBe(ghpSec.afterHeal.recipeCountAfter);
      expect(ghpAfter.coveredProcesses).toEqual(ghpSec.afterHeal.coveredProcessesAfter);
      expect(ghpAfter.missingProcesses).toEqual(ghpSec.afterHeal.missingProcessesAfter);
      expect(ghpAfter.duplicateProcesses).toEqual(ghpSec.afterHeal.duplicateProcessesAfter);
      expect(ghpAfter.emptyDieChainTierCount).toBe(ghpSec.afterHeal.emptyDieChainTierCountAfter);
      expect(ghpAfter.unknownDieChainGoodCount).toBe(ghpSec.afterHeal.unknownDieChainGoodCountAfter);
      expect(ghpAfter.totalMonthlyDies).toBe(ghpSec.afterHeal.totalMonthlyDiesAfter);
      expect(ghpAfter.totalErrors).toBe(ghpSec.afterHeal.totalErrorsAfter);
      expect(ghpAfter.totalWarnings).toBe(ghpSec.afterHeal.totalWarningsAfter);
      expect(ghpAfter.autoFixableCount).toBe(ghpSec.afterHeal.autoFixableCountAfter);
      expect(ghpAfter.readinessScore).toBe(ghpSec.afterHeal.readinessScoreAfter);
      expect(ghpAfter.grade).toBe(ghpSec.afterHeal.gradeAfter);
      expect(ghpAfter.readyForRelease).toBe(ghpSec.afterHeal.readyForReleaseAfter);

      const ghpCatDef = (
        ghpHeal.doc as {
          entries: {
            "tacsim.hardware.catalogue": {
              def: { core_minor: number[]; monthly_dies: number[] };
            };
          };
        }
      ).entries["tacsim.hardware.catalogue"].def;
      expect(ghpCatDef.core_minor).toEqual(ghpSec.afterHeal.coreMinorAfter);
      expect(ghpCatDef.monthly_dies).toEqual(ghpSec.afterHeal.monthlyDiesAfter);
      expect(healGovernedHardwarePack(ghpHeal.doc, ghpGoods).changed).toBe(
        ghpSec.afterHeal.secondRunChanged,
      );
    }

    // Ballistics Resolution, Ammunition, Compute Core & Power Plant Pack Readiness & 4-Domain Healer (engine #90)
    {
      const bppSec = FIXTURE.ballisticsPowerPackReadinessAndHealer;
      const bppDoc: JsonValue = {
        manifest: { id: "tacsim.pack.ballistics_power_mix", version: 1, kind: "rules_definition" },
        entries: {
          "tacsim.resolution.broken": {
            kind: "resolution",
            def: {
              label: "",
              p_min: 800,
              p_max: 200,
              hit_curve: [
                [2000, 700],
                [500, 400],
                [600, 100],
              ],
              error_terms: {
                shooter_speed: -10,
                target_lateral_speed: 800,
                gunnery: 1000,
                sensor_condition: 500,
              },
            },
          },
          "tacsim.ammunition.weak_beam": {
            kind: "ammunition",
            def: {
              label: "",
              damage: 3,
              penetration_class: "beam",
              count_per_load: 0,
            },
          },
          "tacsim.core.weird": {
            kind: "core",
            def: {
              label: "",
              class: "IV",
            },
          },
          "tacsim.plant.broken": {
            kind: "plant",
            def: {
              label: "",
              mass_kg: 0,
              states: ["online", "online"],
            },
          },
        },
      };

      const bppBefore = analyzeBallisticsPowerPackReadiness(bppDoc);
      expect(bppBefore.isBallisticsPowerPack).toBe(bppSec.beforeHeal.isBallisticsPowerPack);
      expect(bppBefore.resolutionCount).toBe(bppSec.beforeHeal.resolutionCount);
      expect(bppBefore.ammunitionCount).toBe(bppSec.beforeHeal.ammunitionCount);
      expect(bppBefore.coreCount).toBe(bppSec.beforeHeal.coreCount);
      expect(bppBefore.plantCount).toBe(bppSec.beforeHeal.plantCount);
      expect(bppBefore.totalEntries).toBe(bppSec.beforeHeal.totalEntries);
      expect(bppBefore.coveredCoreClasses).toEqual(bppSec.beforeHeal.coveredCoreClasses);
      expect(bppBefore.missingCoreClasses).toEqual(bppSec.beforeHeal.missingCoreClasses);
      expect(bppBefore.hasGovernedCore).toBe(bppSec.beforeHeal.hasGovernedCore);
      expect(bppBefore.hasUngovernedCore).toBe(bppSec.beforeHeal.hasUngovernedCore);
      expect(bppBefore.coveredPlantTiers).toEqual(bppSec.beforeHeal.coveredPlantTiers);
      expect(bppBefore.missingPlantTiers).toEqual(bppSec.beforeHeal.missingPlantTiers);
      expect(bppBefore.totalErrors).toBe(bppSec.beforeHeal.totalErrors);
      expect(bppBefore.totalWarnings).toBe(bppSec.beforeHeal.totalWarnings);
      expect(bppBefore.autoFixableCount).toBe(bppSec.beforeHeal.autoFixableCount);
      expect(bppBefore.readinessScore).toBe(bppSec.beforeHeal.readinessScore);
      expect(bppBefore.grade).toBe(bppSec.beforeHeal.grade);
      expect(bppBefore.readyForRelease).toBe(bppSec.beforeHeal.readyForRelease);

      const bppHeal = healBallisticsPowerPack(bppDoc);
      expect(bppHeal.changed).toBe(bppSec.afterHeal.changed);
      expect(bppHeal.repairedResolutions).toBe(bppSec.afterHeal.repairedResolutions);
      expect(bppHeal.repairedAmmunition).toBe(bppSec.afterHeal.repairedAmmunition);
      expect(bppHeal.repairedCores).toBe(bppSec.afterHeal.repairedCores);
      expect(bppHeal.synthesizedCores).toBe(bppSec.afterHeal.synthesizedCores);
      expect(bppHeal.repairedPlants).toBe(bppSec.afterHeal.repairedPlants);
      expect(bppHeal.synthesizedPlants).toBe(bppSec.afterHeal.synthesizedPlants);
      expect(bppHeal.totalActions).toBe(bppSec.afterHeal.totalActions);

      const bppAfter = bppHeal.afterReadiness;
      expect(bppAfter.resolutionCount).toBe(bppSec.afterHeal.resolutionCountAfter);
      expect(bppAfter.ammunitionCount).toBe(bppSec.afterHeal.ammunitionCountAfter);
      expect(bppAfter.coreCount).toBe(bppSec.afterHeal.coreCountAfter);
      expect(bppAfter.plantCount).toBe(bppSec.afterHeal.plantCountAfter);
      expect(bppAfter.totalEntries).toBe(bppSec.afterHeal.totalEntriesAfter);
      expect(bppAfter.coveredCoreClasses).toEqual(bppSec.afterHeal.coveredCoreClassesAfter);
      expect(bppAfter.hasGovernedCore).toBe(bppSec.afterHeal.hasGovernedCoreAfter);
      expect(bppAfter.hasUngovernedCore).toBe(bppSec.afterHeal.hasUngovernedCoreAfter);
      expect(bppAfter.coveredPlantTiers).toEqual(bppSec.afterHeal.coveredPlantTiersAfter);
      expect(bppAfter.totalErrors).toBe(bppSec.afterHeal.totalErrorsAfter);
      expect(bppAfter.totalWarnings).toBe(bppSec.afterHeal.totalWarningsAfter);
      expect(bppAfter.autoFixableCount).toBe(bppSec.afterHeal.autoFixableCountAfter);
      expect(bppAfter.readinessScore).toBe(bppSec.afterHeal.readinessScoreAfter);
      expect(bppAfter.grade).toBe(bppSec.afterHeal.gradeAfter);
      expect(bppAfter.readyForRelease).toBe(bppSec.afterHeal.readyForReleaseAfter);

      const bppEntries = (
        bppHeal.doc as {
          entries: Record<string, { def: Record<string, unknown> }>;
        }
      ).entries;
      expect(bppEntries["tacsim.resolution.broken"]!.def.p_max).toBe(bppSec.afterHeal.pMaxAfter);
      expect(bppEntries["tacsim.ammunition.weak_beam"]!.def.damage).toBe(bppSec.afterHeal.beamDamageAfter);
      expect(bppEntries["tacsim.ammunition.weak_beam"]!.def.count_per_load).toBe(bppSec.afterHeal.beamLoadAfter);
      expect(bppEntries["tacsim.core.weird"]!.def.class).toBe(bppSec.afterHeal.coreClassAfter);
      expect(bppEntries["tacsim.plant.broken"]!.def.mass_kg).toBe(bppSec.afterHeal.plantMassAfter);
      expect(healBallisticsPowerPack(bppHeal.doc).changed).toBe(bppSec.afterHeal.secondRunChanged);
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
      expect(esrRB.grade).toBe(esrSec.raidersBefore.grade);
      expect(esrRB.readyForRelease).toBe(esrSec.raidersBefore.readyForRelease);

      const esrRH = healEncounterSuite(esrRaidersDoc, "raiders_table", esrCat);
      expect(esrRH.changed).toBe(esrSec.raidersAfter.changed);
      expect(esrRH.repairedSchemaFields).toBe(esrSec.raidersAfter.repairedSchemaFields);
      expect(esrRH.tunedCampaignParties).toBe(esrSec.raidersAfter.tunedCampaignParties);
      expect(esrRH.synthesizedItems).toBe(esrSec.raidersAfter.synthesizedItems);
      expect(esrRH.alignedVectorsAndDigests).toBe(esrSec.raidersAfter.alignedVectorsAndDigests);
      expect(esrRH.totalActions).toBe(esrSec.raidersAfter.totalActions);
      expect(esrRH.afterReadiness.itemCount).toBe(esrSec.raidersAfter.itemCountAfter);
      expect(esrRH.afterReadiness.campaignCurveScore).toBe(esrSec.raidersAfter.campaignCurveScoreAfter);
      expect(esrRH.afterReadiness.totalErrors).toBe(esrSec.raidersAfter.totalErrorsAfter);
      expect(esrRH.afterReadiness.totalWarnings).toBe(esrSec.raidersAfter.totalWarningsAfter);
      expect(esrRH.afterReadiness.autoFixableCount).toBe(esrSec.raidersAfter.autoFixableCountAfter);
      expect(esrRH.afterReadiness.readinessScore).toBe(esrSec.raidersAfter.readinessScoreAfter);
      expect(esrRH.afterReadiness.grade).toBe(esrSec.raidersAfter.gradeAfter);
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
      expect(esrPB.grade).toBe(esrSec.provingBefore.grade);
      expect(esrPB.readyForRelease).toBe(esrSec.provingBefore.readyForRelease);

      const esrPH = healEncounterSuite(esrProvingDoc, "proving_scenarios", esrCat);
      expect(esrPH.changed).toBe(esrSec.provingAfter.changed);
      expect(esrPH.repairedSchemaFields).toBe(esrSec.provingAfter.repairedSchemaFields);
      expect(esrPH.tunedCampaignParties).toBe(esrSec.provingAfter.tunedCampaignParties);
      expect(esrPH.synthesizedItems).toBe(esrSec.provingAfter.synthesizedItems);
      expect(esrPH.alignedVectorsAndDigests).toBe(esrSec.provingAfter.alignedVectorsAndDigests);
      expect(esrPH.totalActions).toBe(esrSec.provingAfter.totalActions);
      expect(esrPH.afterReadiness.itemCount).toBe(esrSec.provingAfter.itemCountAfter);
      expect(esrPH.afterReadiness.coveredModes).toEqual(esrSec.provingAfter.coveredModesAfter);
      expect(esrPH.afterReadiness.missingModes).toEqual(esrSec.provingAfter.missingModesAfter);
      expect(esrPH.afterReadiness.totalErrors).toBe(esrSec.provingAfter.totalErrorsAfter);
      expect(esrPH.afterReadiness.totalWarnings).toBe(esrSec.provingAfter.totalWarningsAfter);
      expect(esrPH.afterReadiness.autoFixableCount).toBe(esrSec.provingAfter.autoFixableCountAfter);
      expect(esrPH.afterReadiness.readinessScore).toBe(esrSec.provingAfter.readinessScoreAfter);
      expect(esrPH.afterReadiness.grade).toBe(esrSec.provingAfter.gradeAfter);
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
      expect(esrKB.grade).toBe(esrSec.picketBefore.grade);
      expect(esrKB.readyForRelease).toBe(esrSec.picketBefore.readyForRelease);

      const esrKH = healEncounterSuite(esrPicketDoc, "picket_cast", esrCat, esrDoctrineSources);
      expect(esrKH.changed).toBe(esrSec.picketAfter.changed);
      expect(esrKH.repairedSchemaFields).toBe(esrSec.picketAfter.repairedSchemaFields);
      expect(esrKH.tunedCampaignParties).toBe(esrSec.picketAfter.tunedCampaignParties);
      expect(esrKH.synthesizedItems).toBe(esrSec.picketAfter.synthesizedItems);
      expect(esrKH.alignedVectorsAndDigests).toBe(esrSec.picketAfter.alignedVectorsAndDigests);
      expect(esrKH.totalActions).toBe(esrSec.picketAfter.totalActions);
      expect(esrKH.afterReadiness.itemCount).toBe(esrSec.picketAfter.itemCountAfter);
      expect(esrKH.afterReadiness.picketEngagementVerdict).toBe(esrSec.picketAfter.picketEngagementVerdictAfter);
      expect(esrKH.afterReadiness.totalErrors).toBe(esrSec.picketAfter.totalErrorsAfter);
      expect(esrKH.afterReadiness.totalWarnings).toBe(esrSec.picketAfter.totalWarningsAfter);
      expect(esrKH.afterReadiness.autoFixableCount).toBe(esrSec.picketAfter.autoFixableCountAfter);
      expect(esrKH.afterReadiness.readinessScore).toBe(esrSec.picketAfter.readinessScoreAfter);
      expect(esrKH.afterReadiness.grade).toBe(esrSec.picketAfter.gradeAfter);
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
          "fn helper_live(v) { return best_hostile(v); }",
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
      expect(msrSB.grade).toBe(msrSec.scriptBefore.grade);
      expect(msrSB.readyForRelease).toBe(msrSec.scriptBefore.readyForRelease);

      const msrSH = healMindSuite(msrScriptDoc, "mind_script");
      expect(msrSH.changed).toBe(msrSec.scriptAfter.changed);
      expect(msrSH.repairedSchemaFields).toBe(msrSec.scriptAfter.repairedSchemaFields);
      expect(msrSH.repairedPresetValues).toBe(msrSec.scriptAfter.repairedPresetValues);
      expect(msrSH.prunedOrTrimmedItems).toBe(msrSec.scriptAfter.prunedOrTrimmedItems);
      expect(msrSH.synthesizedItems).toBe(msrSec.scriptAfter.synthesizedItems);
      expect(msrSH.syncedTriadFields).toBe(msrSec.scriptAfter.syncedTriadFields);
      expect(msrSH.totalActions).toBe(msrSec.scriptAfter.totalActions);
      expect(msrSH.afterReadiness.itemCount).toBe(msrSec.scriptAfter.itemCountAfter);
      expect(msrSH.afterReadiness.totalErrors).toBe(msrSec.scriptAfter.totalErrorsAfter);
      expect(msrSH.afterReadiness.totalWarnings).toBe(msrSec.scriptAfter.totalWarningsAfter);
      expect(msrSH.afterReadiness.autoFixableCount).toBe(msrSec.scriptAfter.autoFixableCountAfter);
      expect(msrSH.afterReadiness.readinessScore).toBe(msrSec.scriptAfter.readinessScoreAfter);
      expect(msrSH.afterReadiness.grade).toBe(msrSec.scriptAfter.gradeAfter);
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
      expect(msrEB.grade).toBe(msrSec.envelopeBefore.grade);
      expect(msrEB.readyForRelease).toBe(msrSec.envelopeBefore.readyForRelease);

      const msrEH = healMindSuite(msrEnvDoc, "mind_envelope");
      expect(msrEH.changed).toBe(msrSec.envelopeAfter.changed);
      expect(msrEH.repairedSchemaFields).toBe(msrSec.envelopeAfter.repairedSchemaFields);
      expect(msrEH.repairedPresetValues).toBe(msrSec.envelopeAfter.repairedPresetValues);
      expect(msrEH.prunedOrTrimmedItems).toBe(msrSec.envelopeAfter.prunedOrTrimmedItems);
      expect(msrEH.synthesizedItems).toBe(msrSec.envelopeAfter.synthesizedItems);
      expect(msrEH.syncedTriadFields).toBe(msrSec.envelopeAfter.syncedTriadFields);
      expect(msrEH.totalActions).toBe(msrSec.envelopeAfter.totalActions);
      expect(msrEH.afterReadiness.declaredClass).toBe(msrSec.envelopeAfter.declaredClassAfter);
      expect(msrEH.afterReadiness.itemCount).toBe(msrSec.envelopeAfter.itemCountAfter);
      expect(msrEH.afterReadiness.presetCount).toBe(msrSec.envelopeAfter.presetCountAfter);
      expect(msrEH.afterReadiness.totalErrors).toBe(msrSec.envelopeAfter.totalErrorsAfter);
      expect(msrEH.afterReadiness.totalWarnings).toBe(msrSec.envelopeAfter.totalWarningsAfter);
      expect(msrEH.afterReadiness.autoFixableCount).toBe(msrSec.envelopeAfter.autoFixableCountAfter);
      expect(msrEH.afterReadiness.readinessScore).toBe(msrSec.envelopeAfter.readinessScoreAfter);
      expect(msrEH.afterReadiness.grade).toBe(msrSec.envelopeAfter.gradeAfter);
      expect(msrEH.afterReadiness.readyForRelease).toBe(msrSec.envelopeAfter.readyForReleaseAfter);
      expect(healMindSuite(msrEH.doc, "mind_envelope").changed).toBe(msrSec.envelopeAfter.secondRunChanged);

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
      expect(msrMB.grade).toBe(msrSec.manifestBefore.grade);
      expect(msrMB.readyForRelease).toBe(msrSec.manifestBefore.readyForRelease);

      const msrMH = healMindSuite(msrManDoc, "mind_manifest", msrTriad);
      expect(msrMH.changed).toBe(msrSec.manifestAfter.changed);
      expect(msrMH.repairedSchemaFields).toBe(msrSec.manifestAfter.repairedSchemaFields);
      expect(msrMH.repairedPresetValues).toBe(msrSec.manifestAfter.repairedPresetValues);
      expect(msrMH.prunedOrTrimmedItems).toBe(msrSec.manifestAfter.prunedOrTrimmedItems);
      expect(msrMH.synthesizedItems).toBe(msrSec.manifestAfter.synthesizedItems);
      expect(msrMH.syncedTriadFields).toBe(msrSec.manifestAfter.syncedTriadFields);
      expect(msrMH.totalActions).toBe(msrSec.manifestAfter.totalActions);
      expect(msrMH.afterReadiness.declaredClass).toBe(msrSec.manifestAfter.declaredClassAfter);
      expect(msrMH.afterReadiness.totalErrors).toBe(msrSec.manifestAfter.totalErrorsAfter);
      expect(msrMH.afterReadiness.totalWarnings).toBe(msrSec.manifestAfter.totalWarningsAfter);
      expect(msrMH.afterReadiness.autoFixableCount).toBe(msrSec.manifestAfter.autoFixableCountAfter);
      expect(msrMH.afterReadiness.readinessScore).toBe(msrSec.manifestAfter.readinessScoreAfter);
      expect(msrMH.afterReadiness.grade).toBe(msrSec.manifestAfter.gradeAfter);
      expect(msrMH.afterReadiness.readyForRelease).toBe(msrSec.manifestAfter.readyForReleaseAfter);
      expect(healMindSuite(msrMH.doc, "mind_manifest", msrTriad).changed).toBe(msrSec.manifestAfter.secondRunChanged);
    }

    // Unified Arena Geometry, Route & Match Fairness Readiness Scorecard & 1-Click Full Arena Healer (engine #93)
    {
      const arSec = FIXTURE.arenaReadinessAndFullHealer;
      const arDoc: JsonValue = {
        manifest: { id: "tacsim.pack.broken_basin", version: 1, kind: "campaign_seed" },
        entries: {
          "tacsim.arena.broken_basin": {
            kind: "arena",
            def: {
              label: "Broken Basin",
              cols: 256,
              rows: 256,
              cell_cm: 1000,
              entry_zones: [
                { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
                { team: "blue", x0: 248, y0: 0, x1: 255, y1: 255 },
              ],
              key_spots: [
                { name: "Center Pass", x: 128, y: 128 },
                { name: "North Overlook", x: 128, y: 190 },
              ],
              waypoints: {
                nodes: [
                  { id: "muster_red", x: 8, y: 128 },
                  { id: "xroads", x: 128, y: 128 },
                  { id: "muster_blue", x: 248, y: 128 },
                ],
                edges: [
                  ["muster_red", "xroads"],
                  ["xroads", "xroads"],
                  ["xroads", "ghost_node"],
                ],
              },
              modes: [{ mode: "hold", spot: "Deleted Spot", radius_cells: 99, hold_ms: 5000 }],
              tanks: [
                { id: "red_1", name: "Red 1", team: "red", x: 8, y: 128, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
                { id: "red_2", name: "Red 2", team: "red", x: 8, y: 128, heading_mdeg: -45000, unit: "tacsim.unit.line_tank" },
                { id: "red_3", name: "Red 3", team: "red", x: 90, y: 128, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
                { id: "blue_1", name: "Blue 1", team: "blue", x: 248, y: 128, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
              ],
            },
          },
        },
      };

      const arBefore = analyzeArenaReadiness(arDoc);
      expect(arBefore.isArenaPack).toBe(arSec.beforeHeal.isArenaPack);
      expect(arBefore.redSpawnCount).toBe(arSec.beforeHeal.redSpawnCount);
      expect(arBefore.blueSpawnCount).toBe(arSec.beforeHeal.blueSpawnCount);
      expect(arBefore.waypointNodeCount).toBe(arSec.beforeHeal.waypointNodeCount);
      expect(arBefore.waypointEdgeCount).toBe(arSec.beforeHeal.waypointEdgeCount);
      expect(arBefore.componentCount).toBe(arSec.beforeHeal.componentCount);
      expect(arBefore.keySpotCount).toBe(arSec.beforeHeal.keySpotCount);
      expect(arBefore.holdModeCount).toBe(arSec.beforeHeal.holdModeCount);
      expect(arBefore.totalErrors).toBe(arSec.beforeHeal.totalErrors);
      expect(arBefore.totalWarnings).toBe(arSec.beforeHeal.totalWarnings);
      expect(arBefore.autoFixableCount).toBe(arSec.beforeHeal.autoFixableCount);
      expect(arBefore.manualActionCount).toBe(arSec.beforeHeal.manualActionCount);
      expect(arBefore.readinessScore).toBe(arSec.beforeHeal.readinessScore);
      expect(arBefore.grade).toBe(arSec.beforeHeal.grade);
      expect(arBefore.readyForRelease).toBe(arSec.beforeHeal.readyForRelease);

      const arHeal = healArenaFull(arDoc);
      expect(arHeal.changed).toBe(arSec.afterHeal.changed);
      expect(arHeal.synthesizedAnchors).toBe(arSec.afterHeal.synthesizedAnchors);
      expect(arHeal.connectedOffRoadSpots).toBe(arSec.afterHeal.connectedOffRoadSpots);
      expect(arHeal.healedGraphAndSpawns).toBe(arSec.afterHeal.healedGraphAndSpawns);
      expect(arHeal.balancedFairnessFixes).toBe(arSec.afterHeal.balancedFairnessFixes);
      expect(arHeal.totalActions).toBe(arSec.afterHeal.totalActions);

      const arAfter = arHeal.afterReadiness;
      expect(arAfter.redSpawnCount).toBe(arSec.afterHeal.redSpawnCountAfter);
      expect(arAfter.blueSpawnCount).toBe(arSec.afterHeal.blueSpawnCountAfter);
      expect(arAfter.waypointNodeCount).toBe(arSec.afterHeal.waypointNodeCountAfter);
      expect(arAfter.waypointEdgeCount).toBe(arSec.afterHeal.waypointEdgeCountAfter);
      expect(arAfter.componentCount).toBe(arSec.afterHeal.componentCountAfter);
      expect(arAfter.routeHealthScore).toBe(arSec.afterHeal.routeHealthScoreAfter);
      expect(arAfter.matchFairnessScore).toBe(arSec.afterHeal.matchFairnessScoreAfter);
      expect(arAfter.totalErrors).toBe(arSec.afterHeal.totalErrorsAfter);
      expect(arAfter.totalWarnings).toBe(arSec.afterHeal.totalWarningsAfter);
      expect(arAfter.autoFixableCount).toBe(arSec.afterHeal.autoFixableCountAfter);
      expect(arAfter.readinessScore).toBe(arSec.afterHeal.readinessScoreAfter);
      expect(arAfter.grade).toBe(arSec.afterHeal.gradeAfter);
      expect(arAfter.readyForRelease).toBe(arSec.afterHeal.readyForReleaseAfter);
      expect(healArenaFull(arHeal.doc).changed).toBe(arSec.afterHeal.secondRunChanged);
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
      expect(gcrBefore.grade).toBe(gcrSec.beforeHeal.grade);
      expect(gcrBefore.readyForRelease).toBe(gcrSec.beforeHeal.readyForRelease);

      const gcrHeal = healGoodsCatalogFull(gcrDoc);
      expect(gcrHeal.changed).toBe(gcrSec.afterHeal.changed);
      expect(gcrHeal.synthesizedMeasuresAndConsumables).toBe(gcrSec.afterHeal.synthesizedMeasuresAndConsumables);
      expect(gcrHeal.repairedMeasuresAndIds).toBe(gcrSec.afterHeal.repairedMeasuresAndIds);
      expect(gcrHeal.clampedExtremeDensities).toBe(gcrSec.afterHeal.clampedExtremeDensities);
      expect(gcrHeal.normalizedPriceTiers).toBe(gcrSec.afterHeal.normalizedPriceTiers);
      expect(gcrHeal.totalActions).toBe(gcrSec.afterHeal.totalActions);

      const gcrAfter = gcrHeal.afterReadiness;
      expect(gcrAfter.totalGoods).toBe(gcrSec.afterHeal.totalGoodsAfter);
      expect(gcrAfter.hasRequiredMeasures).toBe(gcrSec.afterHeal.hasRequiredMeasuresAfter);
      expect(gcrAfter.hasPropellant).toBe(gcrSec.afterHeal.hasPropellantAfter);
      expect(gcrAfter.hasProvisions).toBe(gcrSec.afterHeal.hasProvisionsAfter);
      expect(gcrAfter.economyScore).toBe(gcrSec.afterHeal.economyScoreAfter);
      expect(gcrAfter.valueChainScore).toBe(gcrSec.afterHeal.valueChainScoreAfter);
      expect(gcrAfter.totalErrors).toBe(gcrSec.afterHeal.totalErrorsAfter);
      expect(gcrAfter.totalWarnings).toBe(gcrSec.afterHeal.totalWarningsAfter);
      expect(gcrAfter.autoFixableCount).toBe(gcrSec.afterHeal.autoFixableCountAfter);
      expect(gcrAfter.readinessScore).toBe(gcrSec.afterHeal.readinessScoreAfter);
      expect(gcrAfter.grade).toBe(gcrSec.afterHeal.gradeAfter);
      expect(gcrAfter.readyForRelease).toBe(gcrSec.afterHeal.readyForReleaseAfter);

      const gcrGoodsAfter = (
        gcrHeal.doc as {
          goods: Array<{ id: string; reference_major: number; measures: Record<string, number> }>;
        }
      ).goods;
      const gcrOsmium = gcrGoodsAfter.find((g) => g.id === "osmium_brick")!;
      const gcrMetals = gcrGoodsAfter.find((g) => g.id === "metals")!;
      expect(gcrOsmium.measures["si.volume_l"]).toBe(gcrSec.afterHeal.osmiumVolAfter);
      expect(gcrOsmium.reference_major).toBe(gcrSec.afterHeal.osmiumPriceAfter);
      expect(gcrMetals.reference_major).toBe(gcrSec.afterHeal.metalsPriceAfter);
      expect(healGoodsCatalogFull(gcrHeal.doc).changed).toBe(gcrSec.afterHeal.secondRunChanged);
    }

    // Unified Industry Facility & Supply-Chain Readiness Scorecard & 4-Stage Healer (engine #95)
    {
      const iscSec = FIXTURE.industrySupplyChainReadinessAndHealer;
      const iscGoods: GoodCatalogEntry[] = [
        { id: "metal_ore", label: "Metal Ore", family: "ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 70 },
        { id: "metals", label: "Metals", family: "metals", class: "refined", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
        { id: "carbon_ore", label: "Carbon Ore", family: "ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 50 },
        { id: "structural_alloys", label: "Structural Alloys", family: "metals", class: "refined", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
        { id: "industrial_parts", label: "Industrial Parts", family: "manufactured", class: "finished", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
      ];
      const iscBrokenDoc: JsonValue = {
        manifest: { id: "tacsim.industry.broken_golden", version: 1, kind: "rules_definition" },
        entries: {
          empty_io_job: {
            kind: "recipe",
            def: { label: "Empty Job", output_lots: "bogus", requires: [], work_units: 0, inputs: [], outputs: [] },
          },
          self_loop_job: {
            kind: "recipe",
            def: {
              label: "Self Loop",
              requires: ["tacsim.works"],
              work_units: 4,
              inputs: [
                { commodity: "carbon_ore", units: 0 },
                { commodity: "carbon_ore", units: 2 },
              ],
              outputs: [
                { commodity: "carbon_ore", units: 1 },
                { commodity: "structural_alloys", units: 3 },
              ],
            },
          },
          underwater_job: {
            kind: "recipe",
            def: {
              label: "Underwater Fittings",
              requires: ["tacsim.works"],
              work_units: 1,
              inputs: [
                { commodity: "structural_alloys", units: 8 },
                { commodity: "carbon_ore", units: 1 },
              ],
              outputs: [{ commodity: "industrial_parts", units: 5 }],
            },
          },
          exploit_job: {
            kind: "recipe",
            def: {
              label: "Exploit Print",
              requires: ["tacsim.yard"],
              work_units: 1,
              inputs: [{ commodity: "metal_ore", units: 1 }],
              outputs: [{ commodity: "industrial_parts", units: 5 }],
            },
          },
        },
      };

      const iscBefore = analyzeIndustryPackReadiness(iscBrokenDoc, iscGoods);
      expect(iscBefore.recipeCount).toBe(iscSec.brokenBefore.recipeCount);
      expect(iscBefore.facilityCount).toBe(iscSec.brokenBefore.facilityCount);
      expect(iscBefore.bottleneckCount).toBe(iscSec.brokenBefore.bottleneckCount);
      expect(iscBefore.underwaterCount).toBe(iscSec.brokenBefore.underwaterCount);
      expect(iscBefore.outlierCount).toBe(iscSec.brokenBefore.outlierCount);
      expect(iscBefore.totalErrors).toBe(iscSec.brokenBefore.totalErrors);
      expect(iscBefore.totalWarnings).toBe(iscSec.brokenBefore.totalWarnings);
      expect(iscBefore.autoFixableCount).toBe(iscSec.brokenBefore.autoFixableCount);
      expect(iscBefore.readinessScore).toBe(iscSec.brokenBefore.readinessScore);
      expect(iscBefore.grade).toBe(iscSec.brokenBefore.grade);
      expect(iscBefore.readyForRelease).toBe(iscSec.brokenBefore.readyForRelease);

      const iscHeal = healIndustryPackFull(iscBrokenDoc, iscGoods, 120, 25);
      expect(iscHeal.changed).toBe(iscSec.brokenAfter.changed);
      expect(iscHeal.stampedStarterChain).toBe(iscSec.brokenAfter.stampedStarterChain);
      expect(iscHeal.seededRecipesCount).toBe(iscSec.brokenAfter.seededRecipesCount);
      expect(iscHeal.structuralFixCount).toBe(iscSec.brokenAfter.structuralFixCount);
      expect(iscHeal.schemaFixCount).toBe(iscSec.brokenAfter.schemaFixCount);
      expect(iscHeal.underwaterFixedCount).toBe(iscSec.brokenAfter.underwaterFixedCount);
      expect(iscHeal.convergenceFixCount).toBe(iscSec.brokenAfter.convergenceFixCount);
      expect(iscHeal.totalFixes).toBe(iscSec.brokenAfter.totalFixes);

      const iscAfter = analyzeIndustryPackReadiness(iscHeal.doc, iscGoods);
      expect(iscAfter.recipeCount).toBe(iscSec.brokenAfter.recipeCountAfter);
      expect(iscAfter.facilityCount).toBe(iscSec.brokenAfter.facilityCountAfter);
      expect(iscAfter.edgeCount).toBe(iscSec.brokenAfter.edgeCountAfter);
      expect(iscAfter.intermediateCount).toBe(iscSec.brokenAfter.intermediateCountAfter);
      expect(iscAfter.bottleneckCount).toBe(iscSec.brokenAfter.bottleneckCountAfter);
      expect(iscAfter.underwaterCount).toBe(iscSec.brokenAfter.underwaterCountAfter);
      expect(iscAfter.outlierCount).toBe(iscSec.brokenAfter.outlierCountAfter);
      expect(iscAfter.maxChainDepth).toBe(iscSec.brokenAfter.maxChainDepthAfter);
      expect(iscAfter.totalErrors).toBe(iscSec.brokenAfter.totalErrorsAfter);
      expect(iscAfter.totalWarnings).toBe(iscSec.brokenAfter.totalWarningsAfter);
      expect(iscAfter.autoFixableCount).toBe(iscSec.brokenAfter.autoFixableCountAfter);
      expect(iscAfter.readinessScore).toBe(iscSec.brokenAfter.readinessScoreAfter);
      expect(iscAfter.grade).toBe(iscSec.brokenAfter.gradeAfter);
      expect(iscAfter.readyForRelease).toBe(iscSec.brokenAfter.readyForReleaseAfter);
      const iscHealedEntries = (
        iscHeal.doc as {
          entries: Record<string, { def: { work_units: number; outputs: Array<{ units: number }> } }>;
        }
      ).entries;
      expect(iscHealedEntries.underwater_job?.def.outputs[0]?.units).toBe(iscSec.brokenAfter.underwaterOutUnitsAfter);
      expect(iscHealedEntries.underwater_job?.def.work_units).toBe(iscSec.brokenAfter.underwaterWorkUnitsAfter);
      expect(iscHealedEntries.exploit_job?.def.work_units).toBe(iscSec.brokenAfter.exploitWorkUnitsAfter);
      expect(healIndustryPackFull(iscHeal.doc, iscGoods, 120, 25).changed).toBe(iscSec.brokenAfter.secondRunChanged);

      // Empty pack bootstrap
      const iscEmptyDoc: JsonValue = {
        manifest: { id: "tacsim.industry.empty", version: 1, kind: "rules_definition" },
        entries: {},
      };
      const iscEB = analyzeIndustryPackReadiness(iscEmptyDoc, iscGoods);
      expect(iscEB.recipeCount).toBe(iscSec.emptyBefore.recipeCount);
      expect(iscEB.totalErrors).toBe(iscSec.emptyBefore.totalErrors);
      expect(iscEB.totalWarnings).toBe(iscSec.emptyBefore.totalWarnings);
      expect(iscEB.autoFixableCount).toBe(iscSec.emptyBefore.autoFixableCount);
      expect(iscEB.readinessScore).toBe(iscSec.emptyBefore.readinessScore);
      expect(iscEB.grade).toBe(iscSec.emptyBefore.grade);
      expect(iscEB.readyForRelease).toBe(iscSec.emptyBefore.readyForRelease);

      const iscEH = healIndustryPackFull(iscEmptyDoc, iscGoods, 120, 25);
      expect(iscEH.changed).toBe(iscSec.emptyAfter.changed);
      expect(iscEH.stampedStarterChain).toBe(iscSec.emptyAfter.stampedStarterChain);
      expect(iscEH.seededRecipesCount).toBe(iscSec.emptyAfter.seededRecipesCount);
      expect(iscEH.totalFixes).toBe(iscSec.emptyAfter.totalFixes);
      const iscEA = analyzeIndustryPackReadiness(iscEH.doc, iscGoods);
      expect(iscEA.recipeCount).toBe(iscSec.emptyAfter.recipeCountAfter);
      expect(iscEA.maxChainDepth).toBe(iscSec.emptyAfter.maxChainDepthAfter);
      expect(iscEA.bottleneckCount).toBe(iscSec.emptyAfter.bottleneckCountAfter);
      expect(iscEA.readinessScore).toBe(iscSec.emptyAfter.readinessScoreAfter);
      expect(iscEA.grade).toBe(iscSec.emptyAfter.gradeAfter);
      expect(iscEA.readyForRelease).toBe(iscSec.emptyAfter.readyForReleaseAfter);
      expect(healIndustryPackFull(iscEH.doc, iscGoods, 120, 25).changed).toBe(iscSec.emptyAfter.secondRunChanged);

      // Multi-hop BOM cycle detection
      const iscCycleDoc: JsonValue = {
        manifest: { id: "tacsim.industry.cycle", version: 1, kind: "rules_definition" },
        entries: {
          step_a: {
            kind: "recipe",
            def: {
              label: "Step A",
              requires: ["tacsim.works"],
              work_units: 4,
              inputs: [{ commodity: "metals", units: 1 }],
              outputs: [{ commodity: "structural_alloys", units: 1 }],
            },
          },
          step_b: {
            kind: "recipe",
            def: {
              label: "Step B",
              requires: ["tacsim.works"],
              work_units: 4,
              inputs: [{ commodity: "structural_alloys", units: 1 }],
              outputs: [{ commodity: "metals", units: 2 }],
            },
          },
        },
      };
      const iscCycleRep = analyzeIndustryPackReadiness(iscCycleDoc, iscGoods);
      expect(iscCycleRep.bomCycleCommodities).toEqual(iscSec.cyclePack.bomCycleCommodities);
      expect(iscCycleRep.totalErrors).toBe(iscSec.cyclePack.totalErrors);
      expect(iscCycleRep.autoFixableCount).toBe(iscSec.cyclePack.autoFixableCount);
      expect(iscCycleRep.readyForRelease).toBe(iscSec.cyclePack.readyForRelease);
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
      expect(ccrBefore.grade).toBe(ccrSec.brokenBefore.grade);
      expect(ccrBefore.readyForRelease).toBe(ccrSec.brokenBefore.readyForRelease);

      const ccrHeal = healCharterPackFull(ccrBrokenDoc, ccrPorts);
      expect(ccrHeal.changed).toBe(ccrSec.brokenAfter.changed);
      expect(ccrHeal.bootstrappedContractsCount).toBe(ccrSec.brokenAfter.bootstrappedContractsCount);
      expect(ccrHeal.synthesizedNpcCount).toBe(ccrSec.brokenAfter.synthesizedNpcCount);
      expect(ccrHeal.reboundPortCount).toBe(ccrSec.brokenAfter.reboundPortCount);
      expect(ccrHeal.repairedContractCount).toBe(ccrSec.brokenAfter.repairedContractCount);
      expect(ccrHeal.expandedFlatFareCount).toBe(ccrSec.brokenAfter.expandedFlatFareCount);
      expect(ccrHeal.seededCoverageCount).toBe(ccrSec.brokenAfter.seededCoverageCount);
      expect(ccrHeal.totalActions).toBe(ccrSec.brokenAfter.totalActions);

      const ccrAfter = analyzeCharterPackReadiness(ccrHeal.doc, ccrPorts);
      expect(ccrAfter.crewCount).toBe(ccrSec.brokenAfter.crewCountAfter);
      expect(ccrAfter.passengerCount).toBe(ccrSec.brokenAfter.passengerCountAfter);
      expect(ccrAfter.coveredDutyCount).toBe(ccrSec.brokenAfter.coveredDutyCountAfter);
      expect(ccrAfter.dutyCoveragePct).toBe(ccrSec.brokenAfter.dutyCoveragePctAfter);
      expect(ccrAfter.returnCoveragePct).toBe(ccrSec.brokenAfter.returnCoveragePctAfter);
      expect(ccrAfter.avgHeadroomPct).toBe(ccrSec.brokenAfter.avgHeadroomPctAfter);
      expect(ccrAfter.flatFareCount).toBe(ccrSec.brokenAfter.flatFareCountAfter);
      expect(ccrAfter.orphanNpcCount).toBe(ccrSec.brokenAfter.orphanNpcCountAfter);
      expect(ccrAfter.unknownPortCount).toBe(ccrSec.brokenAfter.unknownPortCountAfter);
      expect(ccrAfter.totalErrors).toBe(ccrSec.brokenAfter.totalErrorsAfter);
      expect(ccrAfter.totalWarnings).toBe(ccrSec.brokenAfter.totalWarningsAfter);
      expect(ccrAfter.autoFixableCount).toBe(ccrSec.brokenAfter.autoFixableCountAfter);
      expect(ccrAfter.readinessScore).toBe(ccrSec.brokenAfter.readinessScoreAfter);
      expect(ccrAfter.grade).toBe(ccrSec.brokenAfter.gradeAfter);
      expect(ccrAfter.readyForRelease).toBe(ccrSec.brokenAfter.readyForReleaseAfter);
      const ccrNadiaDef = (
        ccrHeal.doc as {
          entries: Record<string, { def: { max_fare_minor: number; funding_minor: number } }>;
        }
      ).entries["passenger.nadia"]?.def;
      expect(ccrNadiaDef?.max_fare_minor).toBe(ccrSec.brokenAfter.nadiaMaxFareAfter);
      expect(ccrNadiaDef?.funding_minor).toBe(ccrSec.brokenAfter.nadiaFundingAfter);
      expect(healCharterPackFull(ccrHeal.doc, ccrPorts).changed).toBe(ccrSec.brokenAfter.secondRunChanged);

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
      expect(ccrEB.grade).toBe(ccrSec.emptyBefore.grade);
      expect(ccrEB.readyForRelease).toBe(ccrSec.emptyBefore.readyForRelease);

      const ccrEH = healCharterPackFull(ccrEmptyDoc, ccrPorts);
      expect(ccrEH.changed).toBe(ccrSec.emptyAfter.changed);
      expect(ccrEH.bootstrappedContractsCount).toBe(ccrSec.emptyAfter.bootstrappedContractsCount);
      expect(ccrEH.seededCoverageCount).toBe(ccrSec.emptyAfter.seededCoverageCount);
      expect(ccrEH.totalActions).toBe(ccrSec.emptyAfter.totalActions);
      const ccrEA = analyzeCharterPackReadiness(ccrEH.doc, ccrPorts);
      expect(ccrEA.crewCount).toBe(ccrSec.emptyAfter.crewCountAfter);
      expect(ccrEA.passengerCount).toBe(ccrSec.emptyAfter.passengerCountAfter);
      expect(ccrEA.dutyCoveragePct).toBe(ccrSec.emptyAfter.dutyCoveragePctAfter);
      expect(ccrEA.returnCoveragePct).toBe(ccrSec.emptyAfter.returnCoveragePctAfter);
      expect(ccrEA.readinessScore).toBe(ccrSec.emptyAfter.readinessScoreAfter);
      expect(ccrEA.grade).toBe(ccrSec.emptyAfter.gradeAfter);
      expect(ccrEA.readyForRelease).toBe(ccrSec.emptyAfter.readyForReleaseAfter);
      expect(healCharterPackFull(ccrEH.doc, ccrPorts).changed).toBe(ccrSec.emptyAfter.secondRunChanged);
    }

    // Unified Relay Service & Proving Conduct Readiness Scorecard & 2-Format Healer (engine #97)
    {
      const rcrSec = FIXTURE.relayConductSuiteReadinessAndHealer;
      const rcrCatalog: CatalogData = {
        ...emptyCatalog(),
        ports: [
          { id: "ceres_port", venue: "ceres", location: "ceres", area: "belt", rooms: {}, orgs: [], vendors: [] },
          { id: "luna_port", venue: "luna", location: "luna", area: "earth", rooms: {}, orgs: [], vendors: [] },
        ],
        units: [
          {
            pack_id: "tacsim.unit.line_tank",
            repo_path: "units/line_tank.json",
            unit_id: "tacsim.unit.line_tank",
            label: "Line Tank",
            class: "vehicle",
            is_ship: false,
            total_armor: 1000,
            total_internals: 200,
            section_count: 4,
            weapon_count: 2,
            interior_room_count: 0,
            dry_mass_t: 40,
          },
          {
            pack_id: "tacsim.unit.conduct_carrier",
            repo_path: "units/conduct_carrier.json",
            unit_id: "tacsim.unit.conduct_carrier",
            label: "Conduct Carrier",
            class: "vehicle",
            is_ship: false,
            total_armor: 400,
            total_internals: 200,
            section_count: 4,
            weapon_count: 0,
            interior_room_count: 1,
            dry_mass_t: 30,
          },
        ],
        goods: [
          {
            id: "metals",
            label: "Metals",
            family: "metals",
            class: "trade",
            ledger_unit: "t",
            quote_unit: "t",
            stowage: "stow.bulk",
            measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
            reference_major: 200,
          },
        ],
      };

      const rcrRelayDoc: JsonValue = {
        policy: {
          bytes_per_unit: 64,
          short_message_bytes: 512,
          burst_units: 4,
          standard_delay_s: 300,
          deferred_min_s: 120,
          window_period_s: 86400,
          window_start_s: 85000,
          window_duration_s: 3600,
        },
        scandal_title: "",
        scandal_summary: "",
        retail: { standard_minor: 500, priority_minor: 100 },
        billing: {
          tariff: { standard_minor: 10000, priority_minor: 5000, sovereign_minor: 2000 },
          governments: [
            { port: "ghost_port", institution: "bogus", government: "Ghost" },
            { port: "ghost_port", institution: "dup", government: "Ghost" },
          ],
        },
      };

      const rcrRB = analyzeRelayConductSuiteReadiness(rcrRelayDoc, "relay_service", rcrCatalog);
      expect(rcrRB.suiteKind).toBe(rcrSec.relayBefore.suiteKind);
      expect(rcrRB.itemCount).toBe(rcrSec.relayBefore.itemCount);
      expect(rcrRB.baselineCongested).toBe(rcrSec.relayBefore.baselineCongested);
      expect(rcrRB.totalErrors).toBe(rcrSec.relayBefore.totalErrors);
      expect(rcrRB.totalWarnings).toBe(rcrSec.relayBefore.totalWarnings);
      expect(rcrRB.autoFixableCount).toBe(rcrSec.relayBefore.autoFixableCount);
      expect(rcrRB.readinessScore).toBe(rcrSec.relayBefore.readinessScore);
      expect(rcrRB.grade).toBe(rcrSec.relayBefore.grade);
      expect(rcrRB.readyForRelease).toBe(rcrSec.relayBefore.readyForRelease);

      const rcrRH = healRelayConductSuite(rcrRelayDoc, "relay_service", rcrCatalog);
      expect(rcrRH.changed).toBe(rcrSec.relayAfter.changed);
      expect(rcrRH.repairedPolicyAndSchemaCount).toBe(rcrSec.relayAfter.repairedPolicyAndSchemaCount);
      expect(rcrRH.reboundCatalogRefsCount).toBe(rcrSec.relayAfter.reboundCatalogRefsCount);
      expect(rcrRH.capacityAndRoleFixesCount).toBe(rcrSec.relayAfter.capacityAndRoleFixesCount);
      expect(rcrRH.metadataAndConcessionFixesCount).toBe(rcrSec.relayAfter.metadataAndConcessionFixesCount);
      expect(rcrRH.totalActions).toBe(rcrSec.relayAfter.totalActions);
      expect(rcrRH.afterReadiness.itemCount).toBe(rcrSec.relayAfter.itemCountAfter);
      expect((rcrRH.doc as { policy: { burst_units: number } }).policy.burst_units).toBe(rcrSec.relayAfter.burstUnitsAfter);
      expect(rcrRH.afterReadiness.baselineUtilizationPct).toBe(rcrSec.relayAfter.baselineUtilizationPctAfter);
      expect(rcrRH.afterReadiness.baselineCongested).toBe(rcrSec.relayAfter.baselineCongestedAfter);
      expect(rcrRH.afterReadiness.totalErrors).toBe(rcrSec.relayAfter.totalErrorsAfter);
      expect(rcrRH.afterReadiness.totalWarnings).toBe(rcrSec.relayAfter.totalWarningsAfter);
      expect(rcrRH.afterReadiness.autoFixableCount).toBe(rcrSec.relayAfter.autoFixableCountAfter);
      expect(rcrRH.afterReadiness.readinessScore).toBe(rcrSec.relayAfter.readinessScoreAfter);
      expect(rcrRH.afterReadiness.grade).toBe(rcrSec.relayAfter.gradeAfter);
      expect(rcrRH.afterReadiness.readyForRelease).toBe(rcrSec.relayAfter.readyForReleaseAfter);
      expect(healRelayConductSuite(rcrRH.doc, "relay_service", rcrCatalog).changed).toBe(rcrSec.relayAfter.secondRunChanged);

      const rcrConductDoc: JsonValue = {
        format: 1,
        name: "",
        escort: "tacsim.unit.ghost_escort",
        carrier: "tacsim.unit.ghost_carrier",
        core: "",
        ground: "",
        cargo: {
          compartment: "cargo",
          accepts: ["stow.liquid"],
          limits: { "si.mass_kg": 500, "si.volume_l": 100 },
          commodity: "unobtainium",
          quantity: 0,
          grade: 150,
        },
        seeds: [-5, 2350, 2350],
        maximum_ms: 5000,
        cases: [],
        escort_cases: ["ghost_case"],
        transit_cases: [],
      };

      const rcrCB = analyzeRelayConductSuiteReadiness(rcrConductDoc, "proving_conduct", rcrCatalog);
      expect(rcrCB.suiteKind).toBe(rcrSec.conductBefore.suiteKind);
      expect(rcrCB.itemCount).toBe(rcrSec.conductBefore.itemCount);
      expect(rcrCB.escortCaseCount).toBe(rcrSec.conductBefore.escortCaseCount);
      expect(rcrCB.transitCaseCount).toBe(rcrSec.conductBefore.transitCaseCount);
      expect(rcrCB.totalErrors).toBe(rcrSec.conductBefore.totalErrors);
      expect(rcrCB.totalWarnings).toBe(rcrSec.conductBefore.totalWarnings);
      expect(rcrCB.autoFixableCount).toBe(rcrSec.conductBefore.autoFixableCount);
      expect(rcrCB.readinessScore).toBe(rcrSec.conductBefore.readinessScore);
      expect(rcrCB.grade).toBe(rcrSec.conductBefore.grade);
      expect(rcrCB.readyForRelease).toBe(rcrSec.conductBefore.readyForRelease);

      const rcrCH = healRelayConductSuite(rcrConductDoc, "proving_conduct", rcrCatalog);
      expect(rcrCH.changed).toBe(rcrSec.conductAfter.changed);
      expect(rcrCH.repairedPolicyAndSchemaCount).toBe(rcrSec.conductAfter.repairedPolicyAndSchemaCount);
      expect(rcrCH.reboundCatalogRefsCount).toBe(rcrSec.conductAfter.reboundCatalogRefsCount);
      expect(rcrCH.capacityAndRoleFixesCount).toBe(rcrSec.conductAfter.capacityAndRoleFixesCount);
      expect(rcrCH.metadataAndConcessionFixesCount).toBe(rcrSec.conductAfter.metadataAndConcessionFixesCount);
      expect(rcrCH.totalActions).toBe(rcrSec.conductAfter.totalActions);
      expect(rcrCH.afterReadiness.itemCount).toBe(rcrSec.conductAfter.itemCountAfter);
      expect(rcrCH.afterReadiness.escortCaseCount).toBe(rcrSec.conductAfter.escortCaseCountAfter);
      expect(rcrCH.afterReadiness.transitCaseCount).toBe(rcrSec.conductAfter.transitCaseCountAfter);
      expect(rcrCH.afterReadiness.totalErrors).toBe(rcrSec.conductAfter.totalErrorsAfter);
      expect(rcrCH.afterReadiness.totalWarnings).toBe(rcrSec.conductAfter.totalWarningsAfter);
      expect(rcrCH.afterReadiness.autoFixableCount).toBe(rcrSec.conductAfter.autoFixableCountAfter);
      expect(rcrCH.afterReadiness.readinessScore).toBe(rcrSec.conductAfter.readinessScoreAfter);
      expect(rcrCH.afterReadiness.grade).toBe(rcrSec.conductAfter.gradeAfter);
      expect(rcrCH.afterReadiness.readyForRelease).toBe(rcrSec.conductAfter.readyForReleaseAfter);
      expect(healRelayConductSuite(rcrCH.doc, "proving_conduct", rcrCatalog).changed).toBe(rcrSec.conductAfter.secondRunChanged);
    }

    // Unified Storefront Economics & Solvency Readiness Scorecard & 5-Stage Healer (engine #98)
    {
      const sfrSec = FIXTURE.storefrontEconomicsReadinessAndHealer;
      const sfrGoods = [
        { id: "metal_ore", reference_major: 70 },
        { id: "metals", reference_major: 200 },
        { id: "volatiles", reference_major: 100 },
      ];
      const sfrBrokenPort: Record<string, unknown> = {
        venue: "Broken Freeport",
        area: "neighborhood.broken",
        orgs: [{ id: "thin_smelter", name: "Thin Smelter", capital_major: 5000, faction: "freeport" }],
        vendors: [
          {
            org: "thin_smelter",
            stock: [{ good: "metals", qty: 200 }],
            asks: [
              { good: "metals", price_major: 100 },
              { good: "volatiles", price_major: 0 },
            ],
            bids: [
              { good: "metal_ore", price_major: 70, intake: 1000, refresh: { per_ic_day: 40, cap: 1000 } },
              { good: "metals", price_major: 220, intake: 50 },
            ],
            mill: [
              { kind: "smelt", ore: "metal_ore", into: "metals", ratio: { ore: 5, product: 2 }, per_ic_day_t: 40 },
              { kind: "smelt", ore: "metals", into: "metals", ratio: { ore: 0, product: 1 }, per_ic_day_t: 0 },
            ],
          },
          {
            org: "orphan_chandler",
            stock: [{ good: "volatiles", qty: 500 }],
            asks: [{ good: "volatiles", price_major: 100 }],
            bids: [],
          },
        ],
      };

      const sfrB = analyzePortStorefrontReadiness(sfrBrokenPort, sfrGoods, 30, 100);
      expect(sfrB.vendorCount).toBe(sfrSec.brokenBefore.vendorCount);
      expect(sfrB.orphanOrgCount).toBe(sfrSec.brokenBefore.orphanOrgCount);
      expect(sfrB.arbitrageLoopCount).toBe(sfrSec.brokenBefore.arbitrageLoopCount);
      expect(sfrB.unpricedQuoteCount).toBe(sfrSec.brokenBefore.unpricedQuoteCount);
      expect(sfrB.unstockedAskCount).toBe(sfrSec.brokenBefore.unstockedAskCount);
      expect(sfrB.invalidMillCount).toBe(sfrSec.brokenBefore.invalidMillCount);
      expect(sfrB.unprofitableMillCount).toBe(sfrSec.brokenBefore.unprofitableMillCount);
      expect(sfrB.insolventVendorCount).toBe(sfrSec.brokenBefore.insolventVendorCount);
      expect(sfrB.stockoutVendorCount).toBe(sfrSec.brokenBefore.stockoutVendorCount);
      expect(sfrB.totalErrors).toBe(sfrSec.brokenBefore.totalErrors);
      expect(sfrB.totalWarnings).toBe(sfrSec.brokenBefore.totalWarnings);
      expect(sfrB.autoFixableCount).toBe(sfrSec.brokenBefore.autoFixableCount);
      expect(sfrB.readinessScore).toBe(sfrSec.brokenBefore.readinessScore);
      expect(sfrB.grade).toBe(sfrSec.brokenBefore.grade);
      expect(sfrB.readyForRelease).toBe(sfrSec.brokenBefore.readyForRelease);

      const sfrH = healPortStorefrontFull(sfrBrokenPort, sfrGoods, "broken_port", 30, 100);
      expect(sfrH.changed).toBe(sfrSec.brokenAfter.changed);
      expect(sfrH.bootstrappedVendor).toBe(sfrSec.brokenAfter.bootstrappedVendor);
      expect(sfrH.synthesizedOrgsCount).toBe(sfrSec.brokenAfter.synthesizedOrgsCount);
      expect(sfrH.repairedMillsCount).toBe(sfrSec.brokenAfter.repairedMillsCount);
      expect(sfrH.repairedQuotesAndStockCount).toBe(sfrSec.brokenAfter.repairedQuotesAndStockCount);
      expect(sfrH.stabilizedVendorsCount).toBe(sfrSec.brokenAfter.stabilizedVendorsCount);
      expect(sfrH.restockBidsCount).toBe(sfrSec.brokenAfter.restockBidsCount);
      expect(sfrH.capitalTopUpsCount).toBe(sfrSec.brokenAfter.capitalTopUpsCount);
      expect(sfrH.totalCapitalInjectedCr).toBe(sfrSec.brokenAfter.totalCapitalInjectedCr);
      expect(sfrH.totalActions).toBe(sfrSec.brokenAfter.totalActions);
      expect(sfrH.afterReadiness.vendorCount).toBe(sfrSec.brokenAfter.vendorCountAfter);
      expect(sfrH.afterReadiness.arbitrageLoopCount).toBe(sfrSec.brokenAfter.arbitrageLoopCountAfter);
      expect(sfrH.afterReadiness.unpricedQuoteCount).toBe(sfrSec.brokenAfter.unpricedQuoteCountAfter);
      expect(sfrH.afterReadiness.unstockedAskCount).toBe(sfrSec.brokenAfter.unstockedAskCountAfter);
      expect(sfrH.afterReadiness.invalidMillCount).toBe(sfrSec.brokenAfter.invalidMillCountAfter);
      expect(sfrH.afterReadiness.unprofitableMillCount).toBe(sfrSec.brokenAfter.unprofitableMillCountAfter);
      expect(sfrH.afterReadiness.insolventVendorCount).toBe(sfrSec.brokenAfter.insolventVendorCountAfter);
      expect(sfrH.afterReadiness.stockoutVendorCount).toBe(sfrSec.brokenAfter.stockoutVendorCountAfter);
      expect(sfrH.afterReadiness.totalErrors).toBe(sfrSec.brokenAfter.totalErrorsAfter);
      expect(sfrH.afterReadiness.totalWarnings).toBe(sfrSec.brokenAfter.totalWarningsAfter);
      expect(sfrH.afterReadiness.autoFixableCount).toBe(sfrSec.brokenAfter.autoFixableCountAfter);
      expect(sfrH.afterReadiness.readinessScore).toBe(sfrSec.brokenAfter.readinessScoreAfter);
      expect(sfrH.afterReadiness.grade).toBe(sfrSec.brokenAfter.gradeAfter);
      expect(sfrH.afterReadiness.readyForRelease).toBe(sfrSec.brokenAfter.readyForReleaseAfter);
      expect(healPortStorefrontFull(sfrH.nextDef, sfrGoods, "broken_port", 30, 100).changed).toBe(sfrSec.brokenAfter.secondRunChanged);

      const sfrEmptyPort: Record<string, unknown> = {
        venue: "New Outpost",
        area: "neighborhood.outpost",
        orgs: [],
        vendors: [],
      };
      const sfrEB = analyzePortStorefrontReadiness(sfrEmptyPort, sfrGoods, 30, 50);
      expect(sfrEB.vendorCount).toBe(sfrSec.emptyBefore.vendorCount);
      expect(sfrEB.totalErrors).toBe(sfrSec.emptyBefore.totalErrors);
      expect(sfrEB.totalWarnings).toBe(sfrSec.emptyBefore.totalWarnings);
      expect(sfrEB.autoFixableCount).toBe(sfrSec.emptyBefore.autoFixableCount);
      expect(sfrEB.readinessScore).toBe(sfrSec.emptyBefore.readinessScore);
      expect(sfrEB.grade).toBe(sfrSec.emptyBefore.grade);
      expect(sfrEB.readyForRelease).toBe(sfrSec.emptyBefore.readyForRelease);

      const sfrEH = healPortStorefrontFull(sfrEmptyPort, sfrGoods, "new_outpost", 30, 50);
      expect(sfrEH.changed).toBe(sfrSec.emptyAfter.changed);
      expect(sfrEH.bootstrappedVendor).toBe(sfrSec.emptyAfter.bootstrappedVendor);
      expect(sfrEH.totalActions).toBe(sfrSec.emptyAfter.totalActions);
      expect(sfrEH.afterReadiness.vendorCount).toBe(sfrSec.emptyAfter.vendorCountAfter);
      expect(sfrEH.afterReadiness.readinessScore).toBe(sfrSec.emptyAfter.readinessScoreAfter);
      expect(sfrEH.afterReadiness.grade).toBe(sfrSec.emptyAfter.gradeAfter);
      expect(sfrEH.afterReadiness.readyForRelease).toBe(sfrSec.emptyAfter.readyForReleaseAfter);
      expect(healPortStorefrontFull(sfrEH.nextDef, sfrGoods, "new_outpost", 30, 50).changed).toBe(sfrSec.emptyAfter.secondRunChanged);
    }

    // Unified Station Release Gate Scorecard & 5-Stage Full Healer (engine #99)
    {
      const srgSec = FIXTURE.stationReleaseGateAndFullHealer;
      const srgCat = {
        ...emptyCatalog(),
        ports: [
          {
            id: "broken_freeport",
            venue: "Broken Freeport",
            location: "broken_freeport",
            area: "neighborhood.broken_freeport",
            gallery: "neighborhood.broken_freeport.room.berth_gallery",
            rooms: {
              arrivals: "neighborhood.broken_freeport.room.arrivals",
              exchange: "neighborhood.broken_freeport.room.exchange",
            },
            orgs: [],
            vendors: [],
          },
        ],
      };
      const srgBrokenDoc: JsonValue = {
        manifest: hullManifest("broken_freeport"),
        entries: {
          neighborhood: hullNeighborhood("broken_freeport", "Broken Freeport"),
          "site.hub": hullSite("Broken Hub"),
          "structure.hub": {
            kind: "structure",
            def: {
              site: "site.hub",
              footprint: HULL,
              floors: [
                { index: 0, name: "Freight Deck", z_offset_m: 0, height_m: 4.5 },
                { index: 1, name: "Concourse Deck", z_offset_m: 4.5, height_m: 4.5 },
              ],
            },
          },
          "room.arrivals": {
            kind: "room",
            def: {
              name: "Arrivals Hall",
              short_desc: "Arrival hall.",
              desc: "You see warp travelers crossing gravity plating.",
              kind: "hangar_invalid",
              surface: { floor: ["structure.hub", 1] },
              footprint: { rect: [[10, 10], [40, 35]] },
              markers: ["port.dock", "port.dock", "invalid.flag"],
              details: { "   ": "blank key", plaque: "Too short" },
            },
          },
          "room.overlap_shop": {
            kind: "room",
            def: {
              name: "Overlap Market",
              short_desc: "",
              desc: "Tiny.",
              kind: "indoor",
              access: "staff",
              surface: { floor: ["structure.hub", 1] },
              // Less than one cell of overlap: a warning, for the atlas takes it.
              footprint: { rect: [[39.6, 15], [69.6, 40]] },
              details: {},
            },
          },
          "room.orphan_bay": {
            kind: "room",
            def: {
              name: "Orphan Freight Bay",
              short_desc: "Freight bay.",
              desc: "Heavy hydraulic loaders and pallet tracks line the lower freight bay floor.",
              kind: "indoor",
              footprint: { rect: [[10, 60], [40, 85]] },
              details: {},
            },
          },
          "exit.one_way": { kind: "exit", def: { from: "room.arrivals", to: "room.overlap_shop", names: ["east"], portal: { mode: "door" } } },
          "exit.dangling": { kind: "exit", def: { from: "room.arrivals", to: "room.ghost_chamber", names: ["north", "south"], portal: { mode: "door" } } },
          "exit.self_loop": { kind: "exit", def: { from: "room.arrivals", to: "room.arrivals", names: ["spin"], portal: { mode: "door" } } },
          "item.dangling_kiosk": { kind: "item", def: { name: "Customs Kiosk", desc: "A brass-framed customs manifold.", room: "room.ghost_chamber" } },
        },
      };

      const srgB = analyzeStationReleaseGate(srgBrokenDoc, srgCat);
      expect(srgB.roomCount).toBe(srgSec.brokenBefore.roomCount);
      expect(srgB.layoutScore).toBe(srgSec.brokenBefore.layoutScore);
      expect(srgB.walkabilityScore).toBe(srgSec.brokenBefore.walkabilityScore);
      expect(srgB.evacuationScore).toBe(srgSec.brokenBefore.evacuationScore);
      expect(srgB.topologyScore).toBe(srgSec.brokenBefore.topologyScore);
      expect(srgB.proseScore).toBe(srgSec.brokenBefore.proseScore);
      expect(srgB.detailScore).toBe(srgSec.brokenBefore.detailScore);
      expect(srgB.portAccessScore).toBe(srgSec.brokenBefore.portAccessScore);
      expect(srgB.layoutErrorCount).toBe(srgSec.brokenBefore.layoutErrorCount);
      expect(srgB.errorCount).toBe(srgSec.brokenBefore.errorCount);
      expect(srgB.warningCount).toBe(srgSec.brokenBefore.warningCount);
      expect(srgB.autoFixableCount).toBe(srgSec.brokenBefore.autoFixableCount);
      expect(srgB.readinessScore).toBe(srgSec.brokenBefore.readinessScore);
      expect(srgB.grade).toBe(srgSec.brokenBefore.grade);
      expect(srgB.readyForRelease).toBe(srgSec.brokenBefore.readyForRelease);

      const srgH = healStationReleaseGateFull(srgBrokenDoc, srgCat);
      expect(srgH.healed).toBe(srgSec.brokenAfter.healed);
      expect(srgH.bootstrappedEmptyStation).toBe(srgSec.brokenAfter.bootstrappedEmptyStation);
      expect(srgH.layoutSchemaFixes).toBe(srgSec.brokenAfter.layoutSchemaFixes);
      expect(srgH.portAccessFixes).toBe(srgSec.brokenAfter.portAccessFixes);
      expect(srgH.walkabilityFixes).toBe(srgSec.brokenAfter.walkabilityFixes);
      expect(srgH.emergencyHatchesAdded).toBe(srgSec.brokenAfter.emergencyHatchesAdded);
      expect(srgH.proseFixes).toBe(srgSec.brokenAfter.proseFixes);
      expect(srgH.detailFixes).toBe(srgSec.brokenAfter.detailFixes);
      expect(srgH.totalActions).toBe(srgSec.brokenAfter.totalActions);
      expect(srgH.reportAfter.roomCount).toBe(srgSec.brokenAfter.roomCountAfter);
      expect(srgH.reportAfter.layoutScore).toBe(srgSec.brokenAfter.layoutScoreAfter);
      expect(srgH.reportAfter.walkabilityScore).toBe(srgSec.brokenAfter.walkabilityScoreAfter);
      expect(srgH.reportAfter.evacuationScore).toBe(srgSec.brokenAfter.evacuationScoreAfter);
      expect(srgH.reportAfter.topologyScore).toBe(srgSec.brokenAfter.topologyScoreAfter);
      expect(srgH.reportAfter.proseScore).toBe(srgSec.brokenAfter.proseScoreAfter);
      expect(srgH.reportAfter.detailScore).toBe(srgSec.brokenAfter.detailScoreAfter);
      expect(srgH.reportAfter.portAccessScore).toBe(srgSec.brokenAfter.portAccessScoreAfter);
      expect(srgH.reportAfter.errorCount).toBe(srgSec.brokenAfter.errorCountAfter);
      // The hall is public here, so the gate also advises on it as the one way through.
      const srgWarnings = srgH.reportAfter.findings.filter(
        (f) => f.severity === "warning" && f.code !== "STRUCTURAL_CHOKE_ADVISORY",
      );
      expect(srgWarnings).toHaveLength(srgSec.brokenAfter.warningCountAfter);
      expect(srgH.reportAfter.autoFixableCount).toBe(srgSec.brokenAfter.autoFixableCountAfter);
      expect(srgH.reportAfter.readinessScore).toBe(srgSec.brokenAfter.readinessScoreAfter);
      expect(srgH.reportAfter.grade).toBe(srgSec.brokenAfter.gradeAfter);
      expect(srgH.reportAfter.readyForRelease).toBe(srgSec.brokenAfter.readyForReleaseAfter);
      expect(healStationReleaseGateFull(srgH.doc, srgCat).healed).toBe(srgSec.brokenAfter.secondRunHealed);

      const srgEmptyDoc: JsonValue = {
        manifest: hullManifest("blank_outpost"),
        entries: {
          neighborhood: hullNeighborhood("blank_outpost", "Blank Outpost"),
          "site.outpost": hullSite("Outpost Core"),
          "structure.outpost": { kind: "structure", def: { site: "site.outpost", footprint: HULL, floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4.5 }] } },
        },
      };
      const srgEB = analyzeStationReleaseGate(srgEmptyDoc, null);
      expect(srgEB.roomCount).toBe(srgSec.emptyBefore.roomCount);
      expect(srgEB.errorCount).toBe(srgSec.emptyBefore.errorCount);
      expect(srgEB.warningCount).toBe(srgSec.emptyBefore.warningCount);
      expect(srgEB.autoFixableCount).toBe(srgSec.emptyBefore.autoFixableCount);
      expect(srgEB.readinessScore).toBe(srgSec.emptyBefore.readinessScore);
      expect(srgEB.grade).toBe(srgSec.emptyBefore.grade);
      expect(srgEB.readyForRelease).toBe(srgSec.emptyBefore.readyForRelease);

      const srgEH = healStationReleaseGateFull(srgEmptyDoc, null);
      expect(srgEH.healed).toBe(srgSec.emptyAfter.healed);
      expect(srgEH.bootstrappedEmptyStation).toBe(srgSec.emptyAfter.bootstrappedEmptyStation);
      expect(srgEH.totalActions).toBe(srgSec.emptyAfter.totalActions);
      expect(srgEH.reportAfter.roomCount).toBe(srgSec.emptyAfter.roomCountAfter);
      expect(srgEH.reportAfter.readinessScore).toBe(srgSec.emptyAfter.readinessScoreAfter);
      expect(srgEH.reportAfter.grade).toBe(srgSec.emptyAfter.gradeAfter);
      expect(srgEH.reportAfter.readyForRelease).toBe(srgSec.emptyAfter.readyForReleaseAfter);
      expect(healStationReleaseGateFull(srgEH.doc, null).healed).toBe(srgSec.emptyAfter.secondRunHealed);
    }

    // Cross-Workspace Multi-Pack Content Quality Rollup & 1-Click Batch Studio Healer (engine #100 — Century Milestone)
    {
      const wqrSec = FIXTURE.workspaceMultiPackQualityRollupAndHealer;
      const wqrFiles: WorkspaceQualityFileInput[] = [
        {
          id: "neighborhood.broken_hub",
          repoPath: "atlas/neighborhood.broken_hub.json",
          currentDoc: {
            manifest: hullManifest("broken_hub"),
            entries: {
              neighborhood: hullNeighborhood("broken_hub", "Broken Hub"),
              "site.hub": hullSite("Hub"),
              "structure.hub": {
                kind: "structure",
                def: { site: "site.hub", footprint: HULL, floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4.5 }] },
              },
              "room.dock": {
                kind: "room",
                def: {
                  name: "Main Dock",
                  short_desc: "",
                  desc: "You see warp hulls landing on gravity plating.",
                  kind: "indoor",
                  surface: { floor: ["structure.hub", 0] },
                  footprint: { rect: [[0, 0], [20, 20]] },
                  markers: ["port.dock"],
                  details: {},
                },
              },
              "room.orphan": {
                kind: "room",
                def: {
                  name: "Orphan Vault",
                  short_desc: "Vault.",
                  desc: "Short.",
                  kind: "indoor",
                  surface: { floor: ["structure.hub", 0] },
                  footprint: { rect: [[40, 0], [60, 20]] },
                  details: {},
                },
              },
            },
          },
        },
        {
          id: "tacsim.goods.table",
          repoPath: "market/goods.json",
          currentDoc: {
            version: 10,
            measures: [],
            goods: [
              {
                id: "metals",
                label: "Metals",
                family: "metals",
                class: "trade",
                ledger_unit: "t",
                quote_unit: "t",
                stowage: "stow.bulk",
                measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
                reference_major: 0,
              },
            ],
          },
        },
        {
          id: "tacsim.market.workshop_tariff",
          repoPath: "market/workshop_tariff.json",
          currentDoc: {
            version: 99,
            tariff: {
              cost_per_structural_point_repair: 0,
              duration_ic_per_structural_point_repair: 36,
              base_cost_reconstruct_section: 80000,
              base_duration_ic_reconstruct_section: 28800,
              cost_repair_component: 20000,
              duration_ic_repair_component: 7200,
              labor_cost_replace_component: 40000,
              duration_ic_replace_component: 14400,
              cost_per_ammo_round: 25,
              duration_ic_rearm_component: 1800,
              min_multiplier_permille: 2500,
              max_multiplier_permille: 500,
            },
          },
        },
        {
          id: "tacsim.relays.service",
          repoPath: "relays/service-v1.json",
          currentDoc: {
            policy: {
              version: 1,
              bytes_per_unit: 128,
              short_message_bytes: 64,
              burst_units: 1,
              standard_delay_s: 600,
              deferred_min_s: 300,
              window_period_s: 86400,
              window_start_s: 0,
              window_duration_s: 3600,
              aging_s: 0,
            },
            scandal_title: "",
            scandal_summary: "",
            retail: { version: 1, standard_minor: 500, priority_minor: 100, quote_secs: 0, reservation_secs: 60 },
            billing: {
              tariff: { version: 1, period_secs: 86400, standard_minor: 5000, priority_minor: 2000, sovereign_minor: 1000, quote_secs: 0 },
              governments: [],
            },
          },
        },
        {
          id: "minds/patrol.rhai",
          repoPath: "minds/patrol.rhai",
          currentDoc: { kind: "mind_script", source: "fn think() {}\n" },
        },
      ];

      const wqrB = analyzeWorkspaceQualityRollup(wqrFiles, null);
      expect(wqrB.totalFiles).toBe(wqrSec.before.totalFiles);
      expect(wqrB.auditedFiles).toBe(wqrSec.before.auditedFiles);
      expect(wqrB.unsupportedFiles).toBe(wqrSec.before.unsupportedFiles);
      expect(wqrB.passingFiles).toBe(wqrSec.before.passingFiles);
      expect(wqrB.blockedFiles).toBe(wqrSec.before.blockedFiles);
      expect(wqrB.healableFiles).toBe(wqrSec.before.healableFiles);
      expect(wqrB.totalErrors).toBe(wqrSec.before.totalErrors);
      expect(wqrB.totalWarnings).toBe(wqrSec.before.totalWarnings);
      expect(wqrB.totalAutoFixable).toBe(wqrSec.before.totalAutoFixable);
      expect(wqrB.lowestScore).toBe(wqrSec.before.lowestScore);
      expect(wqrB.averageScore).toBe(wqrSec.before.averageScore);
      expect(wqrB.overallScore).toBe(wqrSec.before.overallScore);
      expect(wqrB.overallGrade).toBe(wqrSec.before.overallGrade);
      expect(wqrB.readyForRelease).toBe(wqrSec.before.readyForRelease);
      expect(wqrB.worstFileId).toBe(wqrSec.before.worstFileId);
      expect(wqrB.rows.map((r) => r.id)).toEqual(wqrSec.before.rowOrder);

      const wqrH = healWorkspaceStagedPacks(wqrFiles, null);
      expect(wqrH.healed).toBe(wqrSec.after.healed);
      expect(wqrH.healedFilesCount).toBe(wqrSec.after.healedFilesCount);
      expect(wqrH.totalActions).toBe(wqrSec.after.totalActions);
      expect(wqrH.scoreBefore).toBe(wqrSec.after.scoreBefore);
      expect(wqrH.scoreAfter).toBe(wqrSec.after.scoreAfter);
      expect(wqrH.gradeBefore).toBe(wqrSec.after.gradeBefore);
      expect(wqrH.gradeAfter).toBe(wqrSec.after.gradeAfter);
      expect(wqrH.healedFiles.map((f) => f.id)).toEqual(wqrSec.after.healedIds);
      expect(wqrH.healedFiles.map((f) => f.actionsCount)).toEqual(wqrSec.after.perFileActions);
      expect(wqrH.reportAfter.passingFiles).toBe(wqrSec.after.passingFilesAfter);
      expect(wqrH.reportAfter.blockedFiles).toBe(wqrSec.after.blockedFilesAfter);
      expect(wqrH.reportAfter.totalErrors).toBe(wqrSec.after.totalErrorsAfter);
      expect(wqrH.reportAfter.totalWarnings).toBe(wqrSec.after.totalWarningsAfter);
      expect(wqrH.reportAfter.totalAutoFixable).toBe(wqrSec.after.totalAutoFixableAfter);
      expect(wqrH.reportAfter.overallScore).toBe(wqrSec.after.overallScoreAfter);
      expect(wqrH.reportAfter.overallGrade).toBe(wqrSec.after.overallGradeAfter);
      expect(wqrH.reportAfter.readyForRelease).toBe(wqrSec.after.readyForReleaseAfter);

      const wqrUpdated = new Map(wqrH.healedFiles.map((f) => [f.id, f.nextDoc]));
      const wqrNextFiles = wqrFiles.map((f) => ({
        ...f,
        currentDoc: wqrUpdated.get(f.id) ?? f.currentDoc,
      }));
      expect(healWorkspaceStagedPacks(wqrNextFiles, null).healed).toBe(wqrSec.after.secondRunHealed);
    }

    // Unified Combat Unit & Ship Design Release Gate & 4-Stage Full Healer (engine #101)
    {
      const urgSec = FIXTURE.unitShipReleaseGateAndFullHealer;
      const urgShipDoc: JsonValue = {
        manifest: { id: "tacsim.pack.broken_ship", version: 1, kind: "rules_definition", requires: [] },
        entries: {
          "tacsim.unit.broken_ship": {
            kind: "unit",
            def: {
              label: "Broken Freighter",
              class: "hauler",
              sections: [
                {
                  id: "hull",
                  internals: 120,
                  facets: [
                    { id: "front", armor: 60 },
                    { id: "left", armor: 50 },
                    { id: "right", armor: 50 },
                    { id: "rear", armor: 40 },
                  ],
                  consequences: [],
                },
              ],
              components: [
                { id: "laser_a", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
                { id: "laser_a", section: "ghost_section", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
              ],
              silhouettes: [
                { band: "front", width_cm: 1200, height_cm: 600, weights: [{ section: "hull", facet: "front", weight: 50 }] },
              ],
              logistics: {
                dry_mass_t: 0,
                berths: 4,
                occupant_allowance_kg: 1500,
                payload_ceiling_kg: 90000,
                stowage: {
                  cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 120000 } },
                  propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 5000 } },
                  provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 10, "si.volume_l": 25 } },
                },
                drive: { class: "coast_hauler", law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 20 } } },
              },
              interior: {
                airlock: "room.airlock",
                berths_slot: { room: "room.airlock", maximum_items: 1 },
                rooms: [
                  { id: "room.airlock", name: "Airlock", kind: "walkable", desc: "Main ship airlock." },
                  { id: "room.bridge", name: "Bridge", kind: "walkable", desc: "Flight bridge." },
                  { id: "room.isolated", name: "Isolated Bay", kind: "walkable", desc: "Sealed bay." },
                ],
                exits: [{ from: "room.airlock", to: "room.bridge", name: "bridge" }],
              },
            },
          },
        },
      };

      const urgSB = analyzeUnitReleaseGate(urgShipDoc, "inner_corridor");
      expect(urgSB.isShip).toBe(urgSec.shipBefore.isShip);
      expect(urgSB.hasInterior).toBe(urgSec.shipBefore.hasInterior);
      expect(urgSB.hasLogistics).toBe(urgSec.shipBefore.hasLogistics);
      expect(urgSB.loadoutScore).toBe(urgSec.shipBefore.loadoutScore);
      expect(urgSB.survivabilityScore).toBe(urgSec.shipBefore.survivabilityScore);
      expect(urgSB.interiorScore).toBe(urgSec.shipBefore.interiorScore);
      expect(urgSB.flightScore).toBe(urgSec.shipBefore.flightScore);
      expect(urgSB.errorCount).toBe(urgSec.shipBefore.errorCount);
      expect(urgSB.warningCount).toBe(urgSec.shipBefore.warningCount);
      expect(urgSB.autoFixableCount).toBe(urgSec.shipBefore.autoFixableCount);
      expect(urgSB.readinessScore).toBe(urgSec.shipBefore.readinessScore);
      expect(urgSB.grade).toBe(urgSec.shipBefore.grade);
      expect(urgSB.readyForRelease).toBe(urgSec.shipBefore.readyForRelease);

      const urgSH = healUnitReleaseGateFull(urgShipDoc, "inner_corridor");
      expect(urgSH.healed).toBe(urgSec.shipAfter.healed);
      expect(urgSH.loadoutFixes).toBe(urgSec.shipAfter.loadoutFixes);
      expect(urgSH.survivabilityFixes).toBe(urgSec.shipAfter.survivabilityFixes);
      expect(urgSH.flightFixes).toBe(urgSec.shipAfter.flightFixes);
      expect(urgSH.interiorFixes).toBe(urgSec.shipAfter.interiorFixes);
      expect(urgSH.totalActions).toBe(urgSec.shipAfter.totalActions);
      expect(urgSH.reportAfter.loadoutScore).toBe(urgSec.shipAfter.loadoutScoreAfter);
      expect(urgSH.reportAfter.survivabilityScore).toBe(urgSec.shipAfter.survivabilityScoreAfter);
      expect(urgSH.reportAfter.interiorScore).toBe(urgSec.shipAfter.interiorScoreAfter);
      expect(urgSH.reportAfter.flightScore).toBe(urgSec.shipAfter.flightScoreAfter);
      expect(urgSH.reportAfter.errorCount).toBe(urgSec.shipAfter.errorCountAfter);
      expect(urgSH.reportAfter.warningCount).toBe(urgSec.shipAfter.warningCountAfter);
      expect(urgSH.reportAfter.autoFixableCount).toBe(urgSec.shipAfter.autoFixableCountAfter);
      expect(urgSH.reportAfter.readinessScore).toBe(urgSec.shipAfter.readinessScoreAfter);
      expect(urgSH.reportAfter.grade).toBe(urgSec.shipAfter.gradeAfter);
      expect(urgSH.reportAfter.readyForRelease).toBe(urgSec.shipAfter.readyForReleaseAfter);
      expect(healUnitReleaseGateFull(urgSH.doc, "inner_corridor").healed).toBe(urgSec.shipAfter.secondRunHealed);

      const urgTankDoc: JsonValue = {
        manifest: { id: "tacsim.pack.broken_tank", version: 1, kind: "rules_definition", requires: [] },
        entries: {
          "tacsim.unit.broken_tank": {
            kind: "unit",
            def: {
              label: "Broken Line Tank",
              class: "armour",
              sections: [
                {
                  id: "hull",
                  internals: 200,
                  facets: [
                    { id: "front", armor: 400 },
                    { id: "left", armor: 250 },
                    { id: "right", armor: 250 },
                    { id: "rear", armor: 150 },
                    { id: "top", armor: 100 },
                  ],
                  consequences: [],
                },
              ],
              components: [
                { id: "gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
                { id: "gun", section: "missing_turret", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
              ],
              silhouettes: [
                { band: "front", width_cm: 350, height_cm: 240, weights: [{ section: "hull", facet: "front", weight: 50 }] },
              ],
            },
          },
        },
      };

      const urgTB = analyzeUnitReleaseGate(urgTankDoc);
      expect(urgTB.isShip).toBe(urgSec.tankBefore.isShip);
      expect(urgTB.hasInterior).toBe(urgSec.tankBefore.hasInterior);
      expect(urgTB.hasLogistics).toBe(urgSec.tankBefore.hasLogistics);
      expect(urgTB.loadoutScore).toBe(urgSec.tankBefore.loadoutScore);
      expect(urgTB.survivabilityScore).toBe(urgSec.tankBefore.survivabilityScore);
      expect(urgTB.errorCount).toBe(urgSec.tankBefore.errorCount);
      expect(urgTB.warningCount).toBe(urgSec.tankBefore.warningCount);
      expect(urgTB.autoFixableCount).toBe(urgSec.tankBefore.autoFixableCount);
      expect(urgTB.readinessScore).toBe(urgSec.tankBefore.readinessScore);
      expect(urgTB.grade).toBe(urgSec.tankBefore.grade);
      expect(urgTB.readyForRelease).toBe(urgSec.tankBefore.readyForRelease);

      const urgTH = healUnitReleaseGateFull(urgTankDoc);
      expect(urgTH.healed).toBe(urgSec.tankAfter.healed);
      expect(urgTH.loadoutFixes).toBe(urgSec.tankAfter.loadoutFixes);
      expect(urgTH.survivabilityFixes).toBe(urgSec.tankAfter.survivabilityFixes);
      expect(urgTH.flightFixes).toBe(urgSec.tankAfter.flightFixes);
      expect(urgTH.interiorFixes).toBe(urgSec.tankAfter.interiorFixes);
      expect(urgTH.totalActions).toBe(urgSec.tankAfter.totalActions);
      expect(urgTH.reportAfter.readinessScore).toBe(urgSec.tankAfter.readinessScoreAfter);
      expect(urgTH.reportAfter.grade).toBe(urgSec.tankAfter.gradeAfter);
      expect(urgTH.reportAfter.readyForRelease).toBe(urgSec.tankAfter.readyForReleaseAfter);
      expect(healUnitReleaseGateFull(urgTH.doc).healed).toBe(urgSec.tankAfter.secondRunHealed);
    }

    // Full 28-Domain Workspace Quality Rollup & Multi-Domain Batch Healer (engine #102)
    {
      const w28Sec = FIXTURE.workspaceFull28DomainBatchHealer;
      const w28Files: WorkspaceQualityFileInput[] = [
        {
          id: "tacsim.unit.broken_tank",
          repoPath: "units/broken_tank.json",
          currentDoc: {
            manifest: { id: "tacsim.pack.broken_tank", version: 1, kind: "rules_definition", requires: [] },
            entries: {
              "tacsim.unit.broken_tank": {
                kind: "unit",
                def: {
                  label: "Broken Tank",
                  class: "armour",
                  sections: [
                    {
                      id: "hull",
                      internals: 200,
                      facets: [
                        { id: "front", armor: 400 },
                        { id: "left", armor: 250 },
                        { id: "right", armor: 250 },
                        { id: "rear", armor: 150 },
                        { id: "top", armor: 100 },
                      ],
                      consequences: [],
                    },
                  ],
                  components: [
                    { id: "gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
                    { id: "gun", section: "missing_turret", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
                  ],
                  silhouettes: [
                    { band: "front", width_cm: 350, height_cm: 240, weights: [{ section: "hull", facet: "front", weight: 50 }] },
                  ],
                },
              },
            },
          },
        },
        {
          id: "tacsim.tool.broken_drill",
          repoPath: "tools/broken_drill.json",
          currentDoc: {
            version: 1,
            id: "",
            label: "",
            role: { kind: "drill", power_w: 0, rate_kg_per_s: 0 },
          },
        },
        {
          id: "tacsim.resources.broken",
          repoPath: "resources.json",
          currentDoc: {
            version: 1,
            resources: [{ id: "iron_ore", label: "", code: "iron_ore", family: "metals", scale: 0 }],
          },
        },
        {
          id: "tacsim.mind.broken_manifest",
          repoPath: "minds/broken.json",
          currentDoc: {
            name: "",
            rated_class: "invalid_class",
            ops_ceiling: 0,
            api: [],
            stock: {},
          },
        },
        {
          id: "tacsim.hardware.broken",
          repoPath: "hardware/governed_hardware.json",
          currentDoc: {
            manifest: { id: "tacsim.hardware.broken", version: 1, kind: "rules_definition" },
            entries: {
              "tacsim.hardware.catalogue": { kind: "hardware_catalogue", def: { tiers: [] } },
            },
          },
        },
      ];

      const w28B = analyzeWorkspaceQualityRollup(w28Files, null);
      expect(w28B.totalFiles).toBe(w28Sec.before.totalFiles);
      expect(w28B.auditedFiles).toBe(w28Sec.before.auditedFiles);
      expect(w28B.blockedFiles).toBe(w28Sec.before.blockedFiles);
      expect(w28B.passingFiles).toBe(w28Sec.before.passingFiles);
      expect(w28B.healableFiles).toBe(w28Sec.before.healableFiles);
      expect(w28B.totalErrors).toBe(w28Sec.before.totalErrors);
      expect(w28B.totalWarnings).toBe(w28Sec.before.totalWarnings);
      expect(w28B.totalAutoFixable).toBe(w28Sec.before.totalAutoFixable);
      expect(w28B.overallScore).toBe(w28Sec.before.overallScore);
      expect(w28B.overallGrade).toBe(w28Sec.before.overallGrade);
      expect(w28B.readyForRelease).toBe(w28Sec.before.readyForRelease);
      expect(w28B.rows.map((r) => `${r.id}:${r.domain}:${r.readinessScore}`)).toEqual(w28Sec.before.domains);

      const w28H = healWorkspaceStagedPacks(w28Files, null);
      expect(w28H.healed).toBe(w28Sec.after.healed);
      expect(w28H.healedFilesCount).toBe(w28Sec.after.healedFilesCount);
      expect(w28H.totalActions).toBe(w28Sec.after.totalActions);
      expect(w28H.scoreBefore).toBe(w28Sec.after.scoreBefore);
      expect(w28H.scoreAfter).toBe(w28Sec.after.scoreAfter);
      expect(w28H.gradeBefore).toBe(w28Sec.after.gradeBefore);
      expect(w28H.gradeAfter).toBe(w28Sec.after.gradeAfter);
      expect(w28H.healedFiles.map((f) => f.id)).toEqual(w28Sec.after.healedIds);
      expect(w28H.healedFiles.map((f) => f.actionsCount)).toEqual(w28Sec.after.perFileActions);
      expect(w28H.reportAfter.blockedFiles).toBe(w28Sec.after.blockedFilesAfter);
      expect(w28H.reportAfter.passingFiles).toBe(w28Sec.after.passingFilesAfter);
      expect(w28H.reportAfter.totalErrors).toBe(w28Sec.after.totalErrorsAfter);
      expect(w28H.reportAfter.totalWarnings).toBe(w28Sec.after.totalWarningsAfter);
      expect(w28H.reportAfter.overallScore).toBe(w28Sec.after.overallScoreAfter);
      expect(w28H.reportAfter.overallGrade).toBe(w28Sec.after.overallGradeAfter);
      expect(w28H.reportAfter.readyForRelease).toBe(w28Sec.after.readyForReleaseAfter);

      const w28Updated = new Map(w28H.healedFiles.map((f) => [f.id, f.nextDoc]));
      const w28Next = w28Files.map((f) => ({
        ...f,
        currentDoc: w28Updated.get(f.id) ?? f.currentDoc,
      }));
      expect(healWorkspaceStagedPacks(w28Next, null).healed).toBe(w28Sec.after.secondRunHealed);
    }

    // Cast & NPC Pack Release Gate + 30-Domain Workspace Quality Rollup (engine #103)
    {
      const crgSec = FIXTURE.castReleaseGateAnd30DomainRollup;
      const crgCat = emptyCatalog();
      crgCat.stations.push({
        pack_id: "neighborhood.ceres_freeport",
        version: 4,
        latched_version: 4,
        rooms: [
          { id: "room.c01_berth_gallery", name: "Berth Gallery", zone: "public", tags: [], details: [] },
          { id: "room.c04_concourse", name: "Concourse", zone: "public", tags: [], details: [] },
          { id: "room.c15_maintenance", name: "Maintenance", zone: "restricted", tags: [], details: [] },
        ],
      });

      const crgCastDoc: JsonValue = {
        manifest: { id: "tacsim.cast.ceres_broken", version: 1, kind: "campaign_seed" },
        entries: {
          "lore.blank_tag": { kind: "lore", def: { tag: "", entries: [] } },
          "lore.orphan_pool": {
            kind: "lore",
            def: {
              tag: "orphan_pool",
              entries: [{ tier: "public", subject: "Notice", fact: "Standing berth tariff.", source: "" }],
            },
          },
          "npc.alpha": {
            kind: "npc",
            def: {
              name: "",
              room_pack: "neighborhood.unknown_port",
              room: "room.void",
              tier: "major",
              tags: ["ghost_tag"],
              profile: {
                persona: "Short",
                speech_style: "",
                daily_tokens: 2600,
                interfaces: ["quest", "coop"],
                command_refs: ["+a", "+b", "+c", "+d", "+e", "+f", "+g", "+h", "+i"],
                fallback: [],
              },
            },
          },
          "npc.beta": {
            kind: "npc",
            def: {
              name: "Beta Clerk",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.missing_bay",
              tier: "minor",
              tags: ["orphan_pool"],
              profile: {
                persona: "Registry clerk who stamps shipping manifests with crisp precision.",
                speech_style: "Clipped.",
                daily_tokens: 1800,
                interfaces: ["hire"],
                command_refs: [],
                fallback: ["Stand by."],
              },
            },
          },
          "npc.gamma": {
            kind: "npc",
            def: {
              name: "Gamma Clerk",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c04_concourse",
              tier: "minor",
              tags: [],
              profile: {
                persona: "Registry clerk who stamps shipping manifests with crisp precision.",
                speech_style: "Dry.",
                daily_tokens: 1800,
                interfaces: [],
                command_refs: [],
                fallback: [],
              },
            },
          },
        },
      };

      const crgRelayDoc: JsonValue = {
        manifest: { id: "tacsim.relay.broken", version: 1, kind: "campaign_seed" },
        entries: {
          network: {
            kind: "relay_network",
            def: {
              operator: "Freeport Relay",
              nodes: {
                ceres: {
                  label: "Ceres Node",
                  place: { pack: "neighborhood.ceres_freeport", entry: "room.deleted_anchor" },
                  coverage: [
                    { pack: "neighborhood.ceres_freeport", entry: "room.c04_concourse" },
                    { pack: "neighborhood.ceres_freeport", entry: "room.c04_concourse" },
                    { pack: "neighborhood.ceres_freeport", entry: "room.ghost_room" },
                  ],
                },
              },
              links: [],
            },
          },
        },
      };

      const crgGb = analyzeCastPackReleaseGate(crgCastDoc, crgCat, 3000);
      expect(crgGb.readinessScore).toBe(crgSec.gateBefore.readinessScore);
      expect(crgGb.grade).toBe(crgSec.gateBefore.grade);
      expect(crgGb.readyForRelease).toBe(crgSec.gateBefore.readyForRelease);
      expect(crgGb.errorCount).toBe(crgSec.gateBefore.errorCount);
      expect(crgGb.warningCount).toBe(crgSec.gateBefore.warningCount);
      expect(crgGb.autoFixableCount).toBe(crgSec.gateBefore.autoFixableCount);
      expect(crgGb.pillars.map((p) => p.score)).toEqual(crgSec.gateBefore.pillarScores);
      expect(crgGb.nextPriorityAction).toBe(crgSec.gateBefore.nextPriorityAction);

      const crgGh = healCastPackFull(crgCastDoc, crgCat, 3000);
      expect(crgGh.changed).toBe(crgSec.gateAfter.changed);
      expect(crgGh.placementRepaired).toBe(crgSec.gateAfter.placementRepaired);
      expect(crgGh.profilesEnriched).toBe(crgSec.gateAfter.profilesEnriched);
      expect(crgGh.lorePoolsSeeded).toBe(crgSec.gateAfter.lorePoolsSeeded);
      expect(crgGh.hygieneActions).toBe(crgSec.gateAfter.hygieneActions);
      expect(crgGh.totalActions).toBe(crgSec.gateAfter.totalActions);
      expect(crgGh.afterReadiness.readinessScore).toBe(crgSec.gateAfter.readinessScoreAfter);
      expect(crgGh.afterReadiness.grade).toBe(crgSec.gateAfter.gradeAfter);
      expect(crgGh.afterReadiness.readyForRelease).toBe(crgSec.gateAfter.readyForReleaseAfter);
      expect(crgGh.afterReadiness.errorCount).toBe(crgSec.gateAfter.errorCountAfter);
      expect(crgGh.afterReadiness.warningCount).toBe(crgSec.gateAfter.warningCountAfter);
      expect(crgGh.afterReadiness.autoFixableCount).toBe(crgSec.gateAfter.autoFixableCountAfter);
      expect(healCastPackFull(crgGh.doc, crgCat, 3000).changed).toBe(crgSec.gateAfter.secondRunChanged);

      const crgStaged: WorkspaceQualityFileInput[] = [
        { id: "tacsim.cast.ceres_broken", repoPath: "crates/tacsim/content/cast/ceres_broken.json", currentDoc: crgCastDoc },
        { id: "tacsim.relay.broken", repoPath: "crates/tacsim/content/relays/luna_ceres.json", currentDoc: crgRelayDoc },
      ];
      const crgRb = analyzeWorkspaceQualityRollup(crgStaged, crgCat);
      expect(crgRb.totalFiles).toBe(crgSec.rollupBefore.totalFiles);
      expect(crgRb.auditedFiles).toBe(crgSec.rollupBefore.auditedFiles);
      expect(crgRb.blockedFiles).toBe(crgSec.rollupBefore.blockedFiles);
      expect(crgRb.passingFiles).toBe(crgSec.rollupBefore.passingFiles);
      expect(crgRb.totalErrors).toBe(crgSec.rollupBefore.totalErrors);
      expect(crgRb.totalWarnings).toBe(crgSec.rollupBefore.totalWarnings);
      expect(crgRb.totalAutoFixable).toBe(crgSec.rollupBefore.totalAutoFixable);
      expect(crgRb.overallScore).toBe(crgSec.rollupBefore.overallScore);
      expect(crgRb.overallGrade).toBe(crgSec.rollupBefore.overallGrade);
      expect(crgRb.readyForRelease).toBe(crgSec.rollupBefore.readyForRelease);
      expect(crgRb.rows.map((r) => `${r.id}:${r.domain}:${r.readinessScore}`)).toEqual(crgSec.rollupBefore.domains);

      const crgRh = healWorkspaceStagedPacks(crgStaged, crgCat);
      expect(crgRh.healed).toBe(crgSec.rollupAfter.healed);
      expect(crgRh.healedFilesCount).toBe(crgSec.rollupAfter.healedFilesCount);
      expect(crgRh.totalActions).toBe(crgSec.rollupAfter.totalActions);
      expect(crgRh.scoreBefore).toBe(crgSec.rollupAfter.scoreBefore);
      expect(crgRh.scoreAfter).toBe(crgSec.rollupAfter.scoreAfter);
      expect(crgRh.gradeBefore).toBe(crgSec.rollupAfter.gradeBefore);
      expect(crgRh.gradeAfter).toBe(crgSec.rollupAfter.gradeAfter);
      expect(crgRh.reportAfter.blockedFiles).toBe(crgSec.rollupAfter.blockedFilesAfter);
      expect(crgRh.reportAfter.passingFiles).toBe(crgSec.rollupAfter.passingFilesAfter);
      expect(crgRh.reportAfter.totalErrors).toBe(crgSec.rollupAfter.totalErrorsAfter);
      expect(crgRh.reportAfter.totalWarnings).toBe(crgSec.rollupAfter.totalWarningsAfter);
      expect(crgRh.reportAfter.overallScore).toBe(crgSec.rollupAfter.overallScoreAfter);
      expect(crgRh.reportAfter.overallGrade).toBe(crgSec.rollupAfter.overallGradeAfter);
      expect(crgRh.reportAfter.readyForRelease).toBe(crgSec.rollupAfter.readyForReleaseAfter);

      const crgUpd = new Map(crgRh.healedFiles.map((f) => [f.id, f.nextDoc]));
      const crgNext = crgStaged.map((f) => ({
        ...f,
        currentDoc: crgUpd.get(f.id) ?? f.currentDoc,
      }));
      expect(healWorkspaceStagedPacks(crgNext, crgCat).healed).toBe(crgSec.rollupAfter.secondRunHealed);
    }

    // Unified Workspace PR Release Pipeline & Baseline-vs-Staged Quality Delta (engine #104)
    {
      const wrpSec = FIXTURE.workspaceReleasePipelineAndQualityDelta;
      const wrpGoodDrill: JsonValue = {
        version: 1,
        id: "tacsim.tool.drill_core_mk1",
        label: "Mk1 core drill",
        role: {
          drill: {
            cycle_s: 1800,
            rock_factor: 2,
            energy_cu: 2000,
            yield_t: { lean: 1, fair: 2, rich: 3 },
          },
        },
        note: "Standard Mk1 drill rig.",
      };
      const wrpBrokenDrill: JsonValue = {
        version: 1,
        id: "tacsim.tool.drill_core_mk1",
        label: "",
        role: {
          drill: {
            cycle_s: 0,
            rock_factor: 0,
            energy_cu: 0,
            yield_t: { lean: 0, fair: 0, rich: 0 },
          },
        },
      };
      const wrpCastBase: JsonValue = {
        manifest: { id: "tacsim.cast.ceres_latched", version: 2, kind: "campaign_seed" },
        entries: {
          "npc.clerk": {
            kind: "npc",
            def: {
              name: "Clerk",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c04_concourse",
              tier: "minor",
              tags: [],
              profile: {
                persona: "Short",
                speech_style: "Crisp.",
                interfaces: [],
                command_refs: [],
                fallback: [],
              },
            },
          },
        },
      };
      const wrpCastEdited: JsonValue = {
        manifest: { id: "tacsim.cast.ceres_latched", version: 2, kind: "campaign_seed" },
        entries: {
          "npc.clerk": {
            kind: "npc",
            def: {
              name: "Clerk",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c04_concourse",
              tier: "minor",
              tags: [],
              profile: {
                persona: "Short",
                speech_style: "",
                interfaces: ["quest"],
                command_refs: [],
                fallback: [],
              },
            },
          },
        },
      };
      const wrpMakeQuest = (title: string): JsonValue => ({
        manifest: {
          id: "tacsim.quests.dependent",
          version: 1,
          kind: "campaign_seed",
          requires: [{ id: "tacsim.cast.ceres_latched", version: 2 }],
        },
        entries: {
          "quest.intro": {
            kind: "quest",
            def: {
              npc: "npc.clerk",
              npc_pack: "tacsim.cast.ceres_latched",
              prerequisite: "open",
              title,
              introduction: "Check in at the concourse desk when you are ready.",
              destination: "ceres",
              checkpoints: [
                {
                  id: "cp1",
                  title: "Meet Clerk",
                  room_pack: "neighborhood.ceres_freeport",
                  room_entry: "room.c04_concourse",
                  instructions: "Speak with the clerk on duty.",
                  objective: { kind: "coop_enrolment" },
                },
              ],
              completion: "Orientation logged in the port register.",
            },
          },
        },
      });
      const wrpNewMindBroken: JsonValue = {
        name: "",
        rated_class: "invalid_class",
        ops_ceiling: 0,
        api: [],
        stock: {},
      };
      const wrpFiles: StagedWorkspaceFile[] = [
        {
          id: "tacsim.tool.regressed_drill",
          repoPath: "tools/drill_regressed.json",
          baselineDoc: wrpGoodDrill,
          currentDoc: wrpBrokenDrill,
          checked: false, digest: null, refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false,
        },
        {
          id: "tacsim.cast.ceres_latched",
          repoPath: "cast/ceres_latched.json",
          baselineDoc: wrpCastBase,
          currentDoc: wrpCastEdited,
          checked: false, digest: null, refusals: [], cascade: false, latchedVersion: 2, preserveHistorical: false,
        },
        {
          id: "tacsim.quests.dependent",
          repoPath: "quests/dependent.json",
          baselineDoc: wrpMakeQuest("Dockside Orientation"),
          currentDoc: wrpMakeQuest("Dockside Orientation (Revised)"),
          checked: false, digest: null, refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false,
        },
        {
          id: "tacsim.noise.unchanged",
          repoPath: "tools/unchanged.json",
          baselineDoc: wrpGoodDrill,
          currentDoc: wrpGoodDrill,
          checked: true, digest: "abc", refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false,
        },
        {
          id: "tacsim.mind.new_manifest",
          repoPath: "minds/new_doctrine.json",
          baselineDoc: null,
          currentDoc: wrpNewMindBroken,
          checked: false, digest: null, refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false,
        },
      ];
      const wrpPacks = [
        { id: "tacsim.cast.ceres_latched", repo_path: "cast/ceres_latched.json", version: 2 },
        { id: "tacsim.quests.dependent", repo_path: "quests/dependent.json", version: 1 },
      ];

      const wrpDb = analyzeWorkspaceQualityDelta(wrpFiles, null);
      expect(wrpDb.totalFiles).toBe(wrpSec.deltaBefore.totalFiles);
      expect(wrpDb.comparedFiles).toBe(wrpSec.deltaBefore.comparedFiles);
      expect(wrpDb.newFiles).toBe(wrpSec.deltaBefore.newFiles);
      expect(wrpDb.improvedCount).toBe(wrpSec.deltaBefore.improvedCount);
      expect(wrpDb.regressedCount).toBe(wrpSec.deltaBefore.regressedCount);
      expect(wrpDb.unchangedCount).toBe(wrpSec.deltaBefore.unchangedCount);
      expect(wrpDb.netScoreDelta).toBe(wrpSec.deltaBefore.netScoreDelta);
      expect(wrpDb.netErrorDelta).toBe(wrpSec.deltaBefore.netErrorDelta);
      expect(wrpDb.hasRegressions).toBe(wrpSec.deltaBefore.hasRegressions);
      expect(wrpDb.regressedFileIds).toEqual(wrpSec.deltaBefore.regressedFileIds);

      const wrpRes = runWorkspaceReleasePipeline(wrpFiles, null, wrpPacks);
      expect(wrpRes.changed).toBe(wrpSec.pipeline.changed);
      expect(wrpRes.qualityActionsCount).toBe(wrpSec.pipeline.qualityActionsCount);
      expect(wrpRes.prepActionsCount).toBe(wrpSec.pipeline.prepActionsCount);
      expect(wrpRes.totalActions).toBe(wrpSec.pipeline.totalActions);
      expect(wrpRes.files.length).toBe(wrpSec.pipeline.finalFileCount);
      expect(wrpRes.healedFileIds).toEqual(wrpSec.pipeline.healedFileIds);
      expect(wrpRes.updatedDocs.map((u) => u.id)).toEqual(wrpSec.pipeline.updatedDocIds);
      expect(wrpRes.prunedIds).toEqual(wrpSec.pipeline.prunedIds);
      expect(wrpRes.snapshotsEnabledIds).toEqual(wrpSec.pipeline.snapshotsEnabledIds);
      expect(wrpRes.bumpedVersionCount).toBe(wrpSec.pipeline.bumpedVersionCount);
      expect(wrpRes.pinsSyncedCount).toBe(wrpSec.pipeline.pinsSyncedCount);
      expect(wrpRes.qualityScoreBefore).toBe(wrpSec.pipeline.qualityScoreBefore);
      expect(wrpRes.qualityScoreAfter).toBe(wrpSec.pipeline.qualityScoreAfter);
      expect(wrpRes.qualityGradeBefore).toBe(wrpSec.pipeline.qualityGradeBefore);
      expect(wrpRes.qualityGradeAfter).toBe(wrpSec.pipeline.qualityGradeAfter);
      expect(wrpRes.prepScoreBefore).toBe(wrpSec.pipeline.prepScoreBefore);
      expect(wrpRes.prepScoreAfter).toBe(wrpSec.pipeline.prepScoreAfter);
      expect(wrpRes.regressionsBefore).toBe(wrpSec.pipeline.regressionsBefore);
      expect(wrpRes.regressionsAfter).toBe(wrpSec.pipeline.regressionsAfter);
      expect(wrpRes.readyForPr).toBe(wrpSec.pipeline.readyForPr);
      expect(wrpRes.suggestedTitle).toBe(wrpSec.pipeline.suggestedTitle);
      expect(wrpRes.suggestedBranchSlug).toBe(wrpSec.pipeline.suggestedBranchSlug);
      expect(wrpRes.composedPrBody.includes("### Content Studio Quality Gate (30 Domains)")).toBe(wrpSec.pipeline.hasQualitySectionInBody);
      expect(wrpRes.composedPrBody.includes("Quality Delta vs. Baseline:")).toBe(wrpSec.pipeline.hasDeltaLineInBody);

      expect(wrpRes.deltaAfter.totalFiles).toBe(wrpSec.deltaAfter.totalFiles);
      expect(wrpRes.deltaAfter.comparedFiles).toBe(wrpSec.deltaAfter.comparedFiles);
      expect(wrpRes.deltaAfter.newFiles).toBe(wrpSec.deltaAfter.newFiles);
      expect(wrpRes.deltaAfter.improvedCount).toBe(wrpSec.deltaAfter.improvedCount);
      expect(wrpRes.deltaAfter.regressedCount).toBe(wrpSec.deltaAfter.regressedCount);
      expect(wrpRes.deltaAfter.unchangedCount).toBe(wrpSec.deltaAfter.unchangedCount);
      expect(wrpRes.deltaAfter.netScoreDelta).toBe(wrpSec.deltaAfter.netScoreDelta);
      expect(wrpRes.deltaAfter.netErrorDelta).toBe(wrpSec.deltaAfter.netErrorDelta);
      expect(wrpRes.deltaAfter.hasRegressions).toBe(wrpSec.deltaAfter.hasRegressions);

      const wrpRes2 = runWorkspaceReleasePipeline(wrpRes.files, null, wrpPacks);
      expect(wrpRes2.changed).toBe(wrpSec.pipeline.secondRunChanged);
      expect(wrpRes2.totalActions).toBe(wrpSec.pipeline.secondRunTotalActions);
    }

    // Live Staged-Catalog Overlay & Cross-Pack Staged Reference Auto-Sync (engine #105)
    {
      const cpoSec = FIXTURE.stagedCatalogOverlayAndCrossPackSync;
      const cpoStationBase: JsonValue = {
        manifest: { id: "neighborhood.ceres_freeport", version: 4, kind: "neighborhood" },
        entries: {
          "room.c04_concourse": { kind: "room", def: { name: "Freeport Concourse", zone: "public" } },
          "room.c10_slack_line": { kind: "room", def: { name: "The Slack Line", zone: "public" } },
          "room.c15_maintenance": { kind: "room", def: { name: "Maintenance Bay", zone: "restricted" } },
        },
      };
      const cpoStationEdited: JsonValue = {
        manifest: { id: "neighborhood.ceres_freeport", version: 5, kind: "neighborhood" },
        entries: {
          "room.c04_concourse": { kind: "room", def: { name: "Freeport Concourse", zone: "public" } },
          "room.c10_crew_lounge": { kind: "room", def: { name: "Crew Lounge", zone: "public" } },
          "room.c15_relay_bay": { kind: "room", def: { name: "Maintenance Bay", zone: "restricted" } },
          "room.c18_customs": { kind: "room", def: { name: "Customs Desk", zone: "public" } },
        },
      };
      const cpoCastDoc: JsonValue = {
        manifest: { id: "tacsim.cast.ceres_freeport", version: 1, kind: "campaign_seed" },
        entries: {
          "npc.nadia": { kind: "npc", def: { name: "Nadia", room_pack: "neighborhood.ceres_freeport", room: "room.c10_slack_line", tier: "minor", profile: {} } },
          "npc.new_officer": { kind: "npc", def: { name: "Customs Officer", room_pack: "neighborhood.ceres_freeport", room: "room.c18_customs", tier: "minor", profile: {} } },
        },
      };
      // The quest's giver was renamed to npc.nadia: only a known rename is synced (B-160).
      const cpoCastBase = JSON.parse(
        JSON.stringify(cpoCastDoc).replace('"npc.nadia"', '"npc.deleted_giver"'),
      ) as JsonValue;
      const cpoQuestDoc: JsonValue = {
        manifest: { id: "tacsim.quests.ceres_errand", version: 1, kind: "campaign_seed" },
        entries: {
          "quest.meet_nadia": {
            kind: "quest",
            def: {
              npc: "npc.deleted_giver",
              npc_pack: "neighborhood.ceres_freeport",
              title: "Meet Nadia",
              checkpoints: [{ id: "cp1", title: "Find Nadia", room_pack: "neighborhood.ceres_freeport", room_entry: "room.c10_slack_line" }],
            },
          },
        },
      };
      const cpoRelayDoc: JsonValue = {
        manifest: { id: "tacsim.relay.luna_ceres", version: 1, kind: "campaign_seed" },
        entries: {
          network: {
            kind: "relay_network",
            def: {
              operator: "Freeport Relay",
              nodes: {
                ceres: {
                  label: "Ceres Node",
                  place: { pack: "neighborhood.ceres_freeport", entry: "room.c15_maintenance" },
                  coverage: [
                    { pack: "neighborhood.ceres_freeport", entry: "room.c04_concourse" },
                    { pack: "neighborhood.ceres_freeport", entry: "room.c10_slack_line" },
                    { pack: "neighborhood.ceres_freeport", entry: "room.c15_maintenance" },
                  ],
                },
              },
              links: [],
            },
          },
        },
      };
      const cpoGoodsBase: JsonValue = {
        version: 1,
        goods: [
          { id: "metal_ore", label: "Metal Ore", family: "ore", class: "raw", reference_major: 70 },
          { id: "metals", label: "Refined Metals", family: "metals", class: "refined", reference_major: 200 },
        ],
      };
      const cpoGoodsEdited: JsonValue = {
        version: 1,
        goods: [
          { id: "belt_metal_ore", label: "Metal Ore", family: "ore", class: "raw", reference_major: 70 },
          { id: "metals", label: "Refined Metals", family: "metals", class: "refined", reference_major: 200 },
        ],
      };
      const cpoIndDoc: JsonValue = {
        manifest: { id: "tacsim.industry.recipes", version: 1, kind: "rules_definition" },
        entries: {
          smelt_metal: {
            kind: "recipe",
            def: {
              label: "Smelt Metal",
              work_units: 8,
              inputs: [{ commodity: "metal_ore", units: 2 }],
              outputs: [{ commodity: "metals", units: 1 }],
            },
          },
        },
      };
      const cpoStaged: CrossPackOverlayFileInput[] = [
        { id: "neighborhood.ceres_freeport", repoPath: "atlas/neighborhood.ceres_freeport.json", baselineDoc: cpoStationBase, currentDoc: cpoStationEdited },
        { id: "tacsim.cast.ceres_freeport", repoPath: "cast/ceres_freeport.json", baselineDoc: cpoCastBase, currentDoc: cpoCastDoc },
        { id: "tacsim.quests.ceres_errand", repoPath: "quests/ceres_errand.json", baselineDoc: cpoQuestDoc, currentDoc: cpoQuestDoc },
        { id: "tacsim.relay.luna_ceres", repoPath: "relays/luna_ceres.json", baselineDoc: cpoRelayDoc, currentDoc: cpoRelayDoc },
        { id: "tacsim.market.goods", repoPath: "market/goods.json", baselineDoc: cpoGoodsBase, currentDoc: cpoGoodsEdited },
        { id: "tacsim.industry.recipes", repoPath: "industry/recipes-v2.json", baselineDoc: cpoIndDoc, currentDoc: cpoIndDoc },
      ];

      const cpoB = auditWorkspaceCrossPackRefs(cpoStaged, null);
      expect(cpoB.overlaySummary.overlaidStationCount).toBe(cpoSec.overlay.overlaidStationCount);
      expect(cpoB.overlaySummary.overlaidRoomCount).toBe(cpoSec.overlay.overlaidRoomCount);
      expect(cpoB.overlaySummary.overlaidNpcCount).toBe(cpoSec.overlay.overlaidNpcCount);
      expect(cpoB.overlaySummary.overlaidGoodCount).toBe(cpoSec.overlay.overlaidGoodCount);
      expect(cpoB.overlaySummary.removedRoomRefs).toEqual(cpoSec.overlay.removedRoomRefs);
      expect(cpoB.overlaySummary.removedGoodIds).toEqual(cpoSec.overlay.removedGoodIds);
      expect(cpoB.totalLinksChecked).toBe(cpoSec.before.totalLinksChecked);
      expect(cpoB.brokenLinksCount).toBe(cpoSec.before.brokenLinksCount);
      // The fixture still counts the lost giver as somebody else's fault.
      expect(cpoB.causedByStagedEditCount).toBe(cpoSec.before.causedByStagedEditCount + 1);
      expect(cpoB.autoSyncableCount).toBe(cpoSec.before.autoSyncableCount);
      expect(cpoB.consistencyScore).toBe(cpoSec.before.consistencyScore);
      expect(cpoB.grade).toBe(cpoSec.before.grade);
      expect(cpoB.clean).toBe(cpoSec.before.clean);
      expect(cpoB.findings.map((x) => `${x.code}:${x.sourceEntryId}`).sort()).toEqual(
        [...cpoSec.before.findingCodes].sort(),
      );

      const cpoS = syncWorkspaceCrossPackRefs(cpoStaged, null);
      expect(cpoS.synced).toBe(cpoSec.after.synced);
      expect(cpoS.syncedFilesCount).toBe(cpoSec.after.syncedFilesCount);
      expect(cpoS.linksRepaired).toBe(cpoSec.after.linksRepaired);
      expect(cpoS.npcRoomsSynced).toBe(cpoSec.after.npcRoomsSynced);
      expect(cpoS.questRefsSynced).toBe(cpoSec.after.questRefsSynced);
      expect(cpoS.relayRefsSynced).toBe(cpoSec.after.relayRefsSynced);
      expect(cpoS.goodRefsSynced).toBe(cpoSec.after.goodRefsSynced);
      expect(cpoS.updatedDocs.map((u) => u.id)).toEqual(cpoSec.after.updatedDocIds);
      expect(cpoS.reportAfter.brokenLinksCount).toBe(cpoSec.after.brokenLinksAfter);
      expect(cpoS.reportAfter.consistencyScore).toBe(cpoSec.after.consistencyScoreAfter);
      expect(cpoS.reportAfter.grade).toBe(cpoSec.after.gradeAfter);
      expect(cpoS.reportAfter.clean).toBe(cpoSec.after.cleanAfter);

      const cpoUpd = new Map(cpoS.updatedDocs.map((u) => [u.id, u.nextDoc]));
      expect(((cpoUpd.get("tacsim.cast.ceres_freeport") as { entries: Record<string, { def: { room: string } }> }).entries["npc.nadia"]!.def.room)).toBe(cpoSec.after.nadiaRoomAfter);
      const cpoQDef = (cpoUpd.get("tacsim.quests.ceres_errand") as { entries: Record<string, { def: { npc: string; checkpoints: Array<{ room_entry: string }> } }> }).entries["quest.meet_nadia"]!.def;
      expect(cpoQDef.npc).toBe(cpoSec.after.questGiverAfter);
      expect(cpoQDef.checkpoints[0]!.room_entry).toBe(cpoSec.after.questCheckpointRoomAfter);
      const cpoRNode = (cpoUpd.get("tacsim.relay.luna_ceres") as { entries: Record<string, { def: { nodes: { ceres: { place: { entry: string }; coverage: Array<{ entry: string }> } } } }> }).entries.network!.def.nodes.ceres;
      expect(cpoRNode.place.entry).toBe(cpoSec.after.relayPlaceAfter);
      expect(cpoRNode.coverage.map((c) => c.entry)).toEqual(cpoSec.after.relayCoverageAfter);
      const cpoRecDef = (cpoUpd.get("tacsim.industry.recipes") as { entries: Record<string, { def: { inputs: Array<{ commodity: string }> } }> }).entries.smelt_metal!.def;
      expect(cpoRecDef.inputs[0]!.commodity).toBe(cpoSec.after.recipeInputCommodityAfter);

      const cpoNext = cpoStaged.map((f) => ({ ...f, currentDoc: cpoUpd.get(f.id) ?? f.currentDoc }));
      const cpoS2 = syncWorkspaceCrossPackRefs(cpoNext, null);
      expect(cpoS2.synced).toBe(cpoSec.after.secondRunSynced);
      expect(cpoS2.linksRepaired).toBe(cpoSec.after.secondRunLinksRepaired);
    }

    // Batch Rebalance Dry-Run Safety Guard & 1-Click Auto-Heal Regressions (engine #106)
    {
      const bsgSec = FIXTURE.batchRebalanceSafetyGuardAndAutoHeal;
      const bsgGoods: JsonValue = {
        version: 10,
        measures: [
          { id: "si.mass_kg", unit: "kg", word: "mass" },
          { id: "si.volume_l", unit: "L", word: "packed volume" },
        ],
        goods: [
          { id: "metal_ore", label: "Metal Ore", family: "metals", class: "ore", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", consumable: null, reference_major: 70, measures: { "si.mass_kg": 1000, "si.volume_l": 400 } },
          { id: "metals", label: "Refined Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", consumable: null, reference_major: 200, measures: { "si.mass_kg": 1000, "si.volume_l": 400 } },
          { id: "industrial_parts", label: "Industrial Parts", family: "industrial_parts", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", consumable: null, reference_major: 400, measures: { "si.mass_kg": 1000, "si.volume_l": 2300 } },
          { id: "propellant", label: "reaction mass", family: "propellant", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.propellant", consumable: "propellant", reference_major: 40, measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
          { id: "provisions", label: "voyage provisions", family: null, class: "ship_supply", ledger_unit: "crew_day", quote_unit: "crew_day", stowage: "stow.provisions", consumable: "provisions", reference_major: 10, measures: { "si.mass_kg": 4, "si.volume_l": 10 } },
        ],
      };
      const bsgCorridor: JsonValue = {
        manifest: { id: "tacsim.lane.golden_batch", version: 1, kind: "campaign_seed" },
        entries: {
          ceres: {
            kind: "port",
            def: {
              venue: "Ceres", location: "ceres", area: "neighborhood.ceres_freeport", rooms: {},
              orgs: [{ id: "org.ceres_port", name: "Ceres Port Authority", faction: "ceres", capital_major: 100000 }],
              vendors: [{ org: "org.ceres_port", storefront: "", signatory: "", agent: "", stock: [{ good: "propellant", qty: 500, grade: 0, issue: 0 }, { good: "provisions", qty: 500, grade: 0, issue: 0 }], asks: [{ good: "propellant", price_major: 45, boards: [] }, { good: "provisions", price_major: 12, boards: [] }], bids: [] }],
            },
          },
          stickney: {
            kind: "port",
            def: {
              venue: "Stickney", location: "stickney", area: "neighborhood.stickney_yards", rooms: {},
              orgs: [{ id: "org.stickney_port", name: "Stickney Port Authority", faction: "stickney", capital_major: 100000 }],
              vendors: [{ org: "org.stickney_port", storefront: "", signatory: "", agent: "", stock: [{ good: "propellant", qty: 500, grade: 0, issue: 0 }, { good: "provisions", qty: 500, grade: 0, issue: 0 }], asks: [{ good: "propellant", price_major: 45, boards: [] }, { good: "provisions", price_major: 12, boards: [] }], bids: [] }],
            },
          },
          "route.ceres_stickney": { kind: "route", def: { from: "ceres", to: "stickney", duration_s: 864000, propellant: 40 } },
          "route.stickney_ceres": { kind: "route", def: { from: "stickney", to: "ceres", duration_s: 864000, propellant: 40 } },
        },
      };
      const bsgStaged: StagedWorkspaceFile[] = [
        { id: "tacsim.market.goods", repoPath: "market/goods.json", baselineDoc: bsgGoods, currentDoc: bsgGoods, checked: true, digest: "a", refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false },
        { id: "tacsim.lane.golden_batch", repoPath: "lane/golden_batch.json", baselineDoc: bsgCorridor, currentDoc: bsgCorridor, checked: true, digest: "b", refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false },
      ];

      const bsgPB = previewBatchMacro(bsgStaged, { kind: "scale_goods_prices", deltaPct: 300, filterText: "metal_ore" });
      const bsgGB = evaluateBatchSafetyGuard(bsgStaged, bsgPB.affectedFiles, null);
      const bsgHB = applyBatchWithRegressionHeal(bsgStaged, bsgPB.affectedFiles, null);
      expect(bsgGB.safetyVerdict).toBe(bsgSec.blockedScenario.safetyVerdict);
      expect(bsgGB.scoreBefore).toBe(bsgSec.blockedScenario.scoreBefore);
      expect(bsgGB.scoreAfter).toBe(bsgSec.blockedScenario.scoreAfter);
      expect(bsgGB.scoreDelta).toBe(bsgSec.blockedScenario.scoreDelta);
      expect(bsgGB.gradeBefore).toBe(bsgSec.blockedScenario.gradeBefore);
      expect(bsgGB.gradeAfter).toBe(bsgSec.blockedScenario.gradeAfter);
      expect(bsgGB.newErrorsCount).toBe(bsgSec.blockedScenario.newErrorsCount);
      expect(bsgGB.blockedFileIds).toEqual(bsgSec.blockedScenario.blockedFileIds);
      expect(bsgGB.regressedFileIds).toEqual(bsgSec.blockedScenario.regressedFileIds);
      expect(bsgGB.autoHealAvailable).toBe(bsgSec.blockedScenario.autoHealAvailable);
      expect(bsgHB.healActionsCount).toBe(bsgSec.blockedScenario.healActionsCount);
      expect(bsgHB.healedFileIds).toEqual(bsgSec.blockedScenario.healedFileIds);
      expect(bsgHB.resolvedRegressionsCount).toBe(bsgSec.blockedScenario.resolvedRegressionsCount);
      expect(bsgHB.safetyAfterHeal.safetyVerdict).toBe(bsgSec.blockedScenario.afterHealVerdict);
      expect(bsgHB.safetyAfterHeal.scoreAfter).toBe(bsgSec.blockedScenario.afterHealScore);
      expect(bsgHB.safetyAfterHeal.gradeAfter).toBe(bsgSec.blockedScenario.afterHealGrade);

      const bsgPC = previewBatchMacro(bsgStaged, { kind: "scale_port_org_capital", deltaPct: -90, filterText: "" });
      const bsgGC = evaluateBatchSafetyGuard(bsgStaged, bsgPC.affectedFiles, null);
      const bsgHC = applyBatchWithRegressionHeal(bsgStaged, bsgPC.affectedFiles, null);
      expect(bsgGC.safetyVerdict).toBe(bsgSec.cautionScenario.safetyVerdict);
      expect(bsgGC.scoreBefore).toBe(bsgSec.cautionScenario.scoreBefore);
      expect(bsgGC.scoreAfter).toBe(bsgSec.cautionScenario.scoreAfter);
      expect(bsgGC.scoreDelta).toBe(bsgSec.cautionScenario.scoreDelta);
      expect(bsgGC.gradeBefore).toBe(bsgSec.cautionScenario.gradeBefore);
      expect(bsgGC.gradeAfter).toBe(bsgSec.cautionScenario.gradeAfter);
      expect(bsgGC.newWarningsCount).toBe(bsgSec.cautionScenario.newWarningsCount);
      expect(bsgGC.regressedFileIds).toEqual(bsgSec.cautionScenario.regressedFileIds);
      expect(bsgGC.autoHealAvailable).toBe(bsgSec.cautionScenario.autoHealAvailable);
      expect(bsgHC.healActionsCount).toBe(bsgSec.cautionScenario.healActionsCount);
      expect(bsgHC.healedFileIds).toEqual(bsgSec.cautionScenario.healedFileIds);
      expect(bsgHC.resolvedRegressionsCount).toBe(bsgSec.cautionScenario.resolvedRegressionsCount);
      expect(bsgHC.safetyAfterHeal.safetyVerdict).toBe(bsgSec.cautionScenario.afterHealVerdict);
      expect(bsgHC.safetyAfterHeal.scoreAfter).toBe(bsgSec.cautionScenario.afterHealScore);
      expect(bsgHC.safetyAfterHeal.gradeAfter).toBe(bsgSec.cautionScenario.afterHealGrade);

      const bsgPS = previewBatchMacro(bsgStaged, { kind: "scale_goods_prices", deltaPct: 10, filterText: "industrial_parts" });
      const bsgGS = evaluateBatchSafetyGuard(bsgStaged, bsgPS.affectedFiles, null);
      expect(bsgGS.safetyVerdict).toBe(bsgSec.safeScenario.safetyVerdict);
      expect(bsgGS.scoreBefore).toBe(bsgSec.safeScenario.scoreBefore);
      expect(bsgGS.scoreAfter).toBe(bsgSec.safeScenario.scoreAfter);
      expect(bsgGS.scoreDelta).toBe(bsgSec.safeScenario.scoreDelta);
      expect(bsgGS.regressedFileIds.length).toBe(bsgSec.safeScenario.regressedCount);
    }

    // Region Biome & Locality Readiness Gate + 31-Domain Rollup + Wizard Preview (engine #107)
    {
      const rbgSec = FIXTURE.regionBiomeReadinessAnd31DomainRollup;
      const rbgBrokenBefore = analyzeRegionBiomeReadiness(rbgSec.brokenRegionDoc);
      expect(rbgBrokenBefore).toEqual(rbgSec.expectedBrokenBefore);

      const rbgBrokenHeal = healRegionBiomePack(rbgSec.brokenRegionDoc);
      const rbgBrokenHeal2 = healRegionBiomePack(rbgBrokenHeal.doc);
      expect(rbgBrokenHeal.changed).toBe(rbgSec.expectedBrokenHeal.changed);
      expect(rbgBrokenHeal.synthesizedRegions).toBe(rbgSec.expectedBrokenHeal.synthesizedRegions);
      expect(rbgBrokenHeal.repairedRegions).toBe(rbgSec.expectedBrokenHeal.repairedRegions);
      expect(rbgBrokenHeal.repairedThemes).toBe(rbgSec.expectedBrokenHeal.repairedThemes);
      expect(rbgBrokenHeal.repairedLocalities).toBe(rbgSec.expectedBrokenHeal.repairedLocalities);
      expect(rbgBrokenHeal.totalActions).toBe(rbgSec.expectedBrokenHeal.totalActions);
      expect(rbgBrokenHeal.afterReadiness).toEqual(rbgSec.expectedBrokenHeal.afterReadiness);
      expect(rbgBrokenHeal.summary).toBe(rbgSec.expectedBrokenHeal.summary);
      expect(rbgBrokenHeal2.changed).toBe(rbgSec.expectedBrokenHeal.idempotentSecondChanged);

      const rbgEmptyBefore = analyzeRegionBiomeReadiness(rbgSec.emptyRegionDoc);
      expect(rbgEmptyBefore).toEqual(rbgSec.expectedEmptyBefore);
      const rbgEmptyHeal = healRegionBiomePack(rbgSec.emptyRegionDoc);
      const rbgEmptyHeal2 = healRegionBiomePack(rbgEmptyHeal.doc);
      expect(rbgEmptyHeal.changed).toBe(rbgSec.expectedEmptyHeal.changed);
      expect(rbgEmptyHeal.synthesizedRegions).toBe(rbgSec.expectedEmptyHeal.synthesizedRegions);
      expect(rbgEmptyHeal.totalActions).toBe(rbgSec.expectedEmptyHeal.totalActions);
      expect(rbgEmptyHeal.afterReadiness).toEqual(rbgSec.expectedEmptyHeal.afterReadiness);
      expect(rbgEmptyHeal.summary).toBe(rbgSec.expectedEmptyHeal.summary);
      expect(rbgEmptyHeal2.changed).toBe(rbgSec.expectedEmptyHeal.idempotentSecondChanged);

      const rbgWiz = buildNewStationDraft({
        slug: "vesta_outpost",
        name: "Vesta Outpost",
        archetype: "orbital_hub",
        decks: 2,
        includeStarterCast: true,
        includeRegionPack: true,
      });
      rbgWiz.primary.doc = JSON.parse(mendLift(JSON.stringify(rbgWiz.primary.doc))) as JsonValue;
      const rbgWizPrev = previewWizardDraftQuality(rbgWiz, null);
      expect(rbgWizPrev.fileCount).toBe(rbgSec.expectedWizardPreview.fileCount);
      expect(rbgWizPrev.auditedCount).toBe(rbgSec.expectedWizardPreview.auditedCount);
      expect(rbgWizPrev.rollup.overallGrade).toBe(rbgSec.expectedWizardPreview.overallGrade);
      expect(rbgWizPrev.rollup.overallScore).toBe(rbgSec.expectedWizardPreview.overallScore);
      expect(rbgWizPrev.rollup.totalErrors).toBe(rbgSec.expectedWizardPreview.totalErrors);
      expect(rbgWizPrev.rollup.totalWarnings).toBe(rbgSec.expectedWizardPreview.totalWarnings);
      expect(rbgWizPrev.rollup.rows.map((r) => r.domain)).toEqual(rbgSec.expectedWizardPreview.domains);
      expect(rbgWizPrev.crossPack.grade).toBe(rbgSec.expectedWizardPreview.crossPackGrade);
      expect(rbgWizPrev.crossPack.consistencyScore).toBe(rbgSec.expectedWizardPreview.crossPackScore);
      expect(rbgWizPrev.clientAuditsClean).toBe(rbgSec.expectedWizardPreview.clientAuditsClean);
      expect(rbgWizPrev.summary).toBe(rbgSec.expectedWizardPreview.summary);

      const rbgBatch = [
        { id: "region.broken_frontier", repoPath: "atlas/region.broken_frontier.json", baselineDoc: null, currentDoc: rbgSec.brokenRegionDoc },
        { id: "tacsim.lane.test_lane", repoPath: "lane/test_lane.json", baselineDoc: null, currentDoc: rbgSec.corridorWithRegionDoc },
      ];
      const rbgRollBefore = analyzeWorkspaceQualityRollup(rbgBatch, null);
      const rbgRollHeal = healWorkspaceStagedPacks(rbgBatch, null);
      expect(rbgRollBefore.rows.map((r) => ({ id: r.id, domain: r.domain, grade: r.grade, score: r.readinessScore }))).toEqual(rbgSec.expectedMultiBatch.domains);
      expect(rbgRollBefore.overallGrade).toBe(rbgSec.expectedMultiBatch.overallGradeBefore);
      expect(rbgRollBefore.overallScore).toBe(rbgSec.expectedMultiBatch.overallScoreBefore);
      expect(rbgRollHeal.healedFilesCount).toBe(rbgSec.expectedMultiBatch.healedFilesCount);
      expect(rbgRollHeal.totalActions).toBe(rbgSec.expectedMultiBatch.totalActions);
      expect(rbgRollHeal.reportAfter.overallGrade).toBe(rbgSec.expectedMultiBatch.overallGradeAfter);
      expect(rbgRollHeal.reportAfter.overallScore).toBe(rbgSec.expectedMultiBatch.overallScoreAfter);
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
      expect(lccBefore.liveGrade).toBe(lccSec.expectedBefore.liveGrade);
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
      expect(lccFix1.beforeGrade).toBe(lccSec.expectedFix1.beforeGrade);
      expect(lccFix1.afterGrade).toBe(lccSec.expectedFix1.afterGrade);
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
      const pcvSt = cloneAndHealDocumentWithNewSlug(
        pcvSec.srcStationDoc,
        "neighborhood.ceres_dock",
        "atlas/neighborhood.ceres_dock.json",
        "pallas_dock",
        "Pallas Dock",
        null,
        [],
      );
      expect(pcvSt.beforeVerification.grade).toBe(pcvSec.expectedStation.before.grade);
      expect(pcvSt.beforeVerification.integrityScore).toBe(pcvSec.expectedStation.before.integrityScore);
      expect(pcvSt.beforeVerification.collidingEntryIds).toEqual(pcvSec.expectedStation.before.collidingEntryIds);
      expect(pcvSt.beforeVerification.leakedSlugPaths).toEqual(pcvSec.expectedStation.before.leakedSlugPaths);
      expect(pcvSt.afterVerification.grade).toBe(pcvSec.expectedStation.after.grade);
      expect(pcvSt.afterVerification.integrityScore).toBe(pcvSec.expectedStation.after.integrityScore);
      expect(pcvSt.afterVerification.collidingEntryIds).toEqual(pcvSec.expectedStation.after.collidingEntryIds);
      expect(pcvSt.afterVerification.leakedSlugPaths).toEqual(pcvSec.expectedStation.after.leakedSlugPaths);
      expect(pcvSt.afterVerification.readyToStage).toBe(pcvSec.expectedStation.after.readyToStage);
      expect(pcvSt.scrubbedSlugLeaks).toBe(pcvSec.expectedStation.scrubbedSlugLeaks);
      expect(pcvSt.remappedCollisions).toBe(pcvSec.expectedStation.remappedCollisions);
      expect(pcvSt.domainHealActions).toBe(pcvSec.expectedStation.domainHealActions);
      expect(pcvSt.totalFixes).toBe(pcvSec.expectedStation.totalFixes);
      expect(pcvSt.summary).toBe(pcvSec.expectedStation.summary);

      const pcvReg = cloneAndHealDocumentWithNewSlug(
        pcvSec.brokenRegionDoc,
        "region.old_crater",
        "atlas/region.old_crater.json",
        "juno_crater",
        "",
        null,
        [],
      );
      expect(pcvReg.beforeVerification.grade).toBe(pcvSec.expectedRegion.before.grade);
      expect(pcvReg.beforeVerification.integrityScore).toBe(pcvSec.expectedRegion.before.integrityScore);
      expect(pcvReg.afterVerification.grade).toBe(pcvSec.expectedRegion.after.grade);
      expect(pcvReg.afterVerification.integrityScore).toBe(pcvSec.expectedRegion.after.integrityScore);
      expect(pcvReg.afterVerification.readyToStage).toBe(pcvSec.expectedRegion.after.readyToStage);
      expect(pcvReg.scrubbedSlugLeaks).toBe(pcvSec.expectedRegion.scrubbedSlugLeaks);
      expect(pcvReg.remappedCollisions).toBe(pcvSec.expectedRegion.remappedCollisions);
      expect(pcvReg.domainHealActions).toBe(pcvSec.expectedRegion.domainHealActions);
      expect(pcvReg.totalFixes).toBe(pcvSec.expectedRegion.totalFixes);
      expect(pcvReg.summary).toBe(pcvSec.expectedRegion.summary);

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
        [{ id: "region.juno_crater", repoPath: "atlas/region.juno_crater.json" }],
      );
      expect(pcvColVer.packIdCollision).toBe(pcvSec.expectedCollision.packIdCollision);
      expect(pcvColVer.readyToStage).toBe(pcvSec.expectedCollision.readyToStage);
      expect(pcvColVer.grade).toBe(pcvSec.expectedCollision.grade);
      expect(pcvColVer.integrityScore).toBe(pcvSec.expectedCollision.integrityScore);
      expect(pcvColVer.summary).toBe(pcvSec.expectedCollision.summary);
    }

    // Global Cross-Pack Find-and-Replace Refactoring Workbench + Safety Guard (engine #110)
    {
      const cfrSec = FIXTURE.crossPackFindReplaceRefactor;
      const cfrStaged: StagedWorkspaceFile[] = [
        {
          id: cfrSec.stationId,
          repoPath: cfrSec.stationRepoPath,
          baselineDoc: cfrSec.stationDoc,
          currentDoc: cfrSec.stationDoc,
          checked: true,
          digest: "s",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
        {
          id: cfrSec.castId,
          repoPath: cfrSec.castRepoPath,
          baselineDoc: cfrSec.castDoc,
          currentDoc: cfrSec.castDoc,
          checked: true,
          digest: "c",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ];

      const cfrSafe = previewWorkspaceFindReplace(
        cfrStaged,
        {
          findText: cfrSec.targetRoomKey,
          replaceText: cfrSec.renamedRoomKey,
          includeKeys: true,
          exactStringOnly: false,
          matchCase: true,
          fileFilter: "",
        },
        null,
      );
      expect(cfrSafe.safetyVerdict).toBe(cfrSec.expectedSafe.safetyVerdict);
      expect(cfrSafe.affectedFilesCount).toBe(cfrSec.expectedSafe.affectedFilesCount);
      expect(cfrSafe.totalReplacements).toBe(cfrSec.expectedSafe.totalReplacements);
      expect(cfrSafe.totalKeyRenames).toBe(cfrSec.expectedSafe.totalKeyRenames);
      expect(cfrSafe.totalValueReplacements).toBe(cfrSec.expectedSafe.totalValueReplacements);
      expect(cfrSafe.crossPackScoreBefore).toBe(cfrSec.expectedSafe.crossPackScoreBefore);
      expect(cfrSafe.crossPackScoreAfter).toBe(cfrSec.expectedSafe.crossPackScoreAfter);
      expect(cfrSafe.summary).toBe(cfrSec.expectedSafe.summary);

      const cfrBroken = previewWorkspaceFindReplace(
        cfrStaged,
        {
          findText: cfrSec.targetRoomKey,
          replaceText: cfrSec.renamedRoomKey,
          includeKeys: true,
          exactStringOnly: false,
          matchCase: true,
          fileFilter: "neighborhood",
        },
        null,
      );
      expect(cfrBroken.safetyVerdict).toBe(cfrSec.expectedBrokenRef.safetyVerdict);
      expect(cfrBroken.crossPackBrokenDelta).toBe(cfrSec.expectedBrokenRef.crossPackBrokenDelta);
      expect(cfrBroken.crossPackScoreAfter).toBe(cfrSec.expectedBrokenRef.crossPackScoreAfter);
      expect(cfrBroken.summary).toBe(cfrSec.expectedBrokenRef.summary);

      const cfrCat: CatalogData = {
        ...emptyCatalog(),
        npcs: [
          {
            pack_id: cfrSec.castId,
            entry_id: cfrSec.npcKey,
            name: "Vesta Dockmaster",
            tier: "standard",
            role: "station",
            room_pack: cfrSec.stationId,
            room: cfrSec.targetRoomKey,
            quest_count: 0,
            code_bound: true,
            interfaces: [],
            command_refs: [],
            tags: [],
            code_bindings: [],
            latched: false,
          },
        ],
      };
      const cfrCode = previewWorkspaceFindReplace(
        cfrStaged,
        {
          findText: cfrSec.npcKey,
          replaceText: `${cfrSec.npcKey}_v2`,
          includeKeys: true,
          exactStringOnly: true,
          matchCase: true,
          fileFilter: "",
        },
        cfrCat,
      );
      expect(cfrCode.safetyVerdict).toBe(cfrSec.expectedCodeBound.safetyVerdict);
      expect(cfrCode.codeBoundBlocked).toBe(cfrSec.expectedCodeBound.codeBoundBlocked);
      expect(cfrCode.codeBoundMatches).toEqual(cfrSec.expectedCodeBound.codeBoundMatches);
      expect(cfrCode.summary).toBe(cfrSec.expectedCodeBound.summary);
    }

    // Unified Content Studio Release Dossier & Offline Patch Bundle Exporter (engine #111)
    {
      const urdSec = FIXTURE.unifiedReleaseDossierExporter;
      expect(computeFnv1a32Hex(urdSec.fnvTestInput)).toBe(urdSec.expectedFnvTestHex);

      const urdReadyStaged: StagedWorkspaceFile[] = [
        {
          id: "region.vesta_ridge",
          repoPath: "atlas/region.vesta_ridge.json",
          baselineDoc: urdSec.cleanRegionBase,
          currentDoc: urdSec.cleanRegionNext,
          checked: true,
          digest: "a".repeat(64),
          refusals: [],
          cascade: false,
          latchedVersion: 2,
          preserveHistorical: true,
        },
      ];
      const urdReady = buildWorkspaceReleaseDossier(urdReadyStaged, null, {
        title: "feat(atlas): update Vesta High Ridge biome",
        branchSlug: "vesta-high-ridge",
      });
      expect(urdReady.schema).toBe(urdSec.expectedReady.schema);
      expect(urdReady.suggestedTitle).toBe(urdSec.expectedReady.suggestedTitle);
      expect(urdReady.suggestedBranchSlug).toBe(urdSec.expectedReady.suggestedBranchSlug);
      expect(urdReady.overallVerdict).toBe(urdSec.expectedReady.overallVerdict);
      expect(urdReady.releaseScore).toBe(urdSec.expectedReady.releaseScore);
      expect(urdReady.releaseGrade).toBe(urdSec.expectedReady.releaseGrade);
      expect(urdReady.stagedFilesCount).toBe(urdSec.expectedReady.stagedFilesCount);
      expect(urdReady.payloadFilesCount).toBe(urdSec.expectedReady.payloadFilesCount);
      expect(urdReady.historicalSnapshotsCount).toBe(urdSec.expectedReady.historicalSnapshotsCount);
      expect(urdReady.totalBytes).toBe(urdSec.expectedReady.totalBytes);
      expect(urdReady.publishOrder).toEqual(urdSec.expectedReady.publishOrder);
      expect(urdReady.blockerReasons).toEqual(urdSec.expectedReady.blockerReasons);
      expect(urdReady.files).toEqual(urdSec.expectedReady.files);
      expect(urdReady.summary).toBe(urdSec.expectedReady.summary);
      expect(JSON.parse(urdReady.auditManifestJson).schema).toBe(urdSec.expectedReady.schema);
      expect(urdReady.offlineApplyScript).toContain("fnv1a32Hex");

      const urdBlockedStaged: StagedWorkspaceFile[] = [
        {
          id: "region.broken_shelf",
          repoPath: "atlas/region.broken_shelf.json",
          baselineDoc: null,
          currentDoc: urdSec.brokenRegion,
          checked: false,
          digest: "",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ];
      const urdBlocked = buildWorkspaceReleaseDossier(urdBlockedStaged, null);
      expect(urdBlocked.overallVerdict).toBe(urdSec.expectedBlocked.overallVerdict);
      expect(urdBlocked.releaseScore).toBe(urdSec.expectedBlocked.releaseScore);
      expect(urdBlocked.releaseGrade).toBe(urdSec.expectedBlocked.releaseGrade);
      expect(urdBlocked.blockerReasons).toEqual(urdSec.expectedBlocked.blockerReasons);
      expect(urdBlocked.summary).toBe(urdSec.expectedBlocked.summary);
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

      const cdqHeal1 = autoGroundCastPackDialogue(cdqSec.brokenCastDoc);
      const cdqHeal2 = autoGroundCastPackDialogue(cdqHeal1.doc);
      expect(cdqHeal1.changed).toBe(cdqSec.expectedHeal1.changed);
      expect(cdqHeal1.scrubbedBannedTermsCount).toBe(cdqSec.expectedHeal1.scrubbedBannedTermsCount);
      expect(cdqHeal1.resolvedGuardrailConflictsCount).toBe(cdqSec.expectedHeal1.resolvedGuardrailConflictsCount);
      expect(cdqHeal1.seededGroundingFieldsCount).toBe(cdqSec.expectedHeal1.seededGroundingFieldsCount);
      expect(cdqHeal1.syncedCommandsCount).toBe(cdqSec.expectedHeal1.syncedCommandsCount);
      expect(cdqHeal1.totalActions).toBe(cdqSec.expectedHeal1.totalActions);
      expect(cdqHeal1.afterReport).toEqual(cdqSec.expectedHeal1.afterReport);
      expect(cdqHeal1.summary).toBe(cdqSec.expectedHeal1.summary);
      expect(cdqHeal2.changed).toBe(cdqSec.expectedHeal2Changed);
    }

    // Corridor Arbitrage Exploit & Stability Gate + 1-Click Auto-Stabilizer (engine #114)
    {
      const casSec = FIXTURE.corridorArbitrageStabilityGate;
      const casBefore = auditCorridorArbitrageStability(casSec.brokenDoc);
      expect(casBefore).toEqual(casSec.expectedBefore);

      const casStab1 = stabilizeCorridorArbitrage(casSec.brokenDoc);
      const casStab2 = stabilizeCorridorArbitrage(casStab1.doc);
      expect(casStab1.changed).toBe(casSec.expectedStabilize1.changed);
      expect(casStab1.fixesApplied).toBe(casSec.expectedStabilize1.fixesApplied);
      expect(casStab1.adjustedPrices).toBe(casSec.expectedStabilize1.adjustedPrices);
      expect(casStab1.seededIntakes).toBe(casSec.expectedStabilize1.seededIntakes);
      expect(casStab1.repairedMiningBlocks).toBe(casSec.expectedStabilize1.repairedMiningBlocks);
      expect(casStab1.actions.length).toBe(casSec.expectedStabilize1.actionsCount);
      expect(casStab1.afterReport).toEqual(casSec.expectedStabilize1.afterReport);
      expect(casStab2.changed).toBe(casSec.expectedStabilize2Changed);
    }

    // Combat Unit Matchup Parity Gate & 1-Click Counter-Tuner (engine #115)
    {
      const umpSec = FIXTURE.unitMatchupParityAndCounterTuner;
      const umpLeft = extractUnitShipModel(umpSec.protoDoc)!;
      const umpParityOpp = buildBenchmarkComparisonUnit(umpSec.parityTargetPreset);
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

      const umpCounterOpp = buildBenchmarkComparisonUnit(umpSec.counterTargetPreset);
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

    // Station Multi-Deck Spatial Geometry & Lift Alignment Gate (engine #116)
    {
      const smgSec = FIXTURE.stationMultiDeckGeometryGate;
      const smgBefore = auditStationFloorplanGeometry(smgSec.brokenStationDoc);
      expect(smgBefore).toEqual(smgSec.expectedBefore);

      const smgRep1 = autoPackAndRepairStationGeometry(smgSec.brokenStationDoc);
      const smgRep2 = autoPackAndRepairStationGeometry(smgRep1.doc);
      expect(smgRep1.changed).toBe(smgSec.expectedRepair1.changed);
      expect(smgRep1.fixesApplied).toBe(smgSec.expectedRepair1.fixesApplied);
      expect(smgRep1.repairedRooms).toBe(smgSec.expectedRepair1.repairedRooms);
      expect(smgRep1.packedDecks).toBe(smgSec.expectedRepair1.packedDecks);
      expect(smgRep1.addedLiftExits).toBe(smgSec.expectedRepair1.addedLiftExits);
      expect(smgRep1.alignedShafts).toBe(smgSec.expectedRepair1.alignedShafts);
      expect(smgRep1.afterReport).toEqual(smgSec.expectedRepair1.afterReport);
      expect(smgRep2.changed).toBe(smgSec.expectedRepair2Changed);
    }

    // Workspace Semantic Breaking-Change Classifier & Reviewer Checklist (engine #117)
    {
      const sbcSec = FIXTURE.semanticBreakingChangeClassifier;
      const sbcRep = classifyWorkspaceBreakingChanges(sbcSec.stagedFiles);
      expect(sbcRep).toEqual(sbcSec.expectedReport);
      expect(formatWorkspaceMigrationMarkdown(sbcRep)).toBe(sbcSec.expectedMarkdown);
    }

    // Live-World Drift Reconciliation Planner & 1-Click Staged Reconciler (engine #118)
    {
      const ldrSec = FIXTURE.liveWorldDriftReconciliationPlanner;
      const ldrBefore = planLiveWorldDriftSync(ldrSec.auditReport, ldrSec.stagedFiles);
      expect(ldrBefore).toEqual(ldrSec.expectedBeforePlan);

      const ldrRec1 = reconcileStagedDriftVersions(ldrSec.auditReport, ldrSec.stagedFiles);
      expect(ldrRec1.reconciledCount).toBe(ldrSec.expectedReconcile1.reconciledCount);
      expect(ldrRec1.skippedRetiredIds).toEqual(ldrSec.expectedReconcile1.skippedRetiredIds);
      expect(
        ldrRec1.updates.map((u) => ({
          id: u.id,
          nextVersion: u.nextVersion,
          preserveHistorical: u.preserveHistorical,
        })),
      ).toEqual(ldrSec.expectedReconcile1.bumpedVersions);
      expect(ldrRec1.afterPlan).toEqual(ldrSec.expectedReconcile1.afterPlan);

      const ldrNextStaged = ldrSec.stagedFiles.map(
        (f: { id: string; repoPath: string; currentDoc: JsonValue; preserveHistorical: boolean }) => {
          const u = ldrRec1.updates.find((x) => x.id === f.id);
          return u ? { ...f, currentDoc: u.nextDoc, preserveHistorical: u.preserveHistorical } : f;
        },
      );
      const ldrRec2 = reconcileStagedDriftVersions(ldrSec.auditReport, ldrNextStaged);
      expect(ldrRec2.reconciledCount).toBe(ldrSec.expectedReconcile2Count);
    }

    // Visual Solar Corridor Trade Lane Creation Wizard (engine #119)
    {
      const cwSec = FIXTURE.corridorTradeLaneWizard;
      for (const tc of cwSec.cases as Array<{
        name: string;
        opts: {
          slug: string;
          label: string;
          archetype: CorridorArchetype;
          originName?: string;
          terminusName?: string;
          includeMiningSite?: boolean;
        };
        expected: Record<string, unknown>;
      }>) {
        const draft = buildNewCorridorDraft(tc.opts);
        const preview = previewWizardDraftQuality(draft, null);
        const net = auditCorridorNetwork(draft.primary.doc);
        const svc = analyzeCorridorServiceReadiness(draft.primary.doc);
        const arb = auditCorridorArbitrageStability(draft.primary.doc);
        const entryCount = Object.keys(
          (draft.primary.doc as { entries: Record<string, unknown> }).entries,
        ).length;
        expect({
          id: draft.primary.id,
          repoPath: draft.primary.repoPath,
          summary: draft.summary,
          entryCount,
          previewClientAuditsClean: preview.clientAuditsClean,
          previewOverallScore: preview.rollup.overallScore,
          previewOverallGrade: preview.rollup.overallGrade,
          previewSummary: preview.summary,
          networkPortCount: net.portCount,
          networkHubCount: net.hubCount,
          networkSiteCount: net.siteCount,
          networkRouteCount: net.routeCount,
          networkStronglyConnected: net.stronglyConnected,
          networkTotalCapitalCr: net.totalCorridorCapitalCr,
          networkFindingCount: net.findings.length,
          serviceReadinessScore: svc.readinessScore,
          serviceReadinessGrade: svc.readinessGrade,
          serviceNeedsHealing: svc.needsHealing,
          arbitrageScore: arb.score,
          arbitrageGrade: arb.grade,
          arbitrageReady: arb.ready,
          arbitrageProfitableCommodityCount: arb.profitableCommodityCount,
          arbitrageMaxMarginPctObserved: arb.maxMarginPctObserved,
          arbitrageFindingCount: arb.findings.length,
          arbitrageSummary: arb.summary,
        }).toEqual(tc.expected);
      }
    }

    // Visual Quest Pack & Multi-Step Mission Chain Creation Wizard (engine #120)
    {
      const qwSec = FIXTURE.questPackCreationWizard;
      for (const tc of qwSec.cases as Array<{
        name: string;
        opts: {
          slug: string;
          label: string;
          archetype: QuestPackArchetype;
          stationPackId?: string;
          roomEntry?: string;
          giverNpc?: string;
          giverNpcPack?: string;
          destination?: string;
        };
        expected: Record<string, unknown>;
      }>) {
        const draft = buildNewQuestPackDraft(tc.opts);
        const preview = previewWizardDraftQuality(draft, null);
        const quests = extractQuestModels(draft.primary.doc);
        const audit = auditQuestPack(quests, null, draft.primary.id);
        const campaign = analyzeQuestPackCampaignReadiness(quests, null, draft.primary.id);
        expect({
          id: draft.primary.id,
          repoPath: draft.primary.repoPath,
          summary: draft.summary,
          questCount: quests.length,
          previewClientAuditsClean: preview.clientAuditsClean,
          previewOverallScore: preview.rollup.overallScore,
          previewOverallGrade: preview.rollup.overallGrade,
          previewSummary: preview.summary,
          auditPackScore: audit.packScore,
          auditErrorCount: audit.errorCount,
          auditWarningCount: audit.warningCount,
          choiceGroupCount: audit.choiceGroups.length,
          allChoiceGroupsBalanced: audit.choiceGroups.every((g) => g.balanced),
          rootQuestCount: campaign.rootQuestCount,
          chainedQuestCount: campaign.chainedQuestCount,
          choiceQuestCount: campaign.choiceQuestCount,
          totalCheckpoints: campaign.totalCheckpoints,
          distinctObjectiveKinds: campaign.distinctObjectiveKinds,
          campaignReadinessScore: campaign.campaignReadinessScore,
          campaignReadinessGrade: campaign.campaignReadinessGrade,
          needsHealing: campaign.needsHealing,
        }).toEqual(tc.expected);
      }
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

    // Source-Tree PR Payload & Offline Patch Bundle Verifier + Sanitizer (engine #122)
    {
      const pvSec = FIXTURE.prPayloadBundleVerifier;
      const pvUnsafe = verifyPrFilePayloads(pvSec.unsafeFiles);
      expect(pvUnsafe).toEqual(pvSec.expectedUnsafeReport);

      const pvSan1 = sanitizePrFilePayloads(pvSec.fixableFiles);
      const pvSan2 = sanitizePrFilePayloads(pvSan1.files);
      expect({
        changed: pvSan1.changed,
        fixesApplied: pvSan1.fixesApplied,
        normalizedPaths: pvSan1.normalizedPaths,
        dedupedFiles: pvSan1.dedupedFiles,
        normalizedLineEndings: pvSan1.normalizedLineEndings,
        addedTrailingNewlines: pvSan1.addedTrailingNewlines,
        files: pvSan1.files,
        beforeReport: pvSan1.beforeReport,
        afterReport: pvSan1.afterReport,
      }).toEqual(pvSec.expectedSanitize1);
      expect(pvSan2.changed).toBe(pvSec.expectedSanitize2Changed);

      expect(parseAndVerifyOfflinePrBundle(pvSec.cleanBundleJson)).toEqual(pvSec.expectedCleanBundle);
      expect(parseAndVerifyOfflinePrBundle(pvSec.badBranchBundleJson)).toEqual(
        pvSec.expectedBadBranchBundle,
      );
    }

    // Fleet Roster Role Coverage & Missing-Archetype Gap Advisor (engine #123)
    {
      const fcSec = FIXTURE.fleetRosterCoverageAdvisor;
      const fcComplete = auditFleetRosterCoverage(buildFleetBalanceReport(fcSec.completeUnits, null));
      expect(fcComplete).toEqual(fcSec.expectedComplete);

      const fcGapped = auditFleetRosterCoverage(buildFleetBalanceReport(fcSec.gappedUnits, null));
      expect(fcGapped).toEqual(fcSec.expectedGapped);
    }

    // Supply-Chain Resilience, Bottleneck Chokepoint & Circular-Craft Auditor (engine #124)
    {
      const scSec = FIXTURE.supplyChainResilienceAuditor;
      const scHealthy = auditSupplyChainResilience(buildSupplyChainGraph(scSec.healthyDoc, scSec.goods));
      expect(scHealthy).toEqual(scSec.expectedHealthy);
      expect(formatSupplyChainResilienceMarkdown(scHealthy)).toBe(scSec.expectedHealthyMarkdown);

      const scFragile = auditSupplyChainResilience(buildSupplyChainGraph(scSec.fragileDoc, scSec.goods));
      expect(scFragile).toEqual(scSec.expectedFragile);
      expect(formatSupplyChainResilienceMarkdown(scFragile)).toBe(scSec.expectedFragileMarkdown);
    }

    // Visual Tactical Arena Creation Wizard (engine #125)
    {
      const awSec = FIXTURE.tacticalArenaCreationWizard;
      for (const tc of awSec.cases as Array<{
        name: string;
        opts: {
          slug: string;
          label: string;
          archetype: ArenaArchetype;
          unitId?: string;
          holdSeconds?: number;
        };
        expected: Record<string, unknown>;
      }>) {
        const draft = buildNewArenaDraft(tc.opts);
        const preview = previewWizardDraftQuality(draft, null);
        const pack = analyzeArenaPack(draft.primary.doc)!;
        const routes = auditArenaRoutes(draft.primary.doc)!;
        const fairness = analyzeArenaMatchFairness(draft.primary.doc)!;
        const readiness = analyzeArenaReadiness(draft.primary.doc);
        expect({
          id: draft.primary.id,
          repoPath: draft.primary.repoPath,
          summary: draft.summary,
          previewClientAuditsClean: preview.clientAuditsClean,
          previewOverallScore: preview.rollup.overallScore,
          previewOverallGrade: preview.rollup.overallGrade,
          previewSummary: preview.summary,
          redCount: pack.redCount,
          blueCount: pack.blueCount,
          connectedComponents: pack.connectedComponents,
          mustersConnected: pack.mustersConnected,
          packDiagCount: pack.diagnostics.length,
          routeHealthScore: routes.routeHealthScore,
          routeFindingCount: routes.findings.length,
          matchFairnessScore: fairness.matchFairnessScore,
          fairnessGrade: fairness.fairnessGrade,
          fairnessFindingCount: fairness.findings.length,
          readinessScore: readiness.readinessScore,
          readinessGrade: readiness.grade,
          readyForRelease: readiness.readyForRelease,
          totalErrors: readiness.totalErrors,
          totalWarnings: readiness.totalWarnings,
        }).toEqual(tc.expected);
      }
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

      const gwReb1 = rebalanceQuestGiverWorkload(
        gwSec.overloadedDoc,
        gwSec.catalog,
        gwSec.maxQuestsPerGiver,
      );
      const gwReb2 = rebalanceQuestGiverWorkload(gwReb1.doc, gwSec.catalog, gwSec.maxQuestsPerGiver);
      expect({
        changed: gwReb1.changed,
        reassignedCount: gwReb1.reassignedCount,
        moves: gwReb1.moves,
        afterReport: gwReb1.afterReport,
      }).toEqual(gwSec.expectedRebalance1);
      expect(gwReb2.changed).toBe(gwSec.expectedRebalance2Changed);
    }

    // Visual Frontier Raider Encounter Pack Creation Wizard (engine #127)
    {
      const ewSec = FIXTURE.frontierRaiderEncounterWizard;
      for (const tc of ewSec.cases as Array<{
        name: string;
        opts: {
          slug: string;
          label: string;
          archetype: EncounterArchetype;
          sitePortId?: string;
          carrierUnit?: string;
          primaryHullUnit?: string;
          heavyHullUnit?: string;
        };
        expected: Record<string, unknown>;
      }>) {
        const draft = buildNewEncounterDraft(tc.opts);
        const preview = previewWizardDraftQuality(draft, null);
        const parsed = analyzeRaidersDoc(draft.primary.doc);
        const audit = auditRaidersEncounter(draft.primary.doc, null);
        const curve = analyzeRaiderCampaignCurve(draft.primary.doc, null);
        const readiness = analyzeEncounterSuiteReadiness(draft.primary.doc, "raiders_table", null);
        expect({
          id: draft.primary.id,
          repoPath: draft.primary.repoPath,
          summary: draft.summary,
          previewClientAuditsClean: preview.clientAuditsClean,
          previewOverallScore: preview.rollup.overallScore,
          previewOverallGrade: preview.rollup.overallGrade,
          previewSummary: preview.summary,
          schema: parsed.schema,
          partyCount: parsed.parties.length,
          totalHulls: parsed.parties.reduce((acc, p) => acc + p.units.length, 0),
          allRampsValid: parsed.parties.every((p) => p.rampValid),
          auditScore: audit.encounterScore,
          auditErrorCount: audit.errorCount,
          auditWarningCount: audit.warningCount,
          waveCount: curve.waveCount,
          minBudgetScore: curve.minBudgetScore,
          maxBudgetScore: curve.maxBudgetScore,
          maxStepRatio: curve.maxStepRatio,
          campaignCurveScore: curve.campaignCurveScore,
          curveGrade: curve.curveGrade,
          readinessScore: readiness.readinessScore,
          readinessGrade: readiness.grade,
          readyForRelease: readiness.readyForRelease,
          totalErrors: readiness.totalErrors,
          totalWarnings: readiness.totalWarnings,
        }).toEqual(tc.expected);
      }
    }

    // Executive Studio Authoring Backlog Prioritizer & Wizard Action Router (engine #128)
    {
      const abpSec = FIXTURE.authoringBacklogPrioritizer;
      const abpStaged: StagedWorkspaceFile[] = [
        {
          id: "region.test_belt",
          repoPath: "atlas/region.test_belt.json",
          baselineDoc: null,
          currentDoc: abpSec.gappedStagedRegionDoc,
          checked: true,
          digest: "r1",
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ];
      expect(buildAuthoringBacklogPlan(abpSec.gappedCatalog, abpStaged)).toEqual(
        abpSec.expectedGapped,
      );
      expect(buildAuthoringBacklogPlan(abpSec.completeCatalog, [])).toEqual(
        abpSec.expectedComplete,
      );
    }

    // Cross-Pack Global Dependency Blast-Radius Risk Scorer & PR Impact Matrix (engine #129)
    {
      const brsSec = FIXTURE.packBlastRadiusRiskScorer;
      expect(analyzeWorkspaceBlastRadius(brsSec.cascadeFiles, brsSec.cascadeCatalog)).toEqual(
        brsSec.expectedCascade,
      );
      expect(analyzeWorkspaceBlastRadius(brsSec.isolatedFiles, [])).toEqual(
        brsSec.expectedIsolated,
      );
    }

    // Catalog-Wide Unit Look & Sprite-Sheet Coverage Matrix & Auto-Scaffold Planner (engine #130)
    {
      const clcSec = FIXTURE.catalogLookCoveragePlanner;
      expect(auditCatalogLookCoverage(clcSec.healthyCatalog)).toEqual(clcSec.expectedHealthy);
      expect(auditCatalogLookCoverage(clcSec.gappedCatalog)).toEqual(clcSec.expectedGapped);
    }

    // Multi-Hull Fleet Trade-Route Convoy Assignment & Profitability Matrix (engine #131)
    {
      const fcmSec = FIXTURE.fleetTradeAssignmentMatrix;
      expect(buildFleetTradeAssignmentMatrix(fcmSec.diverseDoc, fcmSec.goods)).toEqual(
        fcmSec.expectedDiverse,
      );
      expect(
        buildFleetTradeAssignmentMatrix(fcmSec.narrowDoc, fcmSec.goods, {
          holdFillPct: 80,
          fuelCostMultiplier: 1.25,
        }),
      ).toEqual(fcmSec.expectedNarrow);
    }

    // Variant Family Batch Cloner & Multi-Tier Spec Generator (engine #132)
    {
      const vfbSec = FIXTURE.variantFamilyBatchCloner;
      const projectVfb = (b: ReturnType<typeof cloneVariantFamilyBatch>) => ({
        sourceId: b.sourceId,
        sourceRepoPath: b.sourceRepoPath,
        requestedCount: b.requestedCount,
        readyCount: b.readyCount,
        blockedCount: b.blockedCount,
        duplicateTargetCount: b.duplicateTargetCount,
        totalFixesApplied: b.totalFixesApplied,
        lowestIntegrityScore: b.lowestIntegrityScore,
        averageIntegrityScore: b.averageIntegrityScore,
        batchGrade: b.batchGrade,
        allReadyToStage: b.allReadyToStage,
        combinedPrimaryId: b.combinedWizardResult?.primary.id ?? "",
        combinedCompanionIds: (b.combinedWizardResult?.companions ?? []).map((c) => c.id),
        summary: b.summary,
        markdownSummary: b.markdownSummary,
        variants: b.variants.map((v) => ({
          slug: v.slug,
          label: v.label,
          targetId: v.targetId,
          targetRepoPath: v.targetRepoPath,
          duplicateInBatch: v.duplicateInBatch,
          packIdCollision: v.packIdCollision,
          readyToStage: v.readyToStage,
          integrityScore: v.integrityScore,
          grade: v.grade,
          totalFixes: v.totalFixes,
          errorCount: v.errorCount,
          warningCount: v.warningCount,
          summary: v.summary,
        })),
      });
      const vfbClean = cloneVariantFamilyBatch(
        vfbSec.sourceRegionDoc,
        "region.old_crater",
        "atlas/region.old_crater.json",
        parseVariantFamilySpecs(vfbSec.cleanCsv),
        null,
        [],
      );
      expect(projectVfb(vfbClean)).toEqual(vfbSec.expectedClean);

      const vfbDup = cloneVariantFamilyBatch(
        vfbSec.sourceRegionDoc,
        "region.old_crater",
        "atlas/region.old_crater.json",
        parseVariantFamilySpecs(vfbSec.dupCsv),
        null,
        [{ id: "region.vesta_ridge", repoPath: "atlas/region.vesta_ridge.json" }],
      );
      expect(projectVfb(vfbDup)).toEqual(vfbSec.expectedDupAndCollision);
    }

    // Multi-Station Catalog Atmosphere & Sensory Depth Benchmark (engine #133)
    {
      const csaSec = FIXTURE.catalogStationAtmosphereBenchmark;
      expect(auditCatalogStationAtmosphere(csaSec.mixedCatalog)).toEqual(csaSec.expectedMixed);
      expect(auditCatalogStationAtmosphere(emptyCatalog())).toEqual(csaSec.expectedEmpty);
    }

    // Release Dossier Revision Diff & Cross-Branch Change-Impact Comparator (engine #134)
    {
      const rddSec = FIXTURE.releaseDossierDiffComparator;
      const baseSnap = parseReleaseDossierManifest(JSON.stringify(rddSec.baselineManifest));
      const candSnap = parseReleaseDossierManifest(JSON.stringify(rddSec.candidateManifest));
      const regrSnap = parseReleaseDossierManifest(JSON.stringify(rddSec.regressedManifest));
      expect(baseSnap).not.toBeNull();
      expect(candSnap).not.toBeNull();
      expect(regrSnap).not.toBeNull();
      expect(compareReleaseDossiers(baseSnap!, candSnap!)).toEqual(rddSec.expectedPromoted);
      expect(compareReleaseDossiers(candSnap!, regrSnap!)).toEqual(rddSec.expectedRegressed);
    }

    // Catalog-Wide NPC & Hub Staffing Coverage Matrix (engine #135)
    {
      const cccSec = FIXTURE.catalogCastCoverageMatrix;
      expect(auditCatalogCastCoverage(cccSec.gappedCatalog)).toEqual(cccSec.expectedGapped);
      expect(auditCatalogCastCoverage(cccSec.healthyCatalog)).toEqual(cccSec.expectedHealthy);
    }

    // Visual Standalone Cast Pack Creation Wizard (engine #136)
    {
      const cpwSec = FIXTURE.castPackCreationWizard;
      for (const tc of cpwSec.cases as Array<{
        slug: string;
        label: string;
        archetype: CastPackArchetype;
        stationPackId: string;
        primaryRoom: string;
        secondaryRoom: string;
        expected: {
          packId: string;
          repoPath: string;
          summary: string;
          npcCount: number;
          lorePoolCount: number;
          loreTag: string;
          npcEntryIds: string[];
          releaseGrade: string;
          releaseScore: number;
          errorCount: number;
          warningCount: number;
          previewGrade: string;
          previewScore: number;
          clientAuditsClean: boolean;
        };
      }>) {
        const draft = buildNewCastPackDraft({
          slug: tc.slug,
          label: tc.label,
          archetype: tc.archetype,
          stationPackId: tc.stationPackId,
          primaryRoom: tc.primaryRoom,
          secondaryRoom: tc.secondaryRoom,
        });
        expect(draft.primary.id).toBe(tc.expected.packId);
        expect(draft.primary.repoPath).toBe(tc.expected.repoPath);
        expect(draft.summary).toBe(tc.expected.summary);

        const gate = analyzeCastPackReleaseGate(draft.primary.doc, null);
        expect(gate.npcCount).toBe(tc.expected.npcCount);
        expect(gate.lorePoolCount).toBe(tc.expected.lorePoolCount);
        expect(gate.grade).toBe(tc.expected.releaseGrade);
        expect(gate.readinessScore).toBe(tc.expected.releaseScore);
        expect(gate.errorCount).toBe(tc.expected.errorCount);
        expect(gate.warningCount).toBe(tc.expected.warningCount);
        expect(gate.audit.loreCoverage[0]?.tag).toBe(tc.expected.loreTag);
        expect(
          Object.keys((draft.primary.doc as { entries: Record<string, unknown> }).entries)
            .filter((k) => k.startsWith("npc."))
            .sort(),
        ).toEqual(tc.expected.npcEntryIds);

        const prev = previewWizardDraftQuality(draft, null);
        expect(prev.rollup.overallGrade).toBe(tc.expected.previewGrade);
        expect(prev.rollup.overallScore).toBe(tc.expected.previewScore);
        expect(prev.clientAuditsClean).toBe(tc.expected.clientAuditsClean);
      }
    }

    // Multi-Range Counter-Pick & Optimal Engagement Band Matrix (engine #137)
    {
      const cpmSec = FIXTURE.unitCounterPickMatrix;
      expect(
        buildUnitCounterPickMatrix(buildBenchmarkOpponentModel("line_tank"), {
          targetFacet: "front",
        }),
      ).toEqual(cpmSec.expectedLineTankFront);
      expect(
        buildUnitCounterPickMatrix(buildBenchmarkOpponentModel("dray"), {
          targetFacet: "front",
        }),
      ).toEqual(cpmSec.expectedDrayFront);
    }

    // Goods Economy Price-Tier, Value-Density & Stowage Balance Benchmark (engine #138)
    {
      const gedSec = FIXTURE.goodsEconomyDensityBenchmark;
      expect(benchmarkGoodsEconomyDensity(gedSec.diverseDoc)).toEqual(gedSec.expectedDiverse);
      expect(benchmarkGoodsEconomyDensity(gedSec.narrowDoc)).toEqual(gedSec.expectedNarrow);
    }

    // Visual Region Biome & Locality Creation Wizard (engine #139)
    {
      const rbwSec = FIXTURE.regionBiomeCreationWizard;
      for (const tc of rbwSec.cases as Array<{
        slug: string;
        label: string;
        archetype: RegionBiomeArchetype;
        body: string;
        groundResolutionCm: number;
        expected: {
          packId: string;
          repoPath: string;
          summary: string;
          regionCount: number;
          localityCount: number;
          totalAreaKm2: number;
          bannedTermCount: number;
          has2350ThemeGuardrails: boolean;
          readinessScore: number;
          grade: string;
          readyForRelease: boolean;
          errorCount: number;
          warningCount: number;
          previewGrade: string;
          previewScore: number;
          clientAuditsClean: boolean;
        };
      }>) {
        const draft = buildNewRegionBiomeDraft({
          slug: tc.slug,
          label: tc.label,
          archetype: tc.archetype,
          body: tc.body,
          groundResolutionCm: tc.groundResolutionCm,
        });
        expect(draft.primary.id).toBe(tc.expected.packId);
        expect(draft.primary.repoPath).toBe(tc.expected.repoPath);
        expect(draft.summary).toBe(tc.expected.summary);

        const ready = analyzeRegionBiomeReadiness(draft.primary.doc);
        expect(ready.regionCount).toBe(tc.expected.regionCount);
        expect(ready.localityCount).toBe(tc.expected.localityCount);
        expect(ready.totalAreaKm2).toBe(tc.expected.totalAreaKm2);
        expect(ready.bannedTermCount).toBe(tc.expected.bannedTermCount);
        expect(ready.has2350ThemeGuardrails).toBe(tc.expected.has2350ThemeGuardrails);
        expect(ready.readinessScore).toBe(tc.expected.readinessScore);
        expect(ready.grade).toBe(tc.expected.grade);
        expect(ready.readyForRelease).toBe(tc.expected.readyForRelease);
        expect(ready.errorCount).toBe(tc.expected.errorCount);
        expect(ready.warningCount).toBe(tc.expected.warningCount);

        const prev = previewWizardDraftQuality(draft, null);
        expect(prev.rollup.overallGrade).toBe(tc.expected.previewGrade);
        expect(prev.rollup.overallScore).toBe(tc.expected.previewScore);
        expect(prev.clientAuditsClean).toBe(tc.expected.clientAuditsClean);
      }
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
      expect(hRep.grade).toBe(cqcSec.expectedHealthy.grade);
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
      expect(dRep.grade).toBe(cqcSec.expectedDegraded.grade);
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

    // Fleet-Wide Mind Doctrine Suite Compatibility & ABI Coverage Matrix (engine #142)
    {
      const mfmSec = FIXTURE.mindDoctrineFleetMatrix;
      expect(auditMindDoctrineFleetMatrix(mfmSec.healthyBundles)).toEqual(mfmSec.expectedHealthy);
      expect(auditMindDoctrineFleetMatrix(mfmSec.driftedBundles)).toEqual(mfmSec.expectedDrifted);
    }

    // Visual Mind Doctrine Triad Creation Wizard (engine #143)
    {
      const mdwSec = FIXTURE.mindDoctrineCreationWizard;
      const fleetBundles: Array<{
        id: string;
        manifestDoc: JsonValue;
        envelopeDoc: JsonValue;
        scriptSource: string;
      }> = [];
      for (const tc of mdwSec.cases as Array<{
        slug: string;
        label: string;
        archetype: MindDoctrineArchetype;
        publisher: string;
        expected: {
          packId: string;
          repoPath: string;
          envelopeRepoPath: string;
          scriptRepoPath: string;
          summary: string;
          declaredClass: string;
          opsCeiling: number;
          sourceBytes: number;
          sourceSha256: string;
          envelopeSha256: string;
          manifestReadinessScore: number;
          manifestGrade: string;
          manifestErrors: number;
          manifestWarnings: number;
          envelopeReadinessScore: number;
          scriptReadinessScore: number;
          triadScore: number;
          triadErrors: number;
          triadWarnings: number;
          previewGrade: string;
          previewScore: number;
          clientAuditsClean: boolean;
        };
      }>) {
        const draft = buildNewMindDoctrineDraft({
          slug: tc.slug,
          label: tc.label,
          archetype: tc.archetype,
          publisher: tc.publisher,
        });
        expect(draft.primary.id).toBe(tc.expected.packId);
        expect(draft.primary.repoPath).toBe(tc.expected.repoPath);
        expect(draft.companions).toHaveLength(2);
        expect(draft.companions[0]!.repoPath).toBe(tc.expected.envelopeRepoPath);
        expect(draft.companions[1]!.repoPath).toBe(tc.expected.scriptRepoPath);
        expect(draft.summary).toBe(tc.expected.summary);

        const manDoc = draft.primary.doc as Record<string, unknown>;
        const envDoc = draft.companions[0]!.doc;
        const scrDoc = draft.companions[1]!.doc as Record<string, unknown>;
        const scriptSource = String(scrDoc.source ?? "");

        expect(manDoc.declared_class).toBe(tc.expected.declaredClass);
        expect(manDoc.ops_ceiling).toBe(tc.expected.opsCeiling);
        expect(manDoc.source_bytes).toBe(tc.expected.sourceBytes);
        expect(manDoc.source_sha256).toBe(tc.expected.sourceSha256);
        expect(manDoc.envelope_sha256).toBe(tc.expected.envelopeSha256);

        const manReady = analyzeMindSuiteReadiness(draft.primary.doc, "mind_manifest", {
          scriptSource,
          envelopeDoc: envDoc,
        });
        expect(manReady.readinessScore).toBe(tc.expected.manifestReadinessScore);
        expect(manReady.grade).toBe(tc.expected.manifestGrade);
        expect(manReady.totalErrors).toBe(tc.expected.manifestErrors);
        expect(manReady.totalWarnings).toBe(tc.expected.manifestWarnings);

        expect(analyzeMindSuiteReadiness(envDoc, "mind_envelope").readinessScore).toBe(
          tc.expected.envelopeReadinessScore,
        );
        expect(analyzeMindSuiteReadiness(draft.companions[1]!.doc, "mind_script").readinessScore).toBe(
          tc.expected.scriptReadinessScore,
        );

        const triad = auditDoctrineTriad(scriptSource, envDoc, draft.primary.doc);
        expect(triad.score).toBe(tc.expected.triadScore);
        expect(triad.errorCount).toBe(tc.expected.triadErrors);
        expect(triad.warningCount).toBe(tc.expected.triadWarnings);

        const prev = previewWizardDraftQuality(draft, null);
        expect(prev.rollup.overallGrade).toBe(tc.expected.previewGrade);
        expect(prev.rollup.overallScore).toBe(tc.expected.previewScore);
        expect(prev.clientAuditsClean).toBe(tc.expected.clientAuditsClean);

        fleetBundles.push({
          id: tc.slug,
          manifestDoc: draft.primary.doc,
          envelopeDoc: envDoc,
          scriptSource,
        });
      }

      const combinedFleet = auditMindDoctrineFleetMatrix(fleetBundles);
      expect(combinedFleet.summary).toBe(mdwSec.expectedCombinedFleetSummary);
      expect(combinedFleet.fleetScore).toBe(mdwSec.expectedCombinedFleetScore);
      expect(combinedFleet.grade).toBe(mdwSec.expectedCombinedFleetGrade);
      expect(combinedFleet.coveredClassCount).toBe(mdwSec.expectedCombinedCoveredClasses);
    }

    // 12-Domain Catalog Coverage & Next-Wizard Gap Matrix (engine #144)
    {
      const cdcSec = FIXTURE.catalogDomainCoverageMatrix;
      expect(
        auditCatalogDomainCoverage(cdcSec.partialCatalog, cdcSec.partialStaged),
      ).toEqual(cdcSec.expectedPartial);
      expect(
        auditCatalogDomainCoverage(cdcSec.completeCatalog, []),
      ).toEqual(cdcSec.expectedComplete);
    }

    // Multi-Pack Arena Map Suite Diversity, Scale & Competitive Balance Benchmark (engine #145)
    {
      const asbSec = FIXTURE.arenaSuiteBenchmark;
      expect(benchmarkArenaSuite(asbSec.diverseHealthyPacks)).toEqual(asbSec.expectedHealthy);
      expect(benchmarkArenaSuite(asbSec.degradedNarrowPacks)).toEqual(asbSec.expectedDegraded);
    }

    // Multi-Pack Region Biome Atlas & Celestial Body Coverage Matrix (engine #146)
    {
      const craSec = FIXTURE.catalogRegionAtlasMatrix;
      expect(auditCatalogRegionAtlas(craSec.diverseHealthyPacks)).toEqual(craSec.expectedHealthy);
      expect(auditCatalogRegionAtlas(craSec.degradedNarrowPacks)).toEqual(craSec.expectedDegraded);
    }

    // Multi-Pack Frontier Encounter Portfolio & Escalation Diversity Matrix (engine #147)
    {
      const epmSec = FIXTURE.encounterPortfolioMatrix;
      expect(auditEncounterCatalogMatrix(epmSec.healthyPortfolio, null)).toEqual(epmSec.expectedHealthy);
      expect(auditEncounterCatalogMatrix(epmSec.degradedPortfolio, null)).toEqual(epmSec.expectedDegraded);
    }

    // Dependency-Safe Multi-PR Workspace Wave Splitter & Stacked PR Batch Planner (engine #148)
    {
      const wpwSec = FIXTURE.workspacePrWavePlanner;
      expect(
        planWorkspacePrWaves(wpwSec.stackedMultiDomainFiles, { maxFilesPerWave: 4, splitByDomain: true }),
      ).toEqual(wpwSec.expectedStacked);
      expect(
        planWorkspacePrWaves(wpwSec.cyclicRefusedOversizedFiles, { maxFilesPerWave: 2, splitByDomain: true }),
      ).toEqual(wpwSec.expectedCyclic);
    }

    // Multi-Pack Ground Weapon Arsenal Balance, Thermal Envelope & Range-Band Coverage Matrix (engine #149)
    {
      const gwaSec = FIXTURE.catalogWeaponArsenalMatrix;
      expect(auditCatalogWeaponArsenal(gwaSec.balancedArsenal)).toEqual(gwaSec.expectedBalanced);
      expect(auditCatalogWeaponArsenal(gwaSec.degradedArsenal)).toEqual(gwaSec.expectedDegraded);
    }

    // Multi-Pack Sensor & Electronic Warfare Suite Coverage & Countermeasure Parity Matrix (engine #150)
    {
      const sewSec = FIXTURE.catalogSensorEwSuiteMatrix;
      expect(auditCatalogSensorEwSuite(sewSec.shippedTriadPacks)).toEqual(sewSec.expectedShipped);
      expect(auditCatalogSensorEwSuite(sewSec.degradedTriadPacks)).toEqual(sewSec.expectedDegraded);
      expect(auditCatalogSensorEwSuite(sewSec.partialSightOnlyPacks)).toEqual(sewSec.expectedPartial);
    }

    // Multi-Pack Ship & Combat Unit Catalog Fleet Release Matrix (engine #151)
    {
      const ufmSec = FIXTURE.catalogUnitFleetMatrix;
      expect(auditCatalogUnitFleetMatrix(ufmSec.representativeSixClassFleet, "inner_corridor")).toEqual(
        ufmSec.expectedSixClass,
      );
      expect(auditCatalogUnitFleetMatrix(ufmSec.degradedFleet, "inner_corridor")).toEqual(
        ufmSec.expectedDegraded,
      );
      expect(auditCatalogUnitFleetMatrix(ufmSec.singleGroundOnly, "inner_corridor")).toEqual(
        ufmSec.expectedSingleGround,
      );
    }

    // Multi-Pack Space Ship-Fit & Mount Cross-Pack Ordnance Compatibility Matrix (engine #152)
    {
      const sosSec = FIXTURE.catalogSpaceOrdnanceSuiteMatrix;
      expect(auditCatalogSpaceOrdnanceSuite(sosSec.shippedSpaceOrdnance)).toEqual(
        sosSec.expectedShipped,
      );
      expect(auditCatalogSpaceOrdnanceSuite(sosSec.degradedSpaceOrdnance)).toEqual(
        sosSec.expectedDegraded,
      );
      expect(auditCatalogSpaceOrdnanceSuite(sosSec.fitsOnlyHalf)).toEqual(
        sosSec.expectedFitsOnly,
      );
    }

    // Cross-Catalog Goods & Multi-Pack Industry Economy Supply Network Matrix (engine #153)
    {
      const ecnSec = FIXTURE.catalogEconomyNetworkMatrix;
      expect(auditCatalogEconomyNetwork(ecnSec.healthyEconomyNetwork)).toEqual(
        ecnSec.expectedHealthy,
      );
      expect(auditCatalogEconomyNetwork(ecnSec.degradedEconomyNetwork)).toEqual(
        ecnSec.expectedDegraded,
      );
      expect(auditCatalogEconomyNetwork(ecnSec.goodsOnlyHalf)).toEqual(
        ecnSec.expectedGoodsOnly,
      );
    }

    // Multi-PR Workspace Wave Stack Exporter & Stacked gh CLI Script Generator (engine #154)
    {
      const wpwSrc = FIXTURE.workspacePrWavePlanner;
      const wseSec = FIXTURE.workspacePrWaveStackExport;
      expect(
        buildWorkspacePrWaveStackExport(wpwSrc.stackedMultiDomainFiles, {
          maxFilesPerWave: 4,
          splitByDomain: true,
          baseBranch: "main",
          draftPr: false,
        }),
      ).toEqual(wseSec.expectedReadyStack);
      expect(
        buildWorkspacePrWaveStackExport(wpwSrc.cyclicRefusedOversizedFiles, {
          maxFilesPerWave: 2,
          splitByDomain: true,
          baseBranch: "main",
          draftPr: true,
        }),
      ).toEqual(wseSec.expectedBlockedDraftStack);
    }

    // Multi-Pack Station Portfolio & Cast Room-Placement Cross-Catalog Matrix (engine #155)
    {
      const spmSec = FIXTURE.catalogStationPortfolioMatrix;
      expect(auditCatalogStationPortfolioMatrix(spmSec.healthyHubAndOutpost, null)).toEqual(
        spmSec.expectedHealthy,
      );
      // These stations require no region pack, and two have no ground, footprint or dock. Those are
      // atlas errors, but not the faults that this portfolio is about.
      const spmDegraded = JSON.parse(JSON.stringify(spmSec.degradedPortfolio));
      for (const { doc } of spmDegraded) {
        if (doc.manifest.kind !== "atlas_neighborhood") continue;
        if (!doc.entries.neighborhood) {
          doc.entries.neighborhood = hullNeighborhood("dup_outpost", "neighborhood.dup_outpost");
          for (const room of Object.values(doc.entries) as Array<{ kind: string; def: Record<string, unknown> }>) {
            if (room.kind !== "room") continue;
            const { name, desc } = room.def;
            room.def = { name, desc, footprint: { rect: [[0, 0], [20, 20]] }, markers: ["port.dock"] };
          }
        }
        doc.manifest.requires = [{ id: doc.entries.neighborhood.def.region, version: 1 }];
      }
      expect(auditCatalogStationPortfolioMatrix(spmDegraded, null)).toEqual(spmSec.expectedDegraded);
      expect(auditCatalogStationPortfolioMatrix(spmSec.stationsOnlyHalf, null)).toEqual(
        spmSec.expectedStationsOnly,
      );
    }

    // Multi-Pack Ground Ballistics, Ammunition, Compute Core & Power Plant Support Suite Matrix (engine #156)
    {
      const bpsSec = FIXTURE.catalogBallisticsPowerSuiteMatrix;
      expect(auditCatalogBallisticsPowerSuite(bpsSec.shippedSupportAndWeapons)).toEqual(
        bpsSec.expectedShipped,
      );
      expect(auditCatalogBallisticsPowerSuite(bpsSec.degradedSupportSuite)).toEqual(
        bpsSec.expectedDegraded,
      );
    }

    // Multi-Pack Relay Infrastructure, Service Tariff & Governed Hardware Ecosystem Matrix (engine #157)
    {
      const rheSec = FIXTURE.catalogRelayHardwareEcosystemMatrix;
      expect(
        auditCatalogRelayHardwareEcosystem(rheSec.shippedInfrastructure, rheSec.goodsCatalog),
      ).toEqual(rheSec.expectedShipped);
      expect(
        auditCatalogRelayHardwareEcosystem(rheSec.degradedInfrastructure, rheSec.goodsCatalog),
      ).toEqual(rheSec.expectedDegraded);
      expect(
        auditCatalogRelayHardwareEcosystem(rheSec.partialServiceOnly, rheSec.goodsCatalog),
      ).toEqual(rheSec.expectedPartialServiceOnly);
    }

    // Multi-Pack Passenger, Crew & Corridor Traffic Charter Portfolio Matrix (engine #158)
    {
      const cpmSec = FIXTURE.catalogCharterPortfolioMatrix;
      expect(auditCatalogCharterPortfolio(cpmSec.shippedPortfolio, [])).toEqual(
        cpmSec.expectedShipped,
      );
      expect(auditCatalogCharterPortfolio(cpmSec.degradedPortfolio, [])).toEqual(
        cpmSec.expectedDegraded,
      );
      expect(auditCatalogCharterPortfolio(cpmSec.crewOnlyHalf, [])).toEqual(
        cpmSec.expectedCrewOnly,
      );
    }

    // Multi-Pack Surface Mining Triad, Resource Table & Workshop/Cab Field-Ops Suite Matrix (engine #159)
    {
      const fosSec = FIXTURE.catalogFieldOpsSuiteMatrix;
      expect(auditCatalogFieldOpsSuite(fosSec.shippedFieldOpsSuite, [], [])).toEqual(
        fosSec.expectedShipped,
      );
      expect(auditCatalogFieldOpsSuite(fosSec.degradedFieldOpsSuite, [], [])).toEqual(
        fosSec.expectedDegraded,
      );
      expect(auditCatalogFieldOpsSuite(fosSec.resourcesOnlyHalf, [], [])).toEqual(
        fosSec.expectedResourcesOnly,
      );
    }

    // Unified 15-Domain Cross-Pack Executive Catalog Matrix, Release Dossier & Remediation Plan (engines #160/#161)
    {
      const ecmSec = FIXTURE.workspaceCatalogExecutiveMatrix;
      const toEcmFiles = (
        arr: Array<{ packId: string; doc: JsonValue }>,
      ): WorkspaceQualityFileInput[] =>
        arr.map((p) => ({ id: p.packId, repoPath: "", currentDoc: p.doc }));
      const mindToEcmFiles = (
        bundles: Array<{
          id: string;
          manifestDoc?: JsonValue | null;
          envelopeDoc?: JsonValue | null;
          scriptSource?: string | null;
        }>,
      ): WorkspaceQualityFileInput[] => {
        const out: WorkspaceQualityFileInput[] = [];
        for (const b of bundles) {
          if (b.manifestDoc) {
            out.push({
              id: `${b.id}.manifest`,
              repoPath: `minds/${b.id}.manifest.json`,
              currentDoc: b.manifestDoc,
            });
          }
          if (b.envelopeDoc) {
            out.push({
              id: `${b.id}.envelope`,
              repoPath: `minds/${b.id}.envelope.json`,
              currentDoc: b.envelopeDoc,
            });
          }
          if (typeof b.scriptSource === "string") {
            out.push({
              id: `${b.id}.script`,
              repoPath: `minds/${b.id}.rhai`,
              currentDoc: { kind: "mind_script", source: b.scriptSource },
            });
          }
        }
        return out;
      };
      const dedupEcm = (list: WorkspaceQualityFileInput[]): WorkspaceQualityFileInput[] => {
        const seen = new Set<string>();
        const out: WorkspaceQualityFileInput[] = [];
        for (const f of list) {
          if (seen.has(f.id)) continue;
          seen.add(f.id);
          out.push(f);
        }
        return out;
      };

      const multiDomainAllFifteen = dedupEcm([
        ...toEcmFiles(FIXTURE.catalogWeaponArsenalMatrix.balancedArsenal),
        ...toEcmFiles(FIXTURE.catalogSensorEwSuiteMatrix.shippedTriadPacks),
        ...toEcmFiles(FIXTURE.catalogUnitFleetMatrix.representativeSixClassFleet),
        ...toEcmFiles(FIXTURE.catalogSpaceOrdnanceSuiteMatrix.shippedSpaceOrdnance),
        ...toEcmFiles(FIXTURE.catalogEconomyNetworkMatrix.healthyEconomyNetwork),
        ...toEcmFiles(FIXTURE.catalogStationPortfolioMatrix.healthyHubAndOutpost),
        ...toEcmFiles(FIXTURE.catalogBallisticsPowerSuiteMatrix.shippedSupportAndWeapons),
        ...toEcmFiles(FIXTURE.catalogRelayHardwareEcosystemMatrix.shippedInfrastructure),
        ...toEcmFiles(FIXTURE.catalogCharterPortfolioMatrix.shippedPortfolio),
        ...toEcmFiles(FIXTURE.catalogFieldOpsSuiteMatrix.shippedFieldOpsSuite),
        ...(ecmSec.sampleQuestFiles as WorkspaceQualityFileInput[]),
        ...toEcmFiles(FIXTURE.catalogRegionAtlasMatrix.diverseHealthyPacks),
        ...mindToEcmFiles(FIXTURE.mindDoctrineFleetMatrix.healthyBundles),
        ...toEcmFiles(FIXTURE.encounterPortfolioMatrix.healthyPortfolio),
        ...toEcmFiles(FIXTURE.arenaSuiteBenchmark.diverseHealthyPacks),
      ]);
      const cleanReadyRelease = dedupEcm([
        ...toEcmFiles(FIXTURE.catalogSensorEwSuiteMatrix.shippedTriadPacks),
        ...toEcmFiles(FIXTURE.catalogUnitFleetMatrix.representativeSixClassFleet),
        ...toEcmFiles(FIXTURE.catalogSpaceOrdnanceSuiteMatrix.shippedSpaceOrdnance),
        ...toEcmFiles(FIXTURE.arenaSuiteBenchmark.diverseHealthyPacks),
      ]);
      const conditionalRelease = dedupEcm([
        ...toEcmFiles(FIXTURE.catalogWeaponArsenalMatrix.balancedArsenal),
        ...toEcmFiles(FIXTURE.catalogSensorEwSuiteMatrix.partialSightOnlyPacks),
      ]);
      const mixedBlockedFiles = dedupEcm([
        ...toEcmFiles(FIXTURE.catalogWeaponArsenalMatrix.degradedArsenal),
        ...toEcmFiles(FIXTURE.catalogFieldOpsSuiteMatrix.degradedFieldOpsSuite),
        ...mindToEcmFiles(FIXTURE.mindDoctrineFleetMatrix.driftedBundles),
      ]);

      expect(auditWorkspaceCatalogExecutiveMatrix(multiDomainAllFifteen, null)).toEqual(
        ecmSec.expectedMultiDomainAllFifteen,
      );
      expect(auditWorkspaceCatalogExecutiveMatrix(cleanReadyRelease, null)).toEqual(
        ecmSec.expectedCleanReady,
      );
      expect(auditWorkspaceCatalogExecutiveMatrix(conditionalRelease, null)).toEqual(
        ecmSec.expectedConditional,
      );
      expect(auditWorkspaceCatalogExecutiveMatrix(mixedBlockedFiles, null)).toEqual(
        ecmSec.expectedMixedBlocked,
      );
      expect(auditWorkspaceCatalogExecutiveMatrix(ecmSec.noMatrixFiles, null)).toEqual(
        ecmSec.expectedNoMatrix,
      );
    }

    // Baseline-vs-Staged Cross-Domain Executive Matrix Regression Gate (engine #162)
    {
      const emdSec = FIXTURE.workspaceExecutiveMatrixDelta;
      type Pack = { packId: string; doc: JsonValue };
      const balancedWeapons = FIXTURE.catalogWeaponArsenalMatrix.balancedArsenal as Pack[];
      const degradedWeapons = FIXTURE.catalogWeaponArsenalMatrix.degradedArsenal as Pack[];
      const healthySensors = FIXTURE.catalogSensorEwSuiteMatrix.shippedTriadPacks as Pack[];
      const partialSensors = FIXTURE.catalogSensorEwSuiteMatrix.partialSightOnlyPacks as Pack[];

      const rippleRegression: WorkspaceExecutiveDeltaFileInput[] = [
        ...balancedWeapons.map((p, idx) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: p.doc,
          currentDoc: idx === 0 ? degradedWeapons[0]!.doc : p.doc,
        })),
        ...healthySensors.map((p) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: p.doc,
          currentDoc: p.doc,
        })),
      ];
      const healingImprovement: WorkspaceExecutiveDeltaFileInput[] = [
        ...balancedWeapons.map((p, idx) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: idx === 0 ? degradedWeapons[0]!.doc : p.doc,
          currentDoc: p.doc,
        })),
        ...healthySensors.map((p) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: p.doc,
          currentDoc: p.doc,
        })),
      ];
      const warnNewFindings: WorkspaceExecutiveDeltaFileInput[] = [
        ...balancedWeapons.map((p) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: p.doc,
          currentDoc: p.doc,
        })),
        ...partialSensors.map((p) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: null,
          currentDoc: p.doc,
        })),
      ];
      const neutralUnchanged: WorkspaceExecutiveDeltaFileInput[] = [
        ...balancedWeapons.map((p) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: p.doc,
          currentDoc: p.doc,
        })),
        ...healthySensors.map((p) => ({
          id: p.packId,
          repoPath: "",
          baselineDoc: p.doc,
          currentDoc: p.doc,
        })),
      ];

      expect(auditWorkspaceExecutiveMatrixDelta(rippleRegression, null)).toEqual(
        emdSec.expectedRippleRegression,
      );
      expect(auditWorkspaceExecutiveMatrixDelta(healingImprovement, null)).toEqual(
        emdSec.expectedHealingImprovement,
      );
      expect(auditWorkspaceExecutiveMatrixDelta(warnNewFindings, null)).toEqual(
        emdSec.expectedWarnNewFindings,
      );
      expect(auditWorkspaceExecutiveMatrixDelta(neutralUnchanged, null)).toEqual(
        emdSec.expectedNeutralUnchanged,
      );
      expect(auditWorkspaceExecutiveMatrixDelta(emdSec.noComparison, null)).toEqual(
        emdSec.expectedNoComparison,
      );
    }
  });
});
