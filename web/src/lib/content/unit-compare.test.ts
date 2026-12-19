import { describe, expect, it } from "vitest";
import {
  buildBenchmarkComparisonUnit,
  compareUnits,
  formatUnitComparisonMarkdown,
  resolveComparisonOpponent,
} from "./unit-compare";
import type { UnitCatalogEntry } from "./store";

describe("unit-compare workbench model", () => {
  it("computes head-to-head duel verdict, signed metric deltas, and Markdown table", () => {
    const heavy = buildBenchmarkComparisonUnit("heavy_mk1");
    const scout = buildBenchmarkComparisonUnit("scout_mk1");

    const report = compareUnits(heavy, scout, { rangeM: 1000, facet: "front", rightIsExact: true });
    expect(report.verdict).toBe("left_advantage");
    expect(report.verdictSummary).toContain(heavy.label);

    const armorRow = report.metrics.find((m) => m.key === "total_armor")!;
    expect(armorRow.winner).toBe("left");
    expect(armorRow.delta).toBeGreaterThan(0);

    const speedRow = report.metrics.find((m) => m.key === "top_speed_kmh")!;
    expect(speedRow.winner).toBe("right");
    expect(speedRow.delta).toBeLessThan(0);

    const ttkRow = report.metrics.find((m) => m.key === "ttk_s")!;
    expect(ttkRow.higherIsBetter).toBe(false);
    expect(ttkRow.winner).toBe("left");

    const md = formatUnitComparisonMarkdown(report);
    expect(md).toContain("### Unit Comparison:");
    expect(md).toContain("| Total Armor |");
    expect(md).toContain("| Head-to-Head TTK |");
  });

  it("includes ship delta-v, loaded accel, and payload ceiling rows when comparing ships", () => {
    const corvette = buildBenchmarkComparisonUnit("corvette");
    const dray = buildBenchmarkComparisonUnit("dray");

    const report = compareUnits(corvette, dray, { rangeM: 1500, facet: "front" });
    expect(report.metrics.some((m) => m.key === "delta_v_kms")).toBe(true);
    expect(report.metrics.some((m) => m.key === "effective_accel_g")).toBe(true);
    const payloadRow = report.metrics.find((m) => m.key === "payload_t")!;
    expect(payloadRow.winner).toBe("right"); // Dray carries larger payload ceiling
  });

  it("resolves live catalog opponents to estimates until loaded exact models arrive", () => {
    const catalogUnits: UnitCatalogEntry[] = [
      {
        pack_id: "tacsim.unit.custom_heavy",
        repo_path: "units/custom_heavy.json",
        unit_id: "tacsim.unit.custom_heavy",
        label: "Custom Heavy",
        class: "armour",
        is_ship: false,
        dry_mass_t: 0,
        interior_room_count: 0,
        total_armor: 1400,
        total_internals: 300,
        section_count: 3,
        weapon_count: 2,
      },
    ];
    const est = resolveComparisonOpponent("catalog:tacsim.unit.custom_heavy", catalogUnits, {});
    expect(est.isExact).toBe(false);
    expect(est.unit.label).toBe("Custom Heavy");
    expect(est.unit.totalArmor).toBe(1400);

    const exactModel = { ...buildBenchmarkComparisonUnit("heavy_mk1"), unitId: "tacsim.unit.custom_heavy", label: "Custom Heavy Exact" };
    const loaded = resolveComparisonOpponent("catalog:tacsim.unit.custom_heavy", catalogUnits, {
      "tacsim.unit.custom_heavy": exactModel,
    });
    expect(loaded.isExact).toBe(true);
    expect(loaded.unit.label).toBe("Custom Heavy Exact");
  });
});
