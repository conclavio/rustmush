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
import { WEAPON_PRESETS, resolveEngineHitDamage, simulateUnitDuel } from "./combat-duel-sim";
import { computeCorridorArbitrage } from "./corridor-arbitrage";
import { auditCorridorNetwork } from "./corridor-network-audit";
import { simulateCorridorVoyages } from "./corridor-voyage-sim";
import { auditPicketCast, auditProvingScenarios } from "./encounter-studio";
import { auditGoodsCatalog, repairInvalidGoodMeasures } from "./goods-catalog-audit";
import { analyzeGovernedHardware, analyzeRelayNetwork } from "./hardware-relay-studio";
import { auditLookSilhouette } from "./look-silhouette-audit";
import { analyzeMindEnvelope, auditDoctrineTriad } from "./mind-envelope-studio";
import { analyzeMindScript } from "./mind-script-editor";
import { extractLorePools, extractNpcModels } from "./npc-editor";
import { analyzeOuterBodiesPack, auditOuterBodiesPack, bodyPositionAuAtDay, indexBodiesById } from "./outer-bodies-studio";
import { extractQuestModels } from "./quest-editor";
import { auditQuestPack } from "./quest-integrity-audit";
import { auditProvingConduct, auditRelayServiceSla } from "./relay-conduct-studio";
import { analyzeSensorEwMatrix } from "./sensor-ew-matrix";
import { analyzeShipInterior } from "./ship-interior-audit";
import { analyzeSpaceMountBallistics } from "./space-mount-ballistics";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import { auditRegionBiome, lintStationProse } from "./station-prose-linter";
import type { GoodCatalogEntry } from "./store";
import { extractUnitShipModel, validateUnitShipModel } from "./unit-ship-editor";
import { analyzeUnitVulnerability } from "./unit-vulnerability";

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

    // Pin shipped ammunition damage against WEAPON_PRESETS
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
      expect(entry?.def?.damage, ammoFile).toBe(WEAPON_PRESETS[weaponId]!.damagePerHit);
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
    const hwDoc = readJson(path.join(CONTENT_DIR, "hardware/governed_hardware.json")) as Record<string, unknown>;
    const hwRep = analyzeGovernedHardware(hwDoc, goods);
    expect(hwRep.warnings).toEqual([]);

    const relayNetDoc = readJson(path.join(CONTENT_DIR, "relays/luna_ceres.json")) as Record<string, unknown>;
    const relayNetRep = analyzeRelayNetwork(relayNetDoc);
    expect(relayNetRep.warnings).toEqual([]);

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
});
