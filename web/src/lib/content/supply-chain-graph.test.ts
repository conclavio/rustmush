import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  auditCatalogEconomyNetwork,
  auditSupplyChainResilience,
  buildSupplyChainGraph,
  formatSupplyChainResilienceMarkdown,
  isGoodsTableDoc,
  isRecipePackDoc,
} from "./supply-chain-graph";
import type { GoodCatalogEntry } from "./store";

const GOODS: GoodCatalogEntry[] = [
  {
    id: "carbon_ore",
    label: "Carbon ore",
    family: null,
    class: "ore",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: {},
    reference_major: 50,
  },
  {
    id: "structural_alloys",
    label: "Structural alloys",
    family: null,
    class: "alloy",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: {},
    reference_major: 700,
  },
  {
    id: "industrial_parts",
    label: "Industrial parts",
    family: null,
    class: "part",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.container",
    measures: {},
    reference_major: 950,
  },
];

const RECIPE_PACK = {
  manifest: { id: "tacsim.industry.recipes", version: 2, kind: "rules_definition", digest: "0".repeat(64) },
  entries: {
    fittings: {
      kind: "recipe",
      def: {
        label: "Fittings batch",
        work_units: 6,
        inputs: [
          { commodity: "structural_alloys", units: 5 },
          { commodity: "carbon_ore", units: 1 },
        ],
        outputs: [{ commodity: "industrial_parts", units: 5 }],
      },
    },
    bad_loss: {
      kind: "recipe",
      def: {
        label: "Lossy scrap melt",
        work_units: 4,
        inputs: [{ commodity: "industrial_parts", units: 2 }],
        outputs: [{ commodity: "carbon_ore", units: 1 }],
      },
    },
  },
};

describe("supply-chain-graph", () => {
  it("classifies commodities, computes layout edges, and flags underwater recipes", () => {
    const graph = buildSupplyChainGraph(RECIPE_PACK, GOODS);
    expect(graph.recipes.length).toBe(2);
    expect(graph.commodities.length).toBe(3);
    expect(graph.edges.length).toBe(5);

    const fittings = graph.recipes.find((r) => r.id === "fittings");
    expect(fittings?.underwater).toBe(false);
    expect(fittings?.grossMarginCr).toBeGreaterThan(0);

    expect(graph.underwaterRecipeIds).toContain("bad_loss");
    expect(graph.bestMarginRecipeId).toBe("fittings");
    expect(graph.unpricedCommodities).toEqual([]);

    // Output edges targeting left-column intermediate commodities connect facing edges (294 -> 169) instead of crossing boxes
    const interOut = graph.edges.find((e) => e.kind === "output" && e.commodity === "carbon_ore");
    expect(interOut?.path.startsWith("M 294 ")).toBe(true);
    expect(interOut?.path.endsWith(" 169 " + interOut.path.split(" ").pop())).toBe(true);
  });

  it("detects circular craft cycles, underwater recipes, and formats LF resilience Markdown (PR 242)", () => {
    const graph = buildSupplyChainGraph(RECIPE_PACK, GOODS);
    const rep = auditSupplyChainResilience(graph);
    expect(rep.resilient).toBe(false);
    expect(rep.cycleCommodityIds).toEqual(["carbon_ore", "industrial_parts"]);
    expect(rep.underwaterRecipeIds).toEqual(["bad_loss"]);
    expect(rep.errorCount).toBe(3);

    const md = formatSupplyChainResilienceMarkdown(rep);
    expect(md).toContain("## Supply-Chain Resilience Audit");
    expect(md).toContain("CIRCULAR_CRAFT_CYCLE");
    expect(md).toContain("UNDERWATER_RECIPE");
    expect(md.includes("\r\n")).toBe(false);
  });

  it("cross-audits real shipped market/goods.json + industry/recipes-v2.json + industry/hulls-v2.json (PR 271)", () => {
    const contentDir = path.resolve(__dirname, "../../../../crates/tacsim/content");
    const goodsDoc = JSON.parse(readFileSync(path.join(contentDir, "market/goods.json"), "utf-8")) as JsonValue;
    const recipesDoc = JSON.parse(readFileSync(path.join(contentDir, "industry/recipes-v2.json"), "utf-8")) as JsonValue;
    const hullsDoc = JSON.parse(readFileSync(path.join(contentDir, "industry/hulls-v2.json"), "utf-8")) as JsonValue;

    expect(isGoodsTableDoc(goodsDoc)).toBe(true);
    expect(isRecipePackDoc(goodsDoc)).toBe(false);
    expect(isRecipePackDoc(recipesDoc)).toBe(true);
    expect(isRecipePackDoc(hullsDoc)).toBe(true);
    expect(isGoodsTableDoc(null)).toBe(false);
    expect(isRecipePackDoc(null)).toBe(false);

    const rep = auditCatalogEconomyNetwork([
      { packId: "market/goods.json", doc: goodsDoc },
      { packId: "industry/recipes-v2.json", doc: recipesDoc },
      { packId: "industry/hulls-v2.json", doc: hullsDoc },
    ]);
    expect(rep.totalPacks).toBe(3);
    expect(rep.goodsPackCount).toBe(1);
    expect(rep.recipePackCount).toBe(1);
    expect(rep.hullPackCount).toBe(1);
    expect(rep.totalGoods).toBe(53);
    expect(rep.totalRecipes).toBe(45);
    expect(rep.standardRecipeCount).toBe(28);
    expect(rep.hullKitRecipeCount).toBe(17);
    expect(rep.maxChainDepth).toBeGreaterThanOrEqual(3);
    expect(rep.errorCount).toBe(0);
    expect(rep.unpricedCount).toBe(0);
    expect(rep.cycleCount).toBe(0);
    expect(rep.grade).toBe("B");
    expect(rep.markdownReport).toContain("## Cross-Catalog Goods & Industry Economy Network Matrix");

    const empty = auditCatalogEconomyNetwork([]);
    expect(empty.networkScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.findings.map((f) => f.code)).toEqual(["EMPTY_ECONOMY_NETWORK"]);
  });
});
