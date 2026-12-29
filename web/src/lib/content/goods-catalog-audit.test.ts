import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeGoodsCatalogReadiness,
  analyzeGoodsValueChain,
  auditGoodsCatalog,
  benchmarkGoodsEconomyDensity,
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

  it("audits shipped market/goods.json value-chain at 100%", () => {
    const goodsPath = path.resolve(process.cwd(), "../crates/tacsim/content/market/goods.json");
    const shipped = JSON.parse(fs.readFileSync(goodsPath, "utf-8")) as JsonValue;
    const rep = analyzeGoodsValueChain(shipped);
    expect(rep.links.length).toBeGreaterThanOrEqual(3);
    expect(rep.invertedLinkCount).toBe(0);
    expect(rep.underBreakEvenCount).toBe(0);
    expect(rep.holdOutlierCount).toBe(0);
    expect(rep.valueChainScore).toBe(100);

    const ready = analyzeGoodsCatalogReadiness(shipped);
    expect(ready.isGoodsTable).toBe(true);
    expect(ready.hasRequiredMeasures).toBe(true);
    expect(ready.hasPropellant).toBe(true);
    expect(ready.hasProvisions).toBe(true);
    expect(ready.totalErrors).toBe(0);
    expect(ready.totalWarnings).toBe(0);
    expect(ready.readinessScore).toBe(100);
    expect(ready.readyForRelease).toBe(true);
  });

  it("judges neither a mineral counted in cases nor a find as ore that somebody mills", () => {
    const good = (over: Record<string, JsonValue>): JsonValue => ({
      id: "x_ore", label: "X", family: "metals", class: "trade", ledger_unit: "t", stowage: "stow.ore",
      measures: { "si.mass_kg": 1000, "si.volume_l": 500 }, reference_major: 9000, ...over,
    });
    const table = (over: Record<string, JsonValue>): JsonValue => ({
      version: 12,
      goods: [good(over), good({ id: "metals", label: "Metals", stowage: "stow.bulk", reference_major: 200 })],
    });
    const links = (over: Record<string, JsonValue>) => {
      const rep = analyzeGoodsValueChain(table(over));
      return [rep.links.length, rep.invertedLinkCount];
    };
    expect(links({})).toEqual([1, 1]);
    expect(links({ ledger_unit: "case" })).toEqual([0, 0]);
    expect(links({ is_find: true })).toEqual([0, 0]);
    // Nor by what a whole hold of them is worth.
    const dear = (over: Record<string, JsonValue>) => {
      const doc = table({ stowage: "stow.bulk", ...over });
      return [analyzeGoodsValueChain(doc).holdOutlierCount, auditGoodsCatalog(doc).findings.filter((it) => it.code === "HIGH_HOLD_VALUE_OUTLIER").length];
    };
    expect(dear({})).toEqual([1, 1]);
    expect(dear({ ledger_unit: "case" })).toEqual([0, 0]);
  });

  it("scores an empty goods table as faulty", () => {
    const emptyGoods: JsonValue = { version: 10, measures: [], goods: [] };
    const before = analyzeGoodsCatalogReadiness(emptyGoods);
    expect(before.totalErrors).toBe(5);
    expect(before.readyForRelease).toBe(false);
  });

  it("benchmarks shipped market/goods.json economy price tiers, value density, and stowage balance (PR 256)", () => {
    const empty = benchmarkGoodsEconomyDensity(null);
    expect(empty.totalBenchmarkedGoods).toBe(0);
    expect(empty.diversityScore).toBe(0);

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
