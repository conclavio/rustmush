import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  auditStationFloorplanGeometry,
  autoArrangeStationDeck,
  autoPackAndRepairStationGeometry,
  renderDeckBlueprintSvg,
  stampStationWingTemplate,
  type StationWingKind,
} from "./station-autolayout";
import { auditStationDetails } from "./station-detail-audit";
import { extractStationBlueprint, rectsShareEdge, validateStationBlueprint } from "./station-layout-editor";
import { lintStationProse } from "./station-prose-linter";
import { analyzeStationWalkability } from "./station-walkability";

/** One room on one deck of a 200 by 100 m hull that the atlas accepts. */
function hullDoc(details: Record<string, string>): JsonValue {
  const footprint = [[0, 0], [200, 0], [200, 100], [0, 100]];
  return {
    manifest: {
      id: "neighborhood.test",
      version: 1,
      kind: "neighborhood",
      requires: [{ id: "region.test", version: 1 }],
    },
    entries: {
      neighborhood: {
        kind: "neighborhood",
        def: {
          name: "Test Station",
          region: "region.test",
          locality: "locality.test",
          setting: "station",
          footprint,
          room_budget: { target: 4, maximum: 8 },
        },
      },
      "site.main": { kind: "site", def: { name: "Test Station", site_kind: "site.transit", footprint } },
      "struct.main": {
        kind: "structure",
        def: { site: "site.main", footprint, floors: [{ index: 0, name: "Main", z_offset_m: 0 }] },
      },
      "room.entry": {
        kind: "room",
        def: {
          name: "Entry Hub",
          kind: "indoor",
          short_desc: "Central docking concourse.",
          desc: "Bolted alloy deck plates meet clean bulkhead panels.",
          surface: { floor: ["struct.main", 0] },
          footprint: { rect: [[0, 0], [20, 15]] },
          details,
        },
      },
      "exit.limbo": { kind: "exit", def: { from: "limbo", to: "room.entry", names: ["in", "out"] } },
    },
  };
}

describe("station-autolayout, wing templates, and SVG blueprint export", () => {
  it("eliminates overlapping rooms on a deck while preserving room dimensions", () => {
    const overlappingDoc = {
      manifest: { id: "neighborhood.test", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": {
          kind: "structure",
          def: { name: "Test Station", floors: [{ index: 0, name: "Main", z_offset_m: 0 }] },
        },
        "room.a": {
          kind: "room",
          def: {
            name: "Room A",
            kind: "indoor",
            short_desc: "A",
            desc: "Alpha steel chamber.",
            surface: { floor: ["struct.main", 0] },
            footprint: { rect: [[0, 0], [20, 15]] },
          },
        },
        "room.b": {
          kind: "room",
          def: {
            name: "Room B",
            kind: "indoor",
            short_desc: "B",
            desc: "Beta steel chamber.",
            surface: { floor: ["struct.main", 0] },
            footprint: { rect: [[5, 5], [25, 20]] },
          },
        },
      },
    };

    const beforeBp = extractStationBlueprint(overlappingDoc)!;
    expect(analyzeStationWalkability(beforeBp).overlappingPairs.length).toBe(1);

    const arranged = autoArrangeStationDeck(overlappingDoc, 0);
    expect(arranged.movedCount).toBeGreaterThan(0);
    const afterBp = extractStationBlueprint(arranged.doc)!;
    expect(analyzeStationWalkability(afterBp).overlappingPairs.length).toBe(0);
    // B-75: default gapM=0 lays rooms edge-to-edge so shared-edge doors remain valid
    expect(rectsShareEdge(afterBp.rooms[0]!.rect, afterBp.rooms[1]!.rect)).toBe(true);
  });

  it("stamps connected market wing with manifold and exports valid standalone SVG floorplan", () => {
    const baseDoc = hullDoc({});

    const stamped = stampStationWingTemplate(baseDoc, 0, "market_wing", "room.entry");
    expect(stamped.createdRoomIds.length).toBe(3);
    expect(stamped.createdExitCount).toBe(3);
    expect(stamped.createdManifoldId).toBeTruthy();

    const bp = extractStationBlueprint(stamped.doc)!;
    expect(validateStationBlueprint(bp)).toEqual([]);
    const walk = analyzeStationWalkability(bp, "room.entry");
    expect(walk.reachableCount).toBe(4);
    expect(walk.overlappingPairs.length).toBe(0);

    const svg = renderDeckBlueprintSvg(bp, 0);
    expect(svg).toContain("<svg");
    expect(svg).toContain("Exchange Floor");
    expect(svg).toContain("</svg>");
  });

  it("stamps all 4 wing templates including hab_quarters with audit-clean examine details and prose", () => {
    const baseDoc = hullDoc({
      plates: "Worn traction plates bolted to the frame.",
      panels: "Stenciled aluminum inspection hatches.",
    });

    for (const kind of ["market_wing", "dock_airlock", "repair_bay", "hab_quarters"] as StationWingKind[]) {
      const stamped = stampStationWingTemplate(baseDoc, 0, kind, "room.entry");
      expect(stamped.createdRoomIds.length).toBe(3);
      expect(stamped.createdExitCount).toBe(3);

      const bp = extractStationBlueprint(stamped.doc)!;
      expect(validateStationBlueprint(bp)).toEqual([]);
      const details = auditStationDetails(bp);
      expect(details.emptyRoomCount).toBe(0);
      expect(details.coveragePct).toBe(100);
      expect(lintStationProse(bp).findings).toEqual([]);

      if (kind === "hab_quarters") {
        expect(bp.rooms.some((r) => r.name === "Crew Cabins")).toBe(true);
        expect(bp.rooms.some((r) => r.name === "Galley Mess")).toBe(true);
      }
      if (kind === "dock_airlock") {
        const gantry = bp.rooms.find((r) => r.name === "Berth Gantry");
        expect(gantry?.markers).toContain("port.dock");
        const office = bp.rooms.find((r) => r.name === "Dockmaster Office");
        expect(office?.access).toBe("restricted");
      }
    }
  });

  it("renders SVG exit lines and sorts hub connectivity correctly for pack-prefixed exit room refs", () => {
    const qualifiedDoc = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": { kind: "structure", def: { name: "Ceres", floors: [{ index: 0, name: "Main", z_offset_m: 0 }] } },
        "room.a": { kind: "room", def: { name: "Alpha", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[0, 0], [20, 15]] } } },
        "room.b": { kind: "room", def: { name: "Beta", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[25, 0], [45, 15]] } } },
        "exit.ab": {
          kind: "exit",
          def: {
            from: "neighborhood.ceres_freeport.room.a",
            to: "neighborhood.ceres_freeport.room.b",
            names: ["East;e", "West;w"],
          },
        },
      },
    };
    const svg = renderDeckBlueprintSvg(extractStationBlueprint(qualifiedDoc)!, 0);
    expect(svg).toContain("<line ");
  });

  it("audits all 17 shipped station neighborhoods at Grade A 100% and repairs multi-deck geometry idempotently", () => {
    const atlasDir = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", "atlas");
    const files = fs
      .readdirSync(atlasDir)
      .filter((f) => f.startsWith("neighborhood.") && f.endsWith(".json"))
      .sort();
    expect(files.length).toBeGreaterThanOrEqual(15);
    for (const f of files) {
      const doc = JSON.parse(fs.readFileSync(path.join(atlasDir, f), "utf8"));
      const rep = auditStationFloorplanGeometry(doc);
      expect(rep.ready, `${f}: ${rep.summary}`).toBe(true);
      expect(rep.grade, `${f}: ${rep.summary}`).toBe("A");
      expect(rep.geometryScore, `${f}: ${rep.summary}`).toBe(100);
    }

    const brokenDoc = {
      manifest: { id: "neighborhood.test_geo_unit", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": {
          kind: "structure",
          def: {
            name: "Multi-Deck Test",
            floors: [
              { index: 0, name: "Dock", z_offset_m: 0 },
              { index: 1, name: "Ops", z_offset_m: 4.5 },
              { index: 2, name: "Spire", z_offset_m: 9.0 },
            ],
          },
        },
        "room.dock": {
          kind: "room",
          def: { name: "Dock", markers: ["port.dock"], surface: { floor: ["struct.main", 0] }, footprint: { rect: [[0, 0], [20, 15]] } },
        },
        "room.overlap": {
          kind: "room",
          def: { name: "Overlap", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[10, 5], [30, 20]] } },
        },
        "room.tiny": {
          kind: "room",
          def: { name: "Tiny", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[40.4, 0.3], [43.4, 3.3]] } },
        },
        "room.ops": {
          kind: "room",
          def: { name: "Ops", surface: { floor: ["struct.main", 1] }, footprint: { rect: [[90, 60], [110, 75]] } },
        },
        "room.spire": {
          kind: "room",
          def: { name: "Spire", surface: { floor: ["struct.main", 2] }, footprint: { rect: [[50, 50], [70, 65]] } },
        },
        "exit.dock_ops": {
          kind: "exit",
          def: { from: "room.dock", to: "room.ops", names: ["Up;u", "Down;d"], portal: { mode: "lift" } },
        },
      },
    };
    const before = auditStationFloorplanGeometry(brokenDoc);
    expect(before.ready).toBe(false);
    expect(before.overlapPairCount).toBe(1);
    expect(before.degenerateRoomCount).toBe(1);
    expect(before.offGridRoomCount).toBe(1);
    expect(before.disconnectedDeckCount).toBe(1);
    expect(before.misalignedShaftCount).toBe(1);

    const repair1 = autoPackAndRepairStationGeometry(brokenDoc);
    expect(repair1.changed).toBe(true);
    expect(repair1.afterReport.ready).toBe(true);
    expect(repair1.afterReport.grade).toBe("A");
    expect(repair1.afterReport.geometryScore).toBe(100);
    expect(repair1.afterReport.overlapPairCount).toBe(0);
    expect(repair1.afterReport.disconnectedDeckCount).toBe(0);
    expect(repair1.afterReport.misalignedShaftCount).toBe(0);

    // B-016: the exit that joins an isolated deck has a portal mode that the server knows.
    const { entries } = repair1.doc as {
      entries: Record<string, { kind: string; def: { portal?: { mode?: string } } }>;
    };
    const added = Object.keys(entries).filter(
      (id) => entries[id]!.kind === "exit" && !(id in brokenDoc.entries),
    );
    expect(added.map((id) => entries[id]!.def.portal?.mode)).toEqual(["ladder"]);

    const repair2 = autoPackAndRepairStationGeometry(repair1.doc);
    expect(repair2.changed).toBe(false);
    expect(repair2.fixesApplied).toBe(0);
  });
});
