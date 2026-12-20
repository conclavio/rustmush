import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeLookVisualReadiness,
  auditLookSilhouette,
  autoCenterLookFrames,
  healLookVisualQuality,
  syncLookSizeToModel,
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

  it("enforces canonical Rust 2% height / 0.5x-2x width bounds, snaps model size, and shifts muzzles on auto-center", () => {
    const models = [
      { id: "mc.lt.fox_biped", size_cm: [963, 1100] as [number, number], asset_pack: "Mechs", bytes: 1000, has_sheet: true },
    ];
    // Shipped biped [520, 1100] vs fox_biped [963, 1100]: 1.85x width is valid in Rust check_look!
    const shippedBiped: JsonValue = {
      id: "biped",
      label: "Biped",
      short: "BP",
      model: "mc.lt.fox_biped",
      size_cm: [520, 1100],
      units: ["tacsim.unit.biped_mk1"],
    };
    expect(auditLookSilhouette(shippedBiped, models).findings).toEqual([]);

    // 5% height mismatch must be a hard error, repaired in 1 click by syncLookSizeToModel
    const tallMismatch: JsonValue = {
      ...shippedBiped,
      size_cm: [520, 1160],
    };
    const badRep = auditLookSilhouette(tallMismatch, models);
    expect(badRep.findings.some((f) => f.code === "MODEL_SIZE_MISMATCH" && f.severity === "error")).toBe(true);
    const snapped = syncLookSizeToModel(tallMismatch, models);
    expect(snapped.changed).toBe(true);
    expect(auditLookSilhouette(snapped.doc, models).findings).toEqual([]);

    // Auto-centering an off-center sprite shifts horizontally ONLY (dy = 0 so units never float)
    // and shifts muzzle X and ground anchor X by the exact same dx (B-129)
    const spriteDoc: JsonValue = {
      id: "muzzle_test",
      label: "Muzzle Test",
      short: "MT",
      size_cm: [400, 200],
      units: ["tacsim.unit.line_tank"],
      sprites: {
        size: [8, 8],
        anchor: [1, 7],
        palette: { t: "team", k: "black" },
        facings: {
          front: {
            still: [
              "tk......",
              "kt......",
              "........",
              "........",
              "........",
              "........",
              "........",
              "........",
            ],
            moving: [],
            muzzles: { cannon: [1, 0] },
          },
        },
      },
    };
    const { doc: centered } = autoCenterLookFrames(spriteDoc);
    const centeredSprites = (centered as {
      sprites: {
        anchor: [number, number];
        facings: { front: { still: string[]; muzzles: { cannon: [number, number] } } };
      };
    }).sprites;
    // Bbox x [0..1] shifted by (+3, 0) to center x [3..4] -> muzzle [1,0] becomes [4,0], anchor [1,7] becomes [4,7]
    expect(centeredSprites.facings.front.muzzles.cannon).toEqual([4, 0]);
    expect(centeredSprites.anchor).toEqual([4, 7]);
    expect(centeredSprites.facings.front.still[0]).toBe("...tk...");
    expect(centeredSprites.facings.front.still[1]).toBe("...kt...");
  });

  it("flags sprite still glyphs absent from sprites.palette as UNKNOWN_PALETTE_GLYPH error", () => {
    const badGlyphDoc: JsonValue = {
      id: "glyph_test",
      label: "Glyph Test",
      short: "GT",
      size_cm: [400, 200],
      sprites: {
        size: [4, 4],
        anchor: [2, 3],
        palette: { t: "team" },
        facings: {
          front: {
            still: [".tZ.", ".tt.", ".tQ.", "...."],
            moving: [],
          },
        },
      },
    };
    const rep = auditLookSilhouette(badGlyphDoc);
    const finding = rep.findings.find((f) => f.code === "UNKNOWN_PALETTE_GLYPH");
    expect(finding?.severity).toBe("error");
    expect(finding?.message).toContain("Q, Z");
  });

  it("trims padded model ids and preserves input doc reference on no-op auto-center", () => {
    const models = [
      { id: "mc.lt.fox_biped", size_cm: [963, 1100] as [number, number], asset_pack: "Mechs", bytes: 1000, has_sheet: true },
    ];
    const centeredDoc: JsonValue = {
      id: "centered_biped",
      label: "Centered Biped",
      short: "CB",
      model: "  mc.lt.fox_biped  ",
      size_cm: [520, 1100],
      doll: {
        view: "top",
        legend: { H: { section: "hull" } },
        rows: ["....", ".HH.", ".HH.", "...."],
      },
    };
    expect(auditLookSilhouette(centeredDoc, models).findings).toEqual([]);
    const noop = autoCenterLookFrames(centeredDoc);
    expect(noop.fixedCount).toBe(0);
    expect(noop.doc).toBe(centeredDoc);
  });

  it("analyzes look visual readiness and heals doll, stale model, unknown glyphs, empty/missing facings, centering, team livery, and contrast idempotently", () => {
    const models = [
      { id: "mc.lt.fox_biped", size_cm: [963, 1100] as [number, number], asset_pack: "Mechs", bytes: 1000, has_sheet: true },
    ];
    const broken: JsonValue = {
      id: "broken_skiff",
      label: "Broken Skiff",
      short: "BRK",
      model: "mc.missing.ghost",
      size_cm: [500, 300],
      units: ["tacsim.unit.line_tank"],
      doll: {
        view: "top",
        legend: {
          L: { section: "hull", facet: "left" },
          R: { section: "hull", facet: "right" },
        },
        rows: ["LLL.......", "LLLLLL....", "LLLLLL....", "LLL......."],
      },
      sprites: {
        size: [8, 6],
        anchor: [1, 5],
        palette: { s: "steel-dark", u: "rubber-light" },
        facings: {
          front: {
            still: ["........", "suQ.....", "ssu.....", "suu.....", "........", "........"],
            moving: [],
            muzzles: { cannon: [2, 1] },
          },
          rear: {
            still: ["........", "........", "........", "........", "........", "........"],
            moving: [],
          },
        },
      },
    };
    const before = analyzeLookVisualReadiness(broken, models);
    expect(before.grade).toBe("F");
    expect(before.readyForRelease).toBe(false);
    expect(before.missingRequiredFacings).toEqual(["right"]);
    expect(before.unknownPaletteGlyphs).toEqual(["Q"]);
    expect(before.autoFixableCount).toBe(9);

    const healed = healLookVisualQuality(broken, models);
    expect(healed.changed).toBe(true);
    expect(healed.modelRepaired).toBe(true);
    expect(healed.dollCentered).toBe(true);
    expect(healed.dollMirrored).toBe(true);
    expect(healed.unknownGlyphsRegistered).toBe(1);
    expect(healed.emptyFacingsRepaired).toBe(1);
    expect(healed.missingFacingsSeeded).toBe(1);
    expect(healed.spriteFramesCentered).toBe(3);
    expect(healed.teamLiveryBoosted).toBe(true);

    const after = analyzeLookVisualReadiness(healed.doc, models);
    expect(after.readinessScore).toBe(100);
    expect(after.grade).toBe("A");
    expect(after.readyForRelease).toBe(true);
    expect(after.autoFixableCount).toBe(0);

    const second = healLookVisualQuality(healed.doc, models);
    expect(second.changed).toBe(false);
    expect(second.doc).toBe(healed.doc);
  });
});
