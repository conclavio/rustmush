import { describe, expect, it } from "vitest";
import {
  autoArrangeStationDeck,
  renderDeckBlueprintSvg,
  stampStationWingTemplate,
} from "./station-autolayout";
import { extractStationBlueprint } from "./station-layout-editor";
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

    const arranged = autoArrangeStationDeck(overlappingDoc, 0, 5, 5);
    expect(arranged.movedCount).toBeGreaterThan(0);
    const afterBp = extractStationBlueprint(arranged.doc)!;
    expect(analyzeStationWalkability(afterBp).overlappingPairs.length).toBe(0);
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
    expect(stamped.createdExitCount).toBe(6);
    expect(stamped.createdManifoldId).toBeTruthy();

    const bp = extractStationBlueprint(stamped.doc)!;
    const walk = analyzeStationWalkability(bp, "room.entry");
    expect(walk.reachableCount).toBe(4);
    expect(walk.overlappingPairs.length).toBe(0);

    const svg = renderDeckBlueprintSvg(bp, 0);
    expect(svg).toContain("<svg");
    expect(svg).toContain("Exchange Floor");
    expect(svg).toContain("</svg>");
  });
});
