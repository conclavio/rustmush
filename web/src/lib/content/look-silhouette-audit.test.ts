import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  auditLookSilhouette,
  autoCenterLookFrames,
} from "./look-silhouette-audit";

describe("auditLookSilhouette & autoCenterLookFrames", () => {
  it("detects off-center paper-doll, off-center sprite, low team livery share, and low contrast, then auto-centers frames", () => {
    const lookDoc: JsonValue = {
      id: "test_tank",
      label: "Test Tank",
      short: "TNK",
      size_cm: [500, 300],
      units: ["tacsim.unit.line_tank"],
      doll: {
        view: "top",
        legend: { F: ["hull", "front"] },
        rows: [
          "FF........",
          "FF........",
          "..........",
          "..........",
          "..........",
          "..........",
        ],
      },
      sprites: {
        size: [8, 8],
        anchor: [4, 7],
        palette: { s: "steel", d: "steel-dark" },
        facings: {
          front: {
            still: [
              "ss......",
              "sd......",
              "........",
              "........",
              "........",
              "........",
              "........",
              "........",
            ],
            moving: [],
          },
          rear: {
            still: [
              "........",
              "........",
              "........",
              "........",
              "........",
              "........",
              "........",
              "........",
            ],
            moving: [],
          },
          right: {
            still: [
              "..ss....",
              "..sd....",
              "........",
              "........",
              "........",
              "........",
              "........",
              "........",
            ],
            moving: [],
          },
        },
      },
    };

    const rep = auditLookSilhouette(lookDoc);
    expect(rep.hasDoll).toBe(true);
    expect(rep.hasSprites).toBe(true);
    expect(rep.teamPixelSharePct).toBe(0);
    expect(rep.findings.some((f) => f.code === "OFF_CENTER_DOLL")).toBe(true);
    expect(rep.findings.some((f) => f.code === "OFF_CENTER_SPRITE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "EMPTY_SPRITE_FRAME")).toBe(true);
    expect(rep.findings.some((f) => f.code === "LOW_TEAM_LIVERY_SHARE")).toBe(true);

    const { doc: centered, fixedCount } = autoCenterLookFrames(lookDoc);
    expect(fixedCount).toBeGreaterThanOrEqual(2);
    const after = auditLookSilhouette(centered);
    expect(after.dollOffsetX).toBe(0);
    expect(after.dollOffsetY).toBe(0);
    expect(after.findings.some((f) => f.code === "OFF_CENTER_DOLL")).toBe(false);
    expect(after.findings.some((f) => f.code === "OFF_CENTER_SPRITE")).toBe(false);
  });
});
