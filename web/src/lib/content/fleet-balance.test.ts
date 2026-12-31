import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  auditFleetClassTiers,
  auditFleetRosterCoverage,
  buildFleetBalanceReport,
  exportFleetBalanceMarkdown,
} from "./fleet-balance";
import { extractUnitShipModel, unitCatalogRow } from "./unit-ship-editor";
import type { JsonValue } from "../proto";
import type { UnitCatalogEntry } from "./store";

const CATALOG_UNITS: UnitCatalogEntry[] = [
  {
    pack_id: "tacsim.pack.line_tank",
    repo_path: "units/line_tank.json",
    unit_id: "tacsim.unit.line_tank",
    label: "Line Tank",
    class: "armour",
    is_ship: false,
    total_armor: 1000,
    total_internals: 400,
    section_count: 4,
    weapon_count: 2,
    interior_room_count: 0,
    dry_mass_t: 45,
  },
  {
    pack_id: "tacsim.pack.heavy_mk1",
    repo_path: "units/heavy_mk1.json",
    unit_id: "tacsim.unit.heavy_mk1",
    label: "Heavy Tank",
    class: "armour",
    is_ship: false,
    total_armor: 1200,
    total_internals: 500,
    section_count: 5,
    weapon_count: 2,
    interior_room_count: 0,
    dry_mass_t: 65,
  },
  {
    pack_id: "tacsim.pack.dray",
    repo_path: "units/dray.json",
    unit_id: "tacsim.unit.dray",
    label: "Dray Hauler",
    class: "hauler",
    is_ship: true,
    total_armor: 300,
    total_internals: 600,
    section_count: 3,
    weapon_count: 0,
    interior_room_count: 7,
    dry_mass_t: 240,
  },
];

describe("fleet-balance", () => {
  it("overlays live edited unit stats, computes class percentile, detects armor anomalies, and exports Markdown", () => {
    const draftDoc = {
      manifest: { id: "tacsim.pack.super_tank", version: 1, kind: "rules_definition", digest: "0".repeat(64) },
      entries: {
        "tacsim.unit.super_tank": {
          kind: "unit",
          def: {
            label: "Super Tank Draft",
            class: "armour",
            sections: [
              { id: "hull", internals: 500, facets: [{ id: "front", armor: 4000 }] },
            ],
            components: [],
          },
        },
      },
    };
    const model = extractUnitShipModel(draftDoc)!;
    const report = buildFleetBalanceReport(CATALOG_UNITS, model, "armor_vs_internals");

    expect(report.rows.length).toBe(4);
    expect(report.activeRow?.unitId).toBe("tacsim.unit.super_tank");
    expect(report.activeArmorPercentile).toBe(100);
    expect(report.activeRow?.anomalies.length).toBeGreaterThanOrEqual(2);
    expect(report.anomalyCount).toBeGreaterThanOrEqual(2);

    const md = exportFleetBalanceMarkdown(report);
    expect(md).toContain("Super Tank Draft (Draft)");
    expect(md).toContain("| Unit | Class |");

    // Deterministic unitId tie-break when EHP and label match
    const tied = buildFleetBalanceReport(
      [
        { ...CATALOG_UNITS[0]!, unit_id: "tacsim.unit.z_twin", label: "Twin" },
        { ...CATALOG_UNITS[0]!, unit_id: "tacsim.unit.a_twin", label: "Twin" },
      ],
      null,
    );
    expect(tied.rows.map((r) => r.unitId)).toEqual(["tacsim.unit.a_twin", "tacsim.unit.z_twin"]);
  });

  it("audits 6-role campaign fleet coverage and identifies missing wizard archetypes and structural errors (PR 241)", () => {
    const rep = buildFleetBalanceReport(CATALOG_UNITS, null);
    const cov = auditFleetRosterCoverage(rep);
    expect(cov.coveredRoleCount).toBe(2);
    expect(cov.totalRoleCount).toBe(6);
    expect(cov.roleCoveragePct).toBe(33);
    expect(cov.readyForCampaign).toBe(false);
    expect(cov.missingWizardArchetypes).toEqual([
      "corvette",
      "scout_recon",
      "assault_biped",
      "drone",
    ]);
    expect(cov.summary).toContain("2/6 roles (33%)");
  });

  it("wants a dry mass from ships and vehicles only, and guns from none that are unarmed by design", () => {
    const row = (id: string, unitClass: string, over: Partial<UnitCatalogEntry> = {}): UnitCatalogEntry => ({
      ...CATALOG_UNITS[0]!,
      unit_id: `tacsim.unit.${id}`,
      class: unitClass,
      weapon_count: 0,
      dry_mass_t: 0,
      ...over,
    });
    const errors = (rows: UnitCatalogEntry[]) =>
      auditFleetRosterCoverage(buildFleetBalanceReport(rows, null))
        .findings.filter((f) => f.severity === "error")
        .map((f) => `${f.code} ${f.unitId}`);
    expect(
      errors([row("relay_station", "station"), row("drone_mk1", "drone"), row("conduct_carrier", "armour")]),
    ).toEqual([]);
    expect(errors([row("bare_tank", "armour"), row("tv_empty", "vehicle", { weapon_count: 1 })])).toEqual([
      "UNARMED_COMBAT_UNIT tacsim.unit.bare_tank",
      "ZERO_MASS_UNIT tacsim.unit.tv_empty",
    ]);
  });

  it("judges the shipped biped against walkers, not tanks", () => {
    const units = ["biped_mk1", "biped_mk2", "line_tank", "heavy_mk1"].map(
      (id) =>
        JSON.parse(
          readFileSync(path.resolve(process.cwd(), `../crates/tacsim/content/units/${id}.json`), "utf8"),
        ) as JsonValue,
    );
    const rows = units.map((doc) => {
      const [id, entry] = Object.entries((doc as { entries: Record<string, { def: JsonValue }> }).entries)[0]!;
      return unitCatalogRow("pack", "units/x.json", id, entry.def)!;
    });
    const audit = auditFleetClassTiers(buildFleetBalanceReport(rows, extractUnitShipModel(units[0]!)));
    expect(audit.activeClass).toBe("walker");
    expect(audit.activeVerdict).toBe("within_band");
  });

});
