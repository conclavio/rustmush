import { describe, expect, it } from "vitest";
import type { StationCatalogEntry } from "./store";
import {
  analyzeRelayCoverageReadiness,
  auditRelayCoverage,
  healRelayNetworkCoverage,
  syncRelayStationCoverage,
} from "./relay-coverage-audit";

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

  it("sorts audited station coverage rows deterministically by stationPackId", () => {
    const stations: StationCatalogEntry[] = [
      { pack_id: "neighborhood.zeta_port", version: 1, latched_version: 1, rooms: [{ id: "room.z1", name: "Z1", zone: "", tags: [], details: [] }] },
      { pack_id: "neighborhood.alpha_port", version: 1, latched_version: 1, rooms: [{ id: "room.a1", name: "A1", zone: "", tags: [], details: [] }] },
    ];
    const def = {
      nodes: {
        z: { place: { pack: "neighborhood.zeta_port", entry: "room.z1" }, coverage: [{ pack: "neighborhood.zeta_port", entry: "room.z1" }] },
        a: { place: { pack: "neighborhood.alpha_port", entry: "room.a1" }, coverage: [{ pack: "neighborhood.alpha_port", entry: "room.a1" }] },
      },
    };
    const rep = auditRelayCoverage(def, stations);
    expect(rep.stations.map((s) => s.stationPackId)).toEqual([
      "neighborhood.alpha_port",
      "neighborhood.zeta_port",
    ]);
  });

  it("protects host places from cross-node theft, anchors empty places, and heals idempotently", () => {
    const stations: StationCatalogEntry[] = [
      ...sampleStations,
      {
        pack_id: "neighborhood.malapert_exchange",
        version: 1,
        latched_version: 1,
        rooms: [
          { id: "room.counter", name: "Counter", zone: "", tags: [], details: [] },
          { id: "room.relay", name: "Relay Core", zone: "", tags: [], details: [] },
        ],
      },
    ];
    // Node "alpha" steals "beta"'s host room (room.relay) AND has an empty place of its own!
    const broken = {
      operator_name: "Malapert Exchange",
      nodes: {
        alpha: {
          label: "Alpha",
          place: { pack: "", entry: "" },
          coverage: [
            { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
            { pack: "neighborhood.malapert_exchange", entry: "room.relay" },
          ],
        },
        beta: {
          label: "Beta",
          place: { pack: "neighborhood.malapert_exchange", entry: "room.relay" },
          coverage: [],
        },
      },
      pairs: {},
    };

    const before = analyzeRelayCoverageReadiness(broken, stations);
    expect(before.orphanPlaceNodeIds).toEqual(["alpha"]);
    expect(before.multiNodeStationPackIds).toEqual(["neighborhood.malapert_exchange"]);
    expect(before.needsHealing).toBe(true);

    const res = healRelayNetworkCoverage(broken, stations);
    expect(res.healed).toBe(true);
    expect(res.orphanPlacesRepaired).toBe(1);
    // Beta retains its own host room; Alpha cannot steal it!
    const nodes = (res.def as { nodes: Record<string, { place: { pack: string; entry: string }; coverage: Array<{ pack: string; entry: string }> }> }).nodes;
    expect(nodes.alpha!.place).toEqual({
      pack: "neighborhood.ceres_freeport",
      entry: "room.c01_berth_gallery",
    });
    expect(nodes.beta!.coverage.map((c) => c.entry)).toEqual(["room.counter", "room.relay"]);

    const after = analyzeRelayCoverageReadiness(res.def as Record<string, unknown>, stations);
    expect(after.needsHealing).toBe(false);
    expect(after.readinessScore).toBe(100);
    expect(after.readinessGrade).toBe("A");

    const second = healRelayNetworkCoverage(res.def as Record<string, unknown>, stations);
    expect(second.healed).toBe(false);
    expect(second.def).toBe(res.def);
  });
});
