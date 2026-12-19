import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeToolSortie,
  auditResourceTable,
  normalizeResourceCodes,
  normalizeToolSortieParams,
} from "./resource-tool-audit";

describe("auditResourceTable & normalizeResourceCodes", () => {
  it("flags duplicate codes, invalid ticker formatting, and orphan resource families, then normalizes", () => {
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

    const { doc: fixed, fixedCount } = normalizeResourceCodes(doc);
    expect(fixedCount).toBe(2);
    const after = auditResourceTable(fixed);
    expect(after.errorCount).toBe(0);
    expect(after.findings.some((f) => f.code === "INVALID_RESOURCE_CODE")).toBe(false);
  });
});

describe("analyzeToolSortie & normalizeToolSortieParams", () => {
  it("computes Doc 20 battery sortie range and drill cycles, and clamps excessive reserve floor", () => {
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

    const { doc: fixed, fixedCount } = normalizeToolSortieParams(batDoc);
    expect(fixedCount).toBe(1);
    const after = analyzeToolSortie(fixed);
    expect(after.findings).toHaveLength(0);
    expect(after.usableCapacityCu).toBe(75000);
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
});
