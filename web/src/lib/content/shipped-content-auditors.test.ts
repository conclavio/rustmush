// T-8: Run every Content Studio auditor and simulator against the REAL shipped
// content packs under `crates/tacsim/content/**` and `crates/mush-pixel/looks/**`.
// Ensures zero false-positive errors on shipped packs and pins copied engine constants.
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { analyzeArenaPack } from "./arena-studio";
import { auditCastPack } from "./cast-pack-audit";
import { computeEngineHitProbPct, evaluateEngineHitPermille } from "./catalog-editor";
import { resolveEngineHitDamage, simulateUnitDuel } from "./combat-duel-sim";
import { gunFigures } from "./shipped-guns";
import { computeCorridorArbitrage } from "./corridor-arbitrage";
import { auditCorridorNetwork } from "./corridor-network-audit";
import { simulateCorridorVoyages } from "./corridor-voyage-sim";
import { auditPicketCast, auditProvingScenarios } from "./encounter-studio";
import { auditGoodsCatalog, repairInvalidGoodMeasures } from "./goods-catalog-audit";
import { analyzeGovernedHardware, analyzeHardwareRecipe, analyzeRelayNetwork } from "./hardware-relay-studio";
import { auditIndustryPack } from "./industry-facility-audit";
import { auditLookSilhouette } from "./look-silhouette-audit";
import { analyzeMindEnvelope, auditDoctrineTriad } from "./mind-envelope-studio";
import { analyzeMindScript } from "./mind-script-editor";
import { extractLorePools, extractNpcModels } from "./npc-editor";
import { analyzeOuterBodiesPack, auditOuterBodiesPack, bodyPositionAuAtDay, indexBodiesById } from "./outer-bodies-studio";
import { extractQuestModels } from "./quest-editor";
import { auditQuestPack } from "./quest-integrity-audit";
import { auditProvingConduct, auditRelayServiceSla } from "./relay-conduct-studio";
import { auditRelayCoverage, syncRelayStationCoverage } from "./relay-coverage-audit";
import { analyzeSensorEwMatrix } from "./sensor-ew-matrix";
import { analyzeShipInterior, healShipInteriorFull } from "./ship-interior-audit";
import { analyzeSpaceMountBallistics } from "./space-mount-ballistics";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import { auditRegionBiome, lintStationProse } from "./station-prose-linter";
import type { GoodCatalogEntry, StationCatalogEntry, UnitCatalogEntry } from "./store";
import { buildSupplyChainGraph } from "./supply-chain-graph";
import {
  UNIT_LOADOUT_PRESETS,
  applyUnitLoadoutPreset,
  extractUnitShipModel,
  takesGroundLoadout,
  unitCatalogRow,
  validateUnitShipModel,
} from "./unit-ship-editor";
import {
  analyzeUnitLoadoutReadiness,
  autoTuneUnitThermalSink,
  healUnitHardpointLoadout,
} from "./unit-hardpoint-audit";
import {
  analyzeUnitSurvivabilityProfile,
  analyzeUnitVulnerability,
  healUnitVulnerabilityIntegrity,
} from "./unit-vulnerability";
import { auditFleetRosterCoverage, buildFleetBalanceReport } from "./fleet-balance";
import { analyzeHullLayupReadiness, healHullLayupFleetPack } from "./hull-layup-audit";
import {
  analyzeShipFlightReadiness,
  auditShipLogisticsRail,
  healShipFlightLogistics,
} from "./ship-logistics-rail-audit";
import { auditCabTemplates, auditWorkshopTariff, clampTariffToBayCeiling } from "./workshop-cab-audit";

const REPO_ROOT = path.resolve(__dirname, "../../../..");
const CONTENT_DIR = path.join(REPO_ROOT, "crates/tacsim/content");
const LOOKS_DIR = path.join(REPO_ROOT, "crates/mush-pixel/looks");

function readJson(filePath: string): JsonValue {
  return JSON.parse(readFileSync(filePath, "utf8")) as JsonValue;
}

function listFiles(dir: string, ext: string): string[] {
  const out: string[] = [];
  for (const ent of readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, ent.name);
    if (ent.isDirectory()) out.push(...listFiles(full, ext));
    else if (ent.name.endsWith(ext)) out.push(full);
  }
  return out.sort();
}

describe("T-8: Studio auditors and simulators on real shipped crates/tacsim/content packs", () => {
  it("audits shipped market/goods.json with zero errors and no-op repair (including 17 hull kits)", () => {
    const goodsDoc = readJson(path.join(CONTENT_DIR, "market/goods.json"));
    const report = auditGoodsCatalog(goodsDoc);
    expect(report.totalGoods).toBeGreaterThan(20);
    expect(report.findings.filter((f) => f.severity === "error")).toEqual([]);
    expect(report.errorCount).toBe(0);

    const repair = repairInvalidGoodMeasures(goodsDoc);
    expect(repair.fixedCount).toBe(0);

    // Pin shipped provisions ration (4 kg / 10 L per crew-day)
    const rawGoods = ((goodsDoc as Record<string, unknown>).goods ?? []) as Array<Record<string, unknown>>;
    const prov = rawGoods.find((g) => g.id === "provisions");
    const provMeasures = (prov?.measures ?? {}) as Record<string, number>;
    expect(provMeasures["si.mass_kg"]).toBe(4);
    expect(provMeasures["si.volume_l"]).toBe(10);
  });

  it("audits all shipped atlas neighborhoods and regions with zero errors", () => {
    const atlasDir = path.join(CONTENT_DIR, "atlas");
    const neighborhoods = listFiles(atlasDir, ".json").filter((f) =>
      path.basename(f).startsWith("neighborhood."),
    );
    expect(neighborhoods.length).toBeGreaterThanOrEqual(10);

    for (const file of neighborhoods) {
      const doc = readJson(file);
      const bp = extractStationBlueprint(doc);
      expect(bp, path.basename(file)).not.toBeNull();
      const layoutIssues = validateStationBlueprint(bp!);
      expect(
        layoutIssues.filter((i) => i.severity === "error"),
        `${path.basename(file)} layout errors`,
      ).toEqual([]);

      // Extract pack's own theme.banned if authored, else default
      const entries = ((doc as Record<string, unknown>).entries ?? {}) as Record<string, Record<string, unknown>>;
      const nhEntry = Object.values(entries).find((e) => e.kind === "neighborhood");
      const nhDef = (nhEntry?.def ?? {}) as Record<string, unknown>;
      const theme = (nhDef.theme ?? {}) as Record<string, unknown>;
      const packBanned = Array.isArray(theme.banned)
        ? theme.banned.filter((x): x is string => typeof x === "string")
        : undefined;
      const prose = lintStationProse(bp!, packBanned);
      expect(
        prose.findings.filter((f) => f.severity === "error"),
        `${path.basename(file)} prose errors`,
      ).toEqual([]);
    }

    const regions = listFiles(atlasDir, ".json").filter((f) =>
      path.basename(f).startsWith("region."),
    );
    expect(regions.length).toBeGreaterThanOrEqual(10);
    for (const file of regions) {
      const doc = readJson(file);
      const entries = ((doc as Record<string, unknown>).entries ?? {}) as Record<string, Record<string, unknown>>;
      const regEntry = Object.values(entries).find((e) => e.kind === "region");
      const regDef = (regEntry?.def ?? {}) as Record<string, unknown>;
      const report = auditRegionBiome(regDef);
      expect(
        report.findings.filter((f) => f.severity === "error"),
        `${path.basename(file)} region errors`,
      ).toEqual([]);
    }
  });

  it("audits all shipped unit/ship designs, vulnerabilities, and ship interiors with zero errors", () => {
    const unitFiles = listFiles(path.join(CONTENT_DIR, "units"), ".json");
    expect(unitFiles.length).toBeGreaterThanOrEqual(15);

    for (const file of unitFiles) {
      const doc = readJson(file);
      const model = extractUnitShipModel(doc);
      expect(model, path.basename(file)).not.toBeNull();
      const issues = validateUnitShipModel(model!);
      expect(
        issues.filter((i) => i.severity === "error"),
        `${path.basename(file)} unit validation errors`,
      ).toEqual([]);

      const vuln = analyzeUnitVulnerability(doc);
      expect(vuln, path.basename(file)).not.toBeNull();
      expect(
        vuln!.diagnostics.filter((f) => f.severity === "error"),
        `${path.basename(file)} vulnerability errors`,
      ).toEqual([]);

      const interior = analyzeShipInterior(doc);
      expect(
        interior.findings.filter((f) => f.severity === "error"),
        `${path.basename(file)} interior errors`,
      ).toEqual([]);
    }
  });

  it("pins resolution.json hit curve, shipped weapons/ammunition, and duel simulator outputs", () => {
    const resolutionDoc = readJson(path.join(CONTENT_DIR, "resolution.json")) as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
    const resolution = resolutionDoc.entries?.["tacsim.resolution.stock"]?.def ?? {};
    expect(resolution.p_min).toBe(10);
    expect(resolution.p_max).toBe(950);
    expect(evaluateEngineHitPermille(0)).toBe(10);
    expect(evaluateEngineHitPermille(16000)).toBe(950);
    expect(computeEngineHitProbPct(1000, 3, 3.5)).toBe(30);
    expect(resolveEngineHitDamage(10, 120, true)).toEqual({ armorSpent: 10, internalOverflow: 70 });

    // Pin shipped ammunition damage against the duel's gun figures
    const ammoChecks: Array<[string, string]> = [
      ["he_105.json", "tacsim.weapon.cannon_105"],
      ["ap_30.json", "tacsim.weapon.autocannon_30"],
      ["laser_charge.json", "tacsim.weapon.laser_mk1"],
      ["ball_762.json", "tacsim.weapon.mg_coax"],
      ["missile_round.json", "tacsim.weapon.missile_lr"],
    ];
    for (const [ammoFile, weaponId] of ammoChecks) {
      const doc = readJson(path.join(CONTENT_DIR, "ammunition", ammoFile)) as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
      const entry = Object.values(doc.entries ?? {})[0];
      expect(entry?.def?.damage, ammoFile).toBe(gunFigures(weaponId)!.damagePerHit);
    }

    // Run duel sim between real shipped line_tank and heavy_mk1
    const lineTank = extractUnitShipModel(readJson(path.join(CONTENT_DIR, "units/line_tank.json")))!;
    const heavyTank = extractUnitShipModel(readJson(path.join(CONTENT_DIR, "units/heavy_mk1.json")))!;
    const duel = simulateUnitDuel(lineTank, {
      targetPresetId: "heavy_mk1",
      rangeM: 1000,
      targetFacet: "side",
      targetUnit: heavyTank,
    });
    expect(duel.targetArmor).toBe(450);
    expect(duel.weapons.length).toBeGreaterThan(0);
    expect(duel.weapons.every((w) => w.hitProbPct <= 95)).toBe(true);
  });

  it("audits shipped space mounts, sensors, hardware, relay service, and proving packs with zero errors", () => {
    const mountsDoc = readJson(path.join(CONTENT_DIR, "space/mounts.json")) as Record<string, Record<string, Record<string, JsonValue>>>;
    for (const [id, entry] of Object.entries(mountsDoc.entries ?? {})) {
      if (entry.kind !== "space_mount") continue;
      const rep = analyzeSpaceMountBallistics(entry.def ?? null);
      expect(
        rep.findings.filter((f) => f.severity === "error"),
        `space mount ${id}`,
      ).toEqual([]);
    }

    const sensorFiles = listFiles(path.join(CONTENT_DIR, "sensors"), ".json");
    expect(sensorFiles.length).toBeGreaterThanOrEqual(4);
    for (const file of sensorFiles) {
      const doc = readJson(file) as Record<string, Record<string, Record<string, JsonValue>>>;
      for (const [id, entry] of Object.entries(doc.entries ?? {})) {
        if (entry.kind !== "sensor") continue;
        const rep = analyzeSensorEwMatrix(entry.def ?? null);
        expect(
          rep.findings.filter((f) => f.severity === "error"),
          `sensor ${id}`,
        ).toEqual([]);
        const jam2 = rep.scenarios.find((s) => s.id === "jam2_filter" || s.id === "jam2_rec");
        if (id === "tacsim.sensor.ecm_mk1" || id === "tacsim.sensor.eccm_mk1" || id === "tacsim.sensor.visual_mk1") {
          expect(rep.burnThroughTwoPodsRangeM, id).toBe(52);
          expect(jam2?.lightWoodsPierced, id).toBe(false);
        }
      }
    }

    const goodsDoc = readJson(path.join(CONTENT_DIR, "market/goods.json")) as Record<string, unknown>;
    const goods = (goodsDoc.goods ?? []) as GoodCatalogEntry[];
    const hwPack = readJson(path.join(CONTENT_DIR, "hardware/governed_hardware.json")) as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
    const hwCatDef = hwPack.entries?.["tacsim.hardware.catalogue"]?.def ?? {};
    const hwRep = analyzeGovernedHardware(hwCatDef, goods);
    expect(hwRep.tiers).toHaveLength(3);
    expect(hwRep.tankPriceCr).toBe(100_000);
    expect(hwRep.warnings).toEqual([]);
    for (const [id, entry] of Object.entries(hwPack.entries ?? {})) {
      if ((entry as unknown as Record<string, unknown>).kind !== "hardware_recipe") continue;
      const rRep = analyzeHardwareRecipe(entry.def ?? {});
      expect(rRep.warnings, `hardware_recipe ${id}`).toEqual([]);
    }

    const relayNetPack = readJson(path.join(CONTENT_DIR, "relays/luna_ceres.json")) as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
    const relayNetDef = relayNetPack.entries?.network?.def ?? {};
    const relayNetRep = analyzeRelayNetwork(relayNetDef);
    expect(relayNetRep.nodes).toHaveLength(5);
    expect(relayNetRep.links).toHaveLength(4);
    expect(relayNetRep.totalBandwidth).toBe(32);
    expect(relayNetRep.singlePointOfFailureNode).toBe("malapert");
    // Only expected topology advisory is the intentional Luna star hub SPOF
    expect(relayNetRep.warnings.filter((w) => !w.includes("single point of failure"))).toEqual([]);

    const relayServiceDoc = readJson(path.join(CONTENT_DIR, "relays/service-v1.json"));
    const relaySla = auditRelayServiceSla(relayServiceDoc);
    expect(relaySla.findings.filter((f) => f.severity === "error")).toEqual([]);

    const conductDoc = readJson(path.join(CONTENT_DIR, "proving/conduct.json"));
    const conductAudit = auditProvingConduct(conductDoc);
    expect(conductAudit.findings.filter((f) => f.severity === "error")).toEqual([]);

    const scenariosDoc = readJson(path.join(CONTENT_DIR, "proving/scenarios.json"));
    const scenAudit = auditProvingScenarios(scenariosDoc);
    expect(scenAudit.findings.filter((f) => f.severity === "error")).toEqual([]);

    const picketDoc = readJson(path.join(CONTENT_DIR, "space/picket_cast.json"));
    const picketAudit = auditPicketCast(picketDoc);
    expect(picketAudit.findings.filter((f) => f.severity === "error")).toEqual([]);

    const arenaFiles = listFiles(path.join(CONTENT_DIR, "arenas"), ".json");
    expect(arenaFiles.length).toBeGreaterThanOrEqual(2);
    for (const file of arenaFiles) {
      const rep = analyzeArenaPack(readJson(file));
      expect(rep, path.basename(file)).not.toBeNull();
      expect(rep!.arena.cols, path.basename(file)).toBeGreaterThan(0);
      expect(rep!.arena.rows, path.basename(file)).toBeGreaterThan(0);
      expect(rep!.diagnostics.filter((d) => d.severity === "error"), path.basename(file)).toEqual([]);
    }
  });

  it("checks all shipped mind scripts, envelopes, and doctrine triads with zero unknown calls or errors", () => {
    const rhaiFiles = listFiles(path.join(CONTENT_DIR, "minds"), ".rhai");
    expect(rhaiFiles.length).toBeGreaterThanOrEqual(8);
    for (const file of rhaiFiles) {
      const src = readFileSync(file, "utf8");
      const res = analyzeMindScript(src);
      expect(res.hasThinkFn, path.basename(file)).toBe(true);
      expect(res.forbiddenSymbols, path.basename(file)).toEqual([]);
      expect(res.unknownCalls, path.basename(file)).toEqual([]);
    }

    const envFiles = listFiles(path.join(CONTENT_DIR, "minds"), ".envelope.json");
    expect(envFiles.length).toBeGreaterThanOrEqual(3);
    for (const envFile of envFiles) {
      const envRaw = readFileSync(envFile, "utf8");
      const envDoc = JSON.parse(envRaw) as JsonValue;
      const envRep = analyzeMindEnvelope(envDoc);
      expect(
        envRep.findings.filter((f) => f.severity === "error"),
        path.basename(envFile),
      ).toEqual([]);

      const base = envFile.slice(0, -".envelope.json".length);
      const manifestDoc = readJson(`${base}.manifest.json`);
      const scriptSrc = readFileSync(`${base}.rhai`, "utf8");
      const triad = auditDoctrineTriad(scriptSrc, envDoc, manifestDoc, envRaw);
      expect(
        triad.findings.filter((f) => f.severity === "error"),
        `${path.basename(base)} triad`,
      ).toEqual([]);
    }
  });

  it("audits shipped lane/ceres_phobos.json, sky/outer_bodies.json, cast, quests, and looks with zero errors", () => {
    const laneDoc = readJson(path.join(CONTENT_DIR, "lane/ceres_phobos.json"));
    const netAudit = auditCorridorNetwork(laneDoc);
    expect(netAudit.findings.filter((f) => f.severity === "error")).toEqual([]);
    expect(netAudit.asymmetricPairs).toEqual([]);

    const goodsDoc = readJson(path.join(CONTENT_DIR, "market/goods.json")) as Record<string, unknown>;
    const goods = (goodsDoc.goods ?? []) as GoodCatalogEntry[];
    const arb = computeCorridorArbitrage(laneDoc, goods);
    expect(arb.length).toBeGreaterThan(0);
    const badArb = arb.filter((r) => r.routeDays !== null && (!Number.isFinite(r.profitPerDayCr ?? 0) || r.routeDays <= 0));
    expect(badArb).toEqual([]);

    const voy = simulateCorridorVoyages(laneDoc, goods, "dray");
    expect(voy.legs.length).toBeGreaterThan(0);
    expect(voy.unreachableLegCount).toBe(0);

    const outerDoc = readJson(path.join(CONTENT_DIR, "sky/outer_bodies.json"));
    const outerRep = analyzeOuterBodiesPack(outerDoc);
    const outerAudit = auditOuterBodiesPack(outerDoc);
    expect(outerAudit.findings.filter((f) => f.severity === "error")).toEqual([]);
    const byId = indexBodiesById(outerRep.bodies);
    const europa = outerRep.bodies.find((b) => b.id === "europa");
    if (europa) {
      const pos = bodyPositionAuAtDay(europa, 0, byId);
      // Europa orbits Jupiter (~5.2 AU), NOT the Sun at 0.0045 AU!
      expect(Math.hypot(pos.xAu, pos.yAu)).toBeGreaterThan(4.0);
    }

    const castFiles = listFiles(path.join(CONTENT_DIR, "cast"), ".json");
    expect(castFiles.length).toBeGreaterThanOrEqual(5);
    for (const file of castFiles) {
      const doc = readJson(file);
      const npcs = extractNpcModels(doc);
      const pools = extractLorePools(doc);
      const rep = auditCastPack(npcs, pools, null);
      expect(
        rep.findings.filter((f) => f.severity === "error"),
        path.basename(file),
      ).toEqual([]);
    }

    const questFiles = listFiles(path.join(CONTENT_DIR, "quests"), ".json");
    expect(questFiles.length).toBeGreaterThanOrEqual(5);
    for (const file of questFiles) {
      const doc = readJson(file) as Record<string, Record<string, unknown>>;
      const packId = String(doc.manifest?.id ?? "");
      const quests = extractQuestModels(doc as JsonValue);
      const rep = auditQuestPack(quests, null, packId);
      expect(
        rep.findings.filter((f) => f.severity === "error"),
        path.basename(file),
      ).toEqual([]);
    }

    const lookFiles = listFiles(LOOKS_DIR, ".json");
    expect(lookFiles.length).toBeGreaterThanOrEqual(5);
    for (const file of lookFiles) {
      const doc = readJson(file);
      const rep = auditLookSilhouette(doc);
      expect(
        rep.findings.filter((f) => f.severity === "error"),
        path.basename(file),
      ).toEqual([]);
    }
  });

  it("audits shipped industry recipes, hull kits, manufacture, workshop tariff, cab templates, and relay coverage with zero errors", () => {
    const goodsDoc = readJson(path.join(CONTENT_DIR, "market/goods.json")) as Record<string, unknown>;
    const goods = (goodsDoc.goods ?? []) as GoodCatalogEntry[];

    // Industry recipes, hulls, and relay manufacture
    for (const relPath of ["industry/recipes-v2.json", "industry/hulls-v2.json", "relays/manufacture-v1.json"]) {
      const doc = readJson(path.join(CONTENT_DIR, relPath));
      const audit = auditIndustryPack(doc, goods);
      expect(audit.recipeCount, relPath).toBeGreaterThan(0);
      expect(audit.findings.filter((f) => f.severity === "error"), relPath).toEqual([]);
      expect(audit.errorCount, relPath).toBe(0);

      const dag = buildSupplyChainGraph(doc, goods);
      expect(dag.recipes.length, relPath).toBe(audit.recipeCount);
      if (relPath === "industry/hulls-v2.json") {
        expect(dag.underwaterRecipeIds).toEqual([]);
        expect(audit.underwaterCount).toBe(0);
      }
    }

    // Workshop tariff
    const tariffDoc = readJson(path.join(CONTENT_DIR, "market/workshop_tariff.json"));
    const tariffAudit = auditWorkshopTariff(tariffDoc);
    expect(tariffAudit.errorCount).toBe(0);
    expect(tariffAudit.exceedsBayCeiling).toBe(false);
    expect(tariffAudit.refitMaxCr).toBe(800);
    expect(clampTariffToBayCeiling(tariffDoc).fixedCount).toBe(0);

    // Cab templates against every real shipped unit in crates/tacsim/content/units
    const unitFiles = listFiles(path.join(CONTENT_DIR, "units"), ".json");
    const unitsCatalog: UnitCatalogEntry[] = unitFiles.map((file) => {
      const doc = readJson(file) as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
      const [unitId, entry] = Object.entries(doc.entries ?? {})[0]!;
      const def = (entry?.def ?? {}) as Record<string, unknown>;
      const logi = (def.logistics ?? null) as Record<string, unknown> | null;
      return {
        pack_id: unitId,
        repo_path: `units/${path.basename(file)}`,
        unit_id: unitId,
        label: String(def.label ?? unitId),
        class: "vehicle",
        is_ship: Boolean(logi?.drive),
        total_armor: 0,
        total_internals: 0,
        section_count: 0,
        weapon_count: 0,
        interior_room_count: 0,
        dry_mass_t: 0,
      };
    });
    const cabDoc = readJson(path.join(CONTENT_DIR, "industry/cab_templates.json"));
    const cabAudit = auditCabTemplates(cabDoc, unitsCatalog);
    expect(cabAudit.templateCount).toBe(2);
    expect(cabAudit.coveredUnitCount).toBe(9);
    expect(cabAudit.errorCount).toBe(0);
    expect(cabAudit.uncoveredGroundUnits).toEqual([]);

    // Relay coverage against all real shipped atlas neighborhoods
    const atlasDir = path.join(CONTENT_DIR, "atlas");
    const stationsCatalog: StationCatalogEntry[] = listFiles(atlasDir, ".json")
      .filter((f) => path.basename(f).startsWith("neighborhood."))
      .map((file) => {
        const doc = readJson(file) as Record<string, Record<string, unknown>>;
        const manifest = (doc.manifest ?? {}) as Record<string, unknown>;
        const entries = (doc.entries ?? {}) as Record<string, Record<string, unknown>>;
        const rooms = Object.entries(entries)
          .filter(([, e]) => e.kind === "room")
          .map(([id, e]) => ({
            id,
            name: String(((e.def ?? {}) as Record<string, unknown>).name ?? id),
            zone: "",
            tags: [],
            details: [],
          }));
        return {
          pack_id: String(manifest.id ?? ""),
          version: Number(manifest.version ?? 1),
          latched_version: Number(manifest.version ?? 1),
          rooms,
        };
      });
    const relayNetPack = readJson(path.join(CONTENT_DIR, "relays/luna_ceres.json")) as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
    const relayDef = relayNetPack.entries?.network?.def ?? {};
    const covAudit = auditRelayCoverage(relayDef, stationsCatalog);
    expect(covAudit.auditedStationCount).toBe(8);
    expect(covAudit.errorCount).toBe(0);
    expect(covAudit.warningCount).toBe(0);
    expect(covAudit.coverageScore).toBe(100);
    expect(syncRelayStationCoverage(relayDef, stationsCatalog).fixedCount).toBe(0);
  });

  const unitFiles = listFiles(path.join(CONTENT_DIR, "units"), ".json");
  const shippedUnitRows = unitFiles.flatMap((file) => {
    const doc = readJson(file) as { manifest: { id: string }; entries: Record<string, { kind: string; def: JsonValue }> };
    return Object.entries(doc.entries)
      .filter(([, entry]) => entry.kind === "unit")
      .map(([id, entry]) => unitCatalogRow(doc.manifest.id, `units/${path.basename(file)}`, id, entry.def)!);
  });

  it("offers no unit heal on any shipped unit, and no tool that lowers a figure", () => {
    expect(unitFiles.length).toBeGreaterThanOrEqual(24);
    for (const file of unitFiles) {
      const name = path.basename(file);
      const doc = readJson(file);
      expect(analyzeUnitLoadoutReadiness(doc).needsHealing, name).toBe(false);
      expect(healUnitHardpointLoadout(doc).doc, name).toBe(doc);
      expect(autoTuneUnitThermalSink(doc).updated, name).toBe(doc);
      expect(analyzeUnitSurvivabilityProfile(doc)!.needsHealing, name).toBe(false);
      expect(healUnitVulnerabilityIntegrity(doc).doc, name).toBe(doc);
      expect(healShipInteriorFull(doc).doc, name).toBe(doc);
      expect(healShipFlightLogistics(doc).doc, name).toBe(doc);
      expect(analyzeShipFlightReadiness(doc).totalErrors, name).toBe(0);
    }
  });

  it("counts provisions the same way in the interior and the logistics tab", () => {
    const doc = readJson(path.join(CONTENT_DIR, "units/dray.json"));
    expect(auditShipLogisticsRail(doc).provisionsCrewDays).toBe(60);
    expect(analyzeShipInterior(doc)!.crewEnduranceDays).toBe(60);
  });

  it("reads the shipped fleet without an anomaly, and mends no shipped hull recipe", () => {
    const report = buildFleetBalanceReport(shippedUnitRows, null);
    expect(report.rows).toHaveLength(shippedUnitRows.length);
    // What is left compares a unit with the median of its class.
    const notes = report.rows.flatMap((r) => r.anomalies);
    expect(notes.filter((note) => !note.includes("class median"))).toEqual([]);
    expect(auditFleetRosterCoverage(report).findings.filter((f) => f.severity === "error")).toEqual([]);
    const walkers = shippedUnitRows.filter((r) => r.class === "walker").map((r) => r.unit_id);
    expect(walkers).toEqual(["tacsim.unit.biped_mk1", "tacsim.unit.biped_mk2"]);

    const hulls = readJson(path.join(CONTENT_DIR, "industry/hulls-v2.json"));
    const hullReport = analyzeHullLayupReadiness(hulls, shippedUnitRows);
    expect(hullReport.audit.findings).toEqual([]);
    expect(hullReport.audit.hullCount).toBe(17);
    expect(hullReport.audit.heavyHullCount).toBe(11);
    expect(hullReport.autoFixableCount).toBe(0);
    expect(healHullLayupFleetPack(hulls, shippedUnitRows).doc).toBe(hulls);
  });

  it("lets each class of shipped unit take a loadout only if it takes ground guns", () => {
    for (const file of unitFiles) {
      const name = path.basename(file);
      const doc = readJson(file);
      const model = extractUnitShipModel(doc)!;
      for (const preset of UNIT_LOADOUT_PRESETS) {
        const next = applyUnitLoadoutPreset(doc, preset.id);
        if (!takesGroundLoadout(model)) {
          expect(next, name).toBe(doc);
          continue;
        }
        const errors = validateUnitShipModel(extractUnitShipModel(next)!).filter((i) => i.severity === "error");
        expect(errors, `${name} ${preset.id}`).toEqual([]);
        const sights = extractUnitShipModel(next)!.components.filter(
          (c) => c.refId === "tacsim.sensor.visual_mk1" || c.refId === "tacsim.sensor.thermal_mk1",
        );
        expect(sights.length, `${name} ${preset.id}`).toBeLessThanOrEqual(1);
      }
    }
  });
});
