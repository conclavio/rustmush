import { describe, expect, it } from "vitest";
import {
  autoArrangeStationDeck,
  renderDeckBlueprintSvg,
  stampStationWingTemplate,
  type StationWingKind,
} from "./station-autolayout";
import { auditStationDetails } from "./station-detail-audit";
import { extractStationBlueprint, rectsShareEdge, validateStationBlueprint } from "./station-layout-editor";
import { lintStationProse } from "./station-prose-linter";
import { analyzeStationWalkability } from "./station-walkability";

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
    const baseDoc = {
      manifest: { id: "neighborhood.test", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": {
          kind: "structure",
          def: { name: "Test Station", floors: [{ index: 0, name: "Main", z_offset_m: 0 }] },
        },
        "room.entry": {
          kind: "room",
          def: {
            name: "Entry Hub",
            kind: "indoor",
            short_desc: "Hub",
            desc: "Central station hub.",
            surface: { floor: ["struct.main", 0] },
            footprint: { rect: [[0, 0], [20, 15]] },
          },
        },
      },
    };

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
    const baseDoc = {
      manifest: { id: "neighborhood.test", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": {
          kind: "structure",
          def: { name: "Test Station", floors: [{ index: 0, name: "Main", z_offset_m: 0 }] },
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
            details: {
              plates: "Worn traction plates bolted to the frame.",
              panels: "Stenciled aluminum inspection hatches.",
            },
          },
        },
      },
    };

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
});
