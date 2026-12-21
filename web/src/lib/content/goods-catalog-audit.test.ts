import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeGoodsCatalogReadiness,
  analyzeGoodsValueChain,
  auditGoodsCatalog,
  benchmarkGoodsEconomyDensity,
  healGoodsCatalogFull,
  normalizeGoodsPriceTiers,
  repairInvalidGoodMeasures,
} from "./goods-catalog-audit";

const SAMPLE_GOODS_DOC: JsonValue = {
  version: 10,
  measures: [
    { id: "si.mass_kg", unit: "kg", word: "mass" },
    { id: "si.volume_l", unit: "L", word: "volume" },
  ],
  goods: [
    {
      id: "metals",
      label: "Metal Concentrate",
      class: "trade",
      stowage: "stow.bulk",
      measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
      reference_major: 200,
    },
    {
      id: "osmium_glitch",
      label: "Hyperdense Brick",
      class: "trade",
      stowage: "stow.bulk",
      measures: { "si.mass_kg": 1000, "si.volume_l": 20 },
      reference_major: 5000,
    },
    {
      id: "broken_good",
      label: "Broken Entry",
      class: "trade",
      stowage: "stow.ore",
      measures: { "si.mass_kg": 0, "si.volume_l": -5 },
      reference_major: 0,
    },
  ],
};

describe("goods-catalog-audit", () => {
  it("computes stowage buckets, flags invalid prices/measures/density/outliers, and repairs invalid measures", () => {
    const rep = auditGoodsCatalog(SAMPLE_GOODS_DOC);
    expect(rep.totalGoods).toBe(3);
    expect(rep.stowageBuckets.map((b) => b.stowage)).toEqual(["stow.bulk", "stow.ore"]);
    expect(rep.findings.some((f) => f.code === "INVALID_PRICE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "INVALID_MEASURES")).toBe(true);
    expect(rep.findings.some((f) => f.code === "EXTREME_BULK_DENSITY")).toBe(true);
    expect(rep.findings.some((f) => f.code === "HIGH_HOLD_VALUE_OUTLIER")).toBe(true);
    expect(rep.topHoldValueGoods[0]?.id).toBe("osmium_glitch");

    const { updated, fixedCount } = repairInvalidGoodMeasures(SAMPLE_GOODS_DOC);
    expect(fixedCount).toBe(3);
    const after = auditGoodsCatalog(updated);
    expect(after.errorCount).toBe(0);
  });

  it("flags and repairs empty good IDs, duplicate IDs, and non-canonical stowage classes", () => {
    const broken: JsonValue = {
      version: 10,
      goods: [
        { id: "", label: "Nameless", class: "trade", stowage: "crate", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 }, reference_major: 50 },
        { id: "metals", label: "Metals A", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 400 }, reference_major: 200 },
        { id: "metals", label: "Metals B", class: "trade", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 400 }, reference_major: 200 },
      ],
    };
    const rep = auditGoodsCatalog(broken);
    expect(rep.findings.some((f) => f.code === "EMPTY_GOOD_ID")).toBe(true);
    expect(rep.findings.some((f) => f.code === "DUPLICATE_GOOD_ID")).toBe(true);
    expect(rep.findings.some((f) => f.code === "UNKNOWN_STOWAGE_CLASS")).toBe(true);

    const { updated, fixedCount } = repairInvalidGoodMeasures(broken);
    expect(fixedCount).toBe(3);
    const after = auditGoodsCatalog(updated);
    expect(after.errorCount).toBe(0);
    expect(after.warningCount).toBe(0);
    expect(repairInvalidGoodMeasures(updated).updated).toBe(updated);

    // Unrounded bulk density edge: 1 kg / 100.4 L = 0.00996 < 0.01 must still flag EXTREME_BULK_DENSITY
    const ultraLight: JsonValue = {
      version: 10,
      goods: [
        { id: "foam", label: "Aerogel", class: "trade", stowage: "stow.general", measures: { "si.mass_kg": 1, "si.volume_l": 100.4 }, reference_major: 50 },
      ],
    };
    expect(auditGoodsCatalog(ultraLight).findings.some((f) => f.code === "EXTREME_BULK_DENSITY")).toBe(true);
  });

  it("audits shipped market/goods.json value-chain at 100% Grade A with zero adjustments", () => {
    const goodsPath = path.resolve(process.cwd(), "../crates/tacsim/content/market/goods.json");
    const shipped = JSON.parse(fs.readFileSync(goodsPath, "utf-8")) as JsonValue;
    const rep = analyzeGoodsValueChain(shipped);
    expect(rep.links.length).toBeGreaterThanOrEqual(3);
    expect(rep.invertedLinkCount).toBe(0);
    expect(rep.underBreakEvenCount).toBe(0);
    expect(rep.holdOutlierCount).toBe(0);
    expect(rep.valueChainScore).toBe(100);
    expect(rep.valueChainGrade).toBe("A");
    expect(normalizeGoodsPriceTiers(shipped).adjustedCount).toBe(0);

    const ready = analyzeGoodsCatalogReadiness(shipped);
    expect(ready.isGoodsTable).toBe(true);
    expect(ready.hasRequiredMeasures).toBe(true);
    expect(ready.hasPropellant).toBe(true);
    expect(ready.hasProvisions).toBe(true);
    expect(ready.totalErrors).toBe(0);
    expect(ready.totalWarnings).toBe(0);
    expect(ready.readinessScore).toBe(100);
    expect(ready.grade).toBe("A");
    expect(ready.readyForRelease).toBe(true);
    expect(healGoodsCatalogFull(shipped).changed).toBe(false);
  });

  it("bootstraps an empty goods table with measures, starter cargo, and voyage consumables to 100% Grade A", () => {
    const emptyGoods: JsonValue = { version: 10, measures: [], goods: [] };
    const before = analyzeGoodsCatalogReadiness(emptyGoods);
    expect(before.totalErrors).toBe(5);
    expect(before.readyForRelease).toBe(false);

    const healed = healGoodsCatalogFull(emptyGoods);
    expect(healed.changed).toBe(true);
    expect(healed.synthesizedMeasuresAndConsumables).toBe(7); // 2 measures + 3 starter goods + propellant + provisions
    expect(healed.afterReadiness.readinessScore).toBe(100);
    expect(healed.afterReadiness.grade).toBe("A");
    expect(healed.afterReadiness.readyForRelease).toBe(true);
    expect(healGoodsCatalogFull(healed.doc).changed).toBe(false);
  });

  it("benchmarks shipped market/goods.json economy price tiers, value density, and stowage balance (PR 256)", () => {
    const empty = benchmarkGoodsEconomyDensity(null);
    expect(empty.totalBenchmarkedGoods).toBe(0);
    expect(empty.diversityScore).toBe(0);
    expect(empty.diversityGrade).toBe("F");

    const goodsPath = path.resolve(process.cwd(), "../crates/tacsim/content/market/goods.json");
    const shipped = JSON.parse(fs.readFileSync(goodsPath, "utf-8")) as JsonValue;
    const bench = benchmarkGoodsEconomyDensity(shipped);
    expect(bench.totalBenchmarkedGoods).toBeGreaterThanOrEqual(8);
    expect(bench.tiersCoveredCount).toBeGreaterThanOrEqual(3);
    expect(bench.massLimitedCount).toBeGreaterThan(0);
    expect(bench.volumeLimitedCount).toBeGreaterThan(0);
    expect(bench.stowageRows.length).toBeGreaterThanOrEqual(3);
    expect(bench.markdown).toContain("### Goods Economy Value-Density & Stowage Benchmark");
  });
});
