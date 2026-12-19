// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { render } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../lib/proto";
import {
  extractStationBlueprint,
  isCrossPackRoomRef,
  validateStationBlueprint,
} from "../lib/content/station-layout-editor";
import { auditRelayCoverage } from "../lib/content/relay-coverage-audit";
import { buildStudioExecutiveDashboard } from "../lib/content/studio-health-dashboard";
import { emptyCatalog, type CatalogData, type StationCatalogEntry } from "../lib/content/store";
import StationLayoutStudio from "./StationLayoutStudio.svelte";

function loadShippedJson(relPath: string): Record<string, unknown> {
  const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", relPath);
  return JSON.parse(fs.readFileSync(full, "utf-8")) as Record<string, unknown>;
}

function toStationCatalogEntry(doc: Record<string, unknown>): StationCatalogEntry {
  const bp = extractStationBlueprint(doc as unknown as JsonValue)!;
  return {
    pack_id: bp.packId,
    name: bp.name,
    category: bp.category,
    repo_path: `atlas/${bp.packId}.json`,
    version: 1,
    latched_version: 1,
    rooms: bp.rooms.map((r) => ({
      id: r.id,
      name: r.name,
      zone: "",
      kind: r.kind,
      access: r.access,
      floor: r.floorIndex,
      rect: r.rect,
      tags: r.tags,
      markers: r.markers,
      details: Object.keys(r.details),
    })),
  };
}

describe("Relay compound station packs & cross-pack portal validation (PR 61)", () => {
  it("classifies all 4 shipped relay compounds and validates phobos_exchange cross-pack exit with zero errors", () => {
    const phobos = loadShippedJson("atlas/neighborhood.phobos_exchange.json");
    const malapert = loadShippedJson("atlas/neighborhood.malapert_exchange.json");
    const kirkwood = loadShippedJson("atlas/neighborhood.kirkwood_depot.json");
    const mercury = loadShippedJson("atlas/neighborhood.mercury_relay.json");

    for (const doc of [phobos, malapert, kirkwood, mercury]) {
      const bp = extractStationBlueprint(doc as unknown as JsonValue);
      expect(bp).not.toBeNull();
      expect(bp!.category).toBe("relay_compound");
      expect(bp!.siteKind).toBe("relay_compound");
      const errors = validateStationBlueprint(bp!).filter((i) => i.severity === "error");
      expect(errors).toEqual([]);
    }

    const phobosBp = extractStationBlueprint(phobos as unknown as JsonValue)!;
    expect(phobosBp.crossPackExits).toHaveLength(1);
    expect(phobosBp.crossPackExits[0]!.id).toBe("exit.yard");
    expect(isCrossPackRoomRef(phobosBp.crossPackExits[0]!.from, phobosBp.packId)).toBe(true);
    expect(isCrossPackRoomRef("room.counter", phobosBp.packId)).toBe(false);
  });

  it("renders Relay Compound category badge and cross-pack portal pill in StationLayoutStudio", () => {
    const phobos = loadShippedJson("atlas/neighborhood.phobos_exchange.json");
    const { getByTestId } = render(StationLayoutStudio, {
      props: {
        documentJson: phobos as unknown as JsonValue,
        catalog: emptyCatalog(),
        onChange: () => {},
      },
    });
    expect(getByTestId("station-category-badge").textContent?.trim()).toBe("Relay Compound");
    expect(getByTestId("station-cross-pack-links").textContent?.trim()).toContain(
      "Cross-Pack Portals: 1",
    );
  });

  it("audits all 8 relay-covered neighborhoods in luna_ceres.json at 100% coverage when relay compounds are in catalog", () => {
    const relayDoc = loadShippedJson("relays/luna_ceres.json");
    const networkDef = (
      (relayDoc.entries as Record<string, Record<string, unknown>>).network as Record<
        string,
        unknown
      >
    ).def as Record<string, unknown>;

    const allEight = [
      "atlas/neighborhood.ceres_freeport.json",
      "atlas/neighborhood.aitken_highport.json",
      "atlas/neighborhood.stickney_yards.json",
      "atlas/neighborhood.voltaire_anchorage.json",
      "atlas/neighborhood.malapert_exchange.json",
      "atlas/neighborhood.phobos_exchange.json",
      "atlas/neighborhood.kirkwood_depot.json",
      "atlas/neighborhood.mercury_relay.json",
    ].map((p) => toStationCatalogEntry(loadShippedJson(p)));

    const report = auditRelayCoverage(networkDef, allEight);
    expect(report.auditedStationCount).toBe(8);
    expect(report.orphanRefCount).toBe(0);
    expect(report.uncoveredRoomCount).toBe(0);
    expect(report.errorCount).toBe(0);
    expect(report.coverageScore).toBe(100);
  });

  it("reports hub, relay compound, and surface site counts in Executive Health Dashboard", () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      stations: [
        toStationCatalogEntry(loadShippedJson("atlas/neighborhood.ceres_freeport.json")),
        toStationCatalogEntry(loadShippedJson("atlas/neighborhood.malapert_exchange.json")),
        toStationCatalogEntry(loadShippedJson("atlas/neighborhood.freeport_commons.json")),
      ],
    };
    const dash = buildStudioExecutiveDashboard(cat, []);
    expect(dash.totalStations).toBe(3);
    expect(dash.stationHubCount).toBe(1);
    expect(dash.relayCompoundCount).toBe(1);
    expect(dash.surfaceSiteCount).toBe(1);
    const stPillar = dash.pillars.find((p) => p.id === "stations");
    expect(stPillar?.headlineMetric).toContain("1 hubs");
    expect(stPillar?.headlineMetric).toContain("1 relays");
    expect(stPillar?.headlineMetric).toContain("1 sites");
  });
});
