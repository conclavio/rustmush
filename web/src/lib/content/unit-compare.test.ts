import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  analyzeUnitMatchupParity,
  autoTuneUnitDocForMatchup,
  compareUnits,
  formatUnitComparisonMarkdown,
  resolveComparisonOpponent,
} from "./unit-compare";
import { buildBenchmarkOpponentModel } from "./combat-duel-sim";
import { extractUnitShipModel } from "./unit-ship-editor";
import type { UnitCatalogEntry } from "./store";

describe("unit-compare workbench model", () => {
  it("does not call a unit that runs dry first unable to engage (B-391)", () => {
    const heavy = buildBenchmarkOpponentModel("heavy_mk1");
    const missile = {
      ...heavy,
      components: heavy.components.map((c) =>
        c.roleKind === "weapon" ? { ...c, refId: "tacsim.weapon.missile_lr" } : c,
      ),
    };
    // A target too deep for the racks to finish, which still kills the shooter.
    const deep = { ...heavy, sections: [{ ...heavy.sections[0]!, internals: 5000 }, ...heavy.sections.slice(1)] };
    const report = analyzeUnitMatchupParity(missile, deep, { rangeM: 1000, facet: "front" });
    expect(report.leftTtkS).toBeNull();
    expect(report.rightTtkS).not.toBeNull();
    const codes = report.findings.map((f) => f.code);
    expect(codes).toContain("AMMO_DRY_BEFORE_KILL");
    expect(codes).not.toContain("UNARMED_OR_OUTRANGED");
  });

  it("computes head-to-head duel verdict, signed metric deltas, and Markdown table", () => {
    const heavy = buildBenchmarkOpponentModel("heavy_mk1");
    const scout = buildBenchmarkOpponentModel("scout_mk1");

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

  it("names a gun that no pack describes in the Markdown table", () => {
    const line = buildBenchmarkOpponentModel("line_tank");
    const odd = {
      ...line,
      components: line.components.map((c) =>
        c.roleKind === "weapon" ? { ...c, refId: "tacsim.weapon.cannon_120" } : c,
      ),
    };
    expect(formatUnitComparisonMarkdown(compareUnits(line, line))).not.toContain("Not simulated");
    expect(formatUnitComparisonMarkdown(compareUnits(odd, line))).toContain(
      "Not simulated, for want of a pack with figures: tacsim.weapon.cannon_120.",
    );
  });

  it("includes ship delta-v, loaded accel, and payload ceiling rows when comparing ships", () => {
    const corvette = buildBenchmarkOpponentModel("corvette");
    const dray = buildBenchmarkOpponentModel("dray");

    const report = compareUnits(corvette, dray, { rangeM: 1500, facet: "front" });
    expect(report.metrics.some((m) => m.key === "delta_v_kms")).toBe(true);
    expect(report.metrics.some((m) => m.key === "effective_accel_g")).toBe(true);
    const payloadRow = report.metrics.find((m) => m.key === "payload_t")!;
    expect([payloadRow.leftValue, payloadRow.rightValue]).toEqual([
      corvette.payloadCeilingKg / 1000,
      dray.payloadCeilingKg / 1000,
    ]);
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

    // A benchmark is the shipped unit itself, so it is no estimate.
    const bench = resolveComparisonOpponent("line_tank", catalogUnits, {});
    expect(bench.isExact).toBe(true);
    expect(bench.unit.unitId).toBe("tacsim.unit.line_tank");

    const exactModel = { ...buildBenchmarkOpponentModel("heavy_mk1"), unitId: "tacsim.unit.custom_heavy", label: "Custom Heavy Exact" };
    const loaded = resolveComparisonOpponent("catalog:tacsim.unit.custom_heavy", catalogUnits, {
      "tacsim.unit.custom_heavy": exactModel,
    });
    expect(loaded.isExact).toBe(true);
    expect(loaded.unit.label).toBe("Custom Heavy Exact");
  });

  it("analyzes 3-range matchup parity and auto-tunes thermal & hull scaling idempotently across parity, counter, and survivor modes", () => {
    const protoDoc = {
      manifest: { id: "tacsim.pack.proto_tank", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.proto_tank": {
          kind: "unit",
          def: {
            label: "Proto Tank Mk0",
            class: "armour",
            sensor_height_cm: 210,
            heat_max: 24,
            heat_dissipation_per_s: 1,
            sections: [
              {
                id: "hull",
                internals: 140,
                facets: [
                  { id: "front", armor: 220 },
                  { id: "left", armor: 150 },
                  { id: "right", armor: 150 },
                  { id: "rear", armor: 90 },
                ],
                consequences: [{ kind: "destroy_unit" }],
              },
            ],
            components: [
              { id: "main_gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
              { id: "coax", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
            ],
            silhouettes: [
              { band: "front", width_cm: 350, height_cm: 230 },
              { band: "left", width_cm: 700, height_cm: 230 },
              { band: "right", width_cm: 700, height_cm: 230 },
              { band: "rear", width_cm: 350, height_cm: 230 },
            ],
          },
        },
      },
    };
    const heavy = buildBenchmarkOpponentModel("heavy_mk1");
    const left = extractUnitShipModel(protoDoc)!;
    const before = analyzeUnitMatchupParity(left, heavy, { rangeM: 1000, facet: "front", goalMode: "parity" });
    expect(before.meetsGoal).toBe(false);
    expect(before.rangeBands).toHaveLength(3);
    expect(before.findings.some((f) => f.code === "SEVERE_TTK_DEFICIT")).toBe(true);
    expect(before.findings.some((f) => f.code === "THERMAL_OVERHEAT_BEFORE_KILL")).toBe(true);

    const tune1 = autoTuneUnitDocForMatchup(protoDoc, heavy, { rangeM: 1000, facet: "front", goalMode: "parity" });
    expect(tune1.changed).toBe(true);
    expect(tune1.tunedThermal).toBe(true);
    expect(tune1.tunedHullScale).toBe(true);
    expect(tune1.afterReport.meetsGoal).toBe(true);
    expect(tune1.afterReport.grade).toBe("A");
    expect(tune1.afterReport.matchupScore).toBe(100);

    const tune2 = autoTuneUnitDocForMatchup(tune1.doc, heavy, { rangeM: 1000, facet: "front", goalMode: "parity" });
    expect(tune2.changed).toBe(false);

    // Survivor mode & shipped line_tank.json
    const shippedPath = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", "units", "line_tank.json");
    const shippedDoc = JSON.parse(fs.readFileSync(shippedPath, "utf8"));
    const surv1 = autoTuneUnitDocForMatchup(shippedDoc, heavy, {
      rangeM: 1000,
      facet: "front",
      goalMode: "survivor",
      targetSurvivalS: 45,
    });
    expect(surv1.afterReport.meetsGoal).toBe(true);
    expect(surv1.afterReport.rightTtkS!).toBeGreaterThanOrEqual(45);
    const surv2 = autoTuneUnitDocForMatchup(surv1.doc, heavy, {
      rangeM: 1000,
      facet: "front",
      goalMode: "survivor",
      targetSurvivalS: 45,
    });
    expect(surv2.changed).toBe(false);
  });
});
