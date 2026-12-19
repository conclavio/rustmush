import { describe, expect, it } from "vitest";
import type { StationCatalogEntry } from "./store";
import { auditRelayCoverage, syncRelayStationCoverage } from "./relay-coverage-audit";

const sampleStations: StationCatalogEntry[] = [
  {
    pack_id: "neighborhood.ceres_freeport",
    version: 4,
    latched_version: 4,
    rooms: [
      { id: "room.c01_berth_gallery", name: "Berth Gallery", zone: "", tags: [], details: [] },
      { id: "room.c03_arrivals", name: "Arrivals", zone: "", tags: [], details: [] },
      { id: "room.c15_maintenance", name: "Maintenance Spine", zone: "", tags: [], details: [] },
    ],
  },
];

describe("auditRelayCoverage & syncRelayStationCoverage", () => {
  it("passes cleanly when every station room is covered once and host place is included", () => {
    const def = {
      operator_name: "Malapert Exchange",
      nodes: {
        ceres: {
          label: "Ceres relay",
          place: { pack: "neighborhood.ceres_freeport", entry: "room.c15_maintenance" },
          coverage: [
            { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
            { pack: "neighborhood.ceres_freeport", entry: "room.c03_arrivals" },
            { pack: "neighborhood.ceres_freeport", entry: "room.c15_maintenance" },
          ],
        },
      },
      pairs: {},
    };

    const rep = auditRelayCoverage(def, sampleStations);
    expect(rep.auditedStationCount).toBe(1);
    expect(rep.errorCount).toBe(0);
    expect(rep.warningCount).toBe(0);
    expect(rep.coverageScore).toBe(100);
    expect(syncRelayStationCoverage(def, sampleStations).fixedCount).toBe(0);
  });

  it("flags orphan rooms, duplicates, uncovered dead-zones, and syncs them cleanly", () => {
    const broken = {
      operator_name: "Malapert Exchange",
      nodes: {
        ceres: {
          label: "Ceres relay",
          place: { pack: "neighborhood.ceres_freeport", entry: "room.c15_maintenance" },
          coverage: [
            { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
            { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
            { pack: "neighborhood.ceres_freeport", entry: "room.deleted_airlock" },
          ],
        },
      },
      pairs: {},
    };

    const before = auditRelayCoverage(broken, sampleStations);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("DUPLICATE_COVERAGE_ROOM")).toBe(true);
    expect(codes.has("ORPHAN_COVERAGE_ROOM")).toBe(true);
    expect(codes.has("PLACE_NOT_IN_COVERAGE")).toBe(true);
    expect(codes.has("UNCOVERED_STATION_ROOM")).toBe(true);

    const { def: synced, fixedCount } = syncRelayStationCoverage(broken, sampleStations);
    expect(fixedCount).toBeGreaterThanOrEqual(4);

    const after = auditRelayCoverage(synced as Record<string, unknown>, sampleStations);
    expect(after.errorCount).toBe(0);
    expect(after.warningCount).toBe(0);
    expect(after.coverageScore).toBe(100);
    expect(after.stations[0]?.coveragePct).toBe(100);
  });
});
