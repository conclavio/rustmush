import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";
import {
  analyzeMiningToolReadiness,
  analyzeResourceTableReadiness,
  analyzeToolSortie,
  applyOptimalMiningPreset,
  auditCatalogFieldOpsSuite,
  auditResourceTable,
  benchmarkMiningToolMatrix,
  classifyFieldOpsPackRole,
  isFieldOpsSuitePackDoc,
  normalizeResourceCodes,
  normalizeToolSortieParams,
  type FieldOpsSuitePackInput,
} from "./resource-tool-audit";

describe("auditResourceTable & normalizeResourceCodes", () => {
  it("flags duplicate codes, invalid ticker formatting, and orphan resource families, and leaves codes that load", () => {
    const doc: JsonValue = {
      version: 1,
      resources: [
        { id: "tacsim.metals", family: "metals", code: "met", label: "Metals", scale: 0 },
        { id: "tacsim.volatiles", family: "volatiles", code: "MET", label: "Volatiles", scale: 0 },
        { id: "tacsim.composites", family: "composites", code: "CMP", label: "Composites", scale: 0 },
      ],
    };

    const report = auditResourceTable(doc, [
      {
        id: "metals",
        label: "Metal Concentrate",
        family: "metals",
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
        reference_major: 200,
      },
    ]);

    expect(report.resourceCount).toBe(3);
    expect(report.coveredFamilyCount).toBe(1);
    expect(report.orphanFamilyCount).toBe(2);
    expect(report.findings.some((f) => f.code === "DUPLICATE_RESOURCE_CODE")).toBe(true);
    expect(report.findings.some((f) => f.code === "INVALID_RESOURCE_CODE")).toBe(true);
    expect(report.findings.some((f) => f.code === "ORPHAN_RESOURCE_FAMILY")).toBe(true);

    expect(normalizeResourceCodes(doc)).toEqual({ doc, fixedCount: 0 });
    const refused = {
      resources: [
        { family: "metals", code: "" },
        { family: "volatiles", code: "VOLATILES" },
        { family: "composites", code: "\u00e9\u00e9\u00e9\u00e9\u00e9" },
      ],
    };
    expect(normalizeResourceCodes(refused)).toEqual({
      doc: {
        resources: [
          { family: "metals", code: "MET" },
          { family: "volatiles", code: "VOLATILE" },
          { family: "composites", code: "\u00e9\u00e9\u00e9\u00e9" },
        ],
      },
      fixedCount: 3,
    });
  });
});

describe("analyzeToolSortie & normalizeToolSortieParams", () => {
  it("computes Doc 20 battery sortie range and drill cycles, and mends only a reserve the server refuses", () => {
    const batDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.battery_mk1",
      label: "Mk1 rig battery",
      role: {
        battery: {
          capacity_cu: 100000,
          bay_recharge_cu_per_ic_hour: 50000,
          drive_cu_per_nominal_cell: 15,
          reserve_permille: 400,
        },
      },
    };
    const rep = analyzeToolSortie(batDoc);
    expect(rep.roleKind).toBe("battery");
    expect(rep.usableCapacityCu).toBe(60000);
    expect(rep.fullRechargeHours).toBe(2);
    expect(rep.findings.some((f) => f.code === "RESERVE_TOO_HIGH")).toBe(true);

    expect(normalizeToolSortieParams(batDoc).fixedCount).toBe(0);
    const battery = (batDoc as { role: { battery: Record<string, number> } }).role.battery;
    for (const [reserve, mended] of [[0, 50], [1, 1], [999, 999], [1000, 999]]) {
      battery.reserve_permille = reserve!;
      expect((normalizeToolSortieParams(batDoc).doc as typeof batDoc & { role: { battery: object } }).role.battery).toEqual({
        ...battery,
        reserve_permille: mended,
      });
    }
  });

  it("computes scanner square footprint in km² and repairs quiet > sound radius", () => {
    const scanDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.scanner_mk1",
      label: "Mk1 survey mast",
      role: {
        scanner: {
          scan_s: 600,
          scan_radius_cells: 48,
          mast_cm: 250,
          scan_cu: 1000,
          sound_s: 1200,
          sound_radius_cells: 16,
          quiet_radius_cells: 24,
          sound_cu: 2000,
        },
      },
    };
    const rep = analyzeToolSortie(scanDoc);
    expect(rep.roleKind).toBe("scanner");
    expect(rep.scanSideM).toBe(970);
    expect(rep.findings.some((f) => f.code === "QUIET_EXCEEDS_SOUND_RADIUS")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeToolSortieParams(scanDoc);
    expect(fixedCount).toBe(1);
    const after = analyzeToolSortie(fixed);
    expect(after.errorCount).toBe(0);
    expect(after.quietSideM).toBe(170);
  });

  it("repairs negative drill yields, a battery that never recharges, and negative scanner radii", () => {
    const negDrill: JsonValue = {
      version: 1,
      id: "tacsim.tool.drill_bad",
      label: "Bad Drill",
      role: { drill: { cycle_s: 1800, energy_cu: 2000, yield_t: { lean: -2, fair: 0, rich: 3 } } },
    };
    const { doc: fixedDrill, fixedCount: dFix } = normalizeToolSortieParams(negDrill);
    expect(dFix).toBe(1);
    expect((fixedDrill as { role: { drill: { yield_t: { lean: number; fair: number } } } }).role.drill.yield_t.lean).toBe(1);
    expect((fixedDrill as { role: { drill: { yield_t: { lean: number; fair: number } } } }).role.drill.yield_t.fair).toBe(1);

    const deadBat: JsonValue = {
      version: 1,
      id: "tacsim.tool.bat_slow",
      label: "Slow Battery",
      role: { battery: { capacity_cu: 100000, bay_recharge_cu_per_ic_hour: 0, reserve_permille: 50 } },
    };
    const { doc: fixedBat, fixedCount: bFix } = normalizeToolSortieParams(deadBat);
    expect(bFix).toBe(1);
    expect(analyzeToolSortie(fixedBat).findings).toHaveLength(0);

    const badScan: JsonValue = {
      version: 1,
      id: "tacsim.tool.scan_neg",
      label: "Bad Scan",
      role: { scanner: { scan_radius_cells: -4, sound_radius_cells: -2, quiet_radius_cells: -1 } },
    };
    const { doc: fixedScan, fixedCount: sFix } = normalizeToolSortieParams(badScan);
    expect(sFix).toBe(3);
    expect(analyzeToolSortie(fixedScan).scanSideM).toBe(30);
  });

  it("benchmarks mining tools across the 9-cell field envelope and applies optimal same-role preset", () => {
    const slowDrill: JsonValue = {
      version: 1,
      id: "tacsim.tool.slow_drill",
      label: "Worn Drill",
      role: { drill: { cycle_s: 3600, rock_factor: 2, energy_cu: 4000, yield_t: { lean: 1, fair: 1, rich: 2 } } },
    };
    const smallBat: JsonValue = {
      version: 1,
      id: "tacsim.tool.short_battery",
      label: "Short Cell",
      role: { battery: { capacity_cu: 16000, bay_recharge_cu_per_ic_hour: 25000, drive_cu_per_nominal_cell: 20, reserve_permille: 100 } },
    };
    const drillBefore = benchmarkMiningToolMatrix(slowDrill, { shiftHours: 8 });
    const drillOpt = applyOptimalMiningPreset(slowDrill, { shiftHours: 8 });
    const drillAfter = benchmarkMiningToolMatrix(drillOpt.doc, { shiftHours: 8 });
    const drillSecond = applyOptimalMiningPreset(drillOpt.doc, { shiftHours: 8 });

    const batBefore = benchmarkMiningToolMatrix(smallBat, { shiftHours: 8 });
    const batOpt = applyOptimalMiningPreset(smallBat, { shiftHours: 8 });
    const batAfter = benchmarkMiningToolMatrix(batOpt.doc, { shiftHours: 8 });

    expect(drillBefore.cells).toHaveLength(9);
    expect(drillOpt.appliedPresetId).toBeTruthy();
    expect(drillAfter.currentRank).toBe(1);
    expect(drillSecond.appliedPresetId).toBe("");
    expect(batBefore.dominantBottleneck).toBe("range");
    expect(batAfter.reachableCellCount).toBe(9);
    expect(drillOpt.appliedPresetId).toBe("drill_fast_auger");
    expect(batOpt.appliedPresetId).toBe("battery_rapid_bay");
    expect(drillAfter.benchmarkScore).toBe(100);
    expect(batAfter.benchmarkScore).toBe(100);
  });

  it("scores real shipped resources.json and all 3 shipped mining tools at Grade A with zero auto-fixable issues", () => {
    const resPath = path.resolve(__dirname, "../../../../crates/tacsim/content/resources.json");
    const goodsPath = path.resolve(__dirname, "../../../../crates/tacsim/content/market/goods.json");
    const resDoc = JSON.parse(readFileSync(resPath, "utf-8")) as JsonValue;
    const goodsDoc = JSON.parse(readFileSync(goodsPath, "utf-8")) as { goods: GoodCatalogEntry[] };

    const resRep = analyzeResourceTableReadiness(resDoc, goodsDoc.goods);
    expect(resRep.resourceCount).toBe(10);
    expect(resRep.goodsFamilyCoveragePct).toBe(100);
    expect(resRep.totalErrors).toBe(0);
    expect(resRep.autoFixableCount).toBe(0);
    expect(resRep.grade).toBe("A");
    expect(resRep.readyForRelease).toBe(true);

    for (const toolFile of ["drill_core_mk1.json", "battery_mk1.json", "scanner_mk1.json"]) {
      const p = path.resolve(__dirname, "../../../../crates/tacsim/content/tools", toolFile);
      const tDoc = JSON.parse(readFileSync(p, "utf-8")) as JsonValue;
      const tRep = analyzeMiningToolReadiness(tDoc, 8);
      expect(tRep.totalErrors).toBe(0);
      expect(tRep.totalWarnings).toBe(0);
      expect(tRep.readinessScore).toBe(100);
      expect(tRep.grade).toBe("A");
      expect(tRep.readyForRelease).toBe(true);
    }
  });

  it("cross-audits all 6 real shipped field-ops packs at Grade A 100% with paired Mk1 rig endurance and guards empty suites", () => {
    const contentRoot = path.resolve(__dirname, "../../../../crates/tacsim/content");
    const loadDoc = (rel: string): JsonValue =>
      JSON.parse(readFileSync(path.join(contentRoot, rel), "utf-8")) as JsonValue;
    const goodsDoc = loadDoc("market/goods.json") as unknown as { goods: GoodCatalogEntry[] };
    const relPaths = [
      "tools/battery_mk1.json",
      "tools/drill_core_mk1.json",
      "tools/scanner_mk1.json",
      "resources.json",
      "market/workshop_tariff.json",
      "industry/cab_templates.json",
    ];
    const inputs: FieldOpsSuitePackInput[] = relPaths.map((rel) => ({
      packId: rel,
      doc: loadDoc(rel),
    }));

    expect(classifyFieldOpsPackRole(inputs[0]?.doc)).toBe("mining_tool");
    expect(classifyFieldOpsPackRole(inputs[3]?.doc)).toBe("resource_table");
    expect(classifyFieldOpsPackRole(inputs[4]?.doc)).toBe("workshop_tariff");
    expect(classifyFieldOpsPackRole(inputs[5]?.doc)).toBe("cab_templates");
    expect(isFieldOpsSuitePackDoc(null)).toBe(false);

    const report = auditCatalogFieldOpsSuite(inputs, goodsDoc.goods, []);
    expect(report.totalFieldOpsPacks).toBe(6);
    expect(report.readyPackCount).toBe(6);
    expect(report.blockedPackCount).toBe(0);
    expect(report.coveredToolRoles).toEqual(["battery", "drill", "scanner"]);
    expect(report.totalResourcesDefined).toBe(10);
    expect(report.templatedGroundUnits).toBe(9);
    expect(report.pairedBatteryUsableCu).toBe(95000);
    expect(report.pairedDrillCycles).toBe(47);
    expect(report.pairedRichOrePerSortieT).toBe(141);
    expect(report.pairedSortieHours).toBe(23.5);
    expect(report.pairedScansPerBattery).toBe(95);
    expect(report.pairedSoundingsPerBattery).toBe(47);
    expect(report.workshopMaxRefitCr).toBe(800);
    expect(report.workshopWithinBayCeiling).toBe(true);
    expect(report.errorCount).toBe(0);
    expect(report.warningCount).toBe(0);
    expect(report.suiteScore).toBe(100);
    expect(report.grade).toBe("A");
    expect(report.markdownReport).toContain("## Multi-Pack Surface Mining Triad, Resource Table & Field-Ops Suite Matrix");

    const emptyRep = auditCatalogFieldOpsSuite([], [], []);
    expect(emptyRep.totalFieldOpsPacks).toBe(0);
    expect(emptyRep.suiteScore).toBe(0);
    expect(emptyRep.grade).toBe("F");
    expect(emptyRep.findings.map((f) => f.code)).toEqual(["EMPTY_FIELD_OPS_SUITE"]);
  });
});
