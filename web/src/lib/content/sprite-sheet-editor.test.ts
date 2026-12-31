import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  addMovingFrame,
  applySpriteMaterialLivery,
  applySpriteSheetToDoc,
  auditSpriteMuzzlesAgainstUnits,
  buildStarterSpriteSheet,
  copyStillToMovingFrame,
  flipSpriteFrameHorizontal,
  floodFillSpriteFrame,
  paintSpritePixel,
  parseSpriteSheet,
  removeMovingFrame,
  repairSpriteSheet,
  resizeSpriteSheet,
  resolveMaterialColor,
  resolvePlaybackFrame,
  setSpriteAnchor,
  setSpriteMuzzle,
  shiftSpriteFrame,
  SPRITE_LIVERY_SCHEMES,
  type SpriteSheetModel,
  syncSpriteMuzzlesToUnits,
  upgradeToEightFacings,
  validateSpriteSheet,
} from "./sprite-sheet-editor";

describe("sprite-sheet-editor", () => {
  it("builds valid starter sheets for vehicle, walker, and drone and round-trips through look JSON", () => {
    for (const kind of ["vehicle", "walker", "drone"] as const) {
      const sheet = buildStarterSpriteSheet(kind, "autocannon");
      expect(validateSpriteSheet(sheet)).toEqual([]);

      // B-148: anchor stands on an opaque pixel at (ax, ay) or (ax, ay - 1) on every still and wreck
      const [ax, ay] = sheet.anchor;
      for (const [facing, f] of Object.entries(sheet.facings)) {
        const covered = f!.still[ay]![ax] !== "." || (ay > 0 && f!.still[ay - 1]![ax] !== ".");
        expect(covered, `${kind}/${facing} still anchor (${ax},${ay})`).toBe(true);
      }
      for (let wi = 0; wi < sheet.wreck.length; wi++) {
        const w = sheet.wreck[wi]!;
        const covered = w[ay]![ax] !== "." || (ay > 0 && w[ay - 1]![ax] !== ".");
        expect(covered, `${kind}/wreck[${wi}] anchor (${ax},${ay})`).toBe(true);
      }

      const doc = applySpriteSheetToDoc(
        { units: ["u.test"], label: "Test", short: "T", size_cm: [400, 200] },
        sheet,
      );
      const parsed = parseSpriteSheet(doc);
      expect(parsed).not.toBeNull();
      expect(parsed!.width).toBe(16);
      expect(parsed!.height).toBe(14);
      expect(parsed!.facings.right?.muzzles.autocannon).toBeDefined();
      expect(validateSpriteSheet(parsed!)).toEqual([]);
    }

    // B-148: wreck playback indexes sheet.wreck by cardinal facing (0=front, 1=rear, 2=right, 3=left), ignoring animation step
    const multiWreck = buildStarterSpriteSheet("vehicle", "cannon");
    multiWreck.wreck = [
      Array.from({ length: 14 }, () => "k".repeat(16)),
      Array.from({ length: 14 }, () => "t".repeat(16)),
      Array.from({ length: 14 }, () => "s".repeat(16)),
      Array.from({ length: 14 }, () => "g".repeat(16)),
    ];
    expect(resolvePlaybackFrame(multiWreck, "front", "wreck", 7)?.rows[0]![0]).toBe("k");
    expect(resolvePlaybackFrame(multiWreck, "rear", "wreck", 0)?.rows[0]![0]).toBe("t");
    expect(resolvePlaybackFrame(multiWreck, "front_right", "wreck", 9)?.rows[0]![0]).toBe("s");
    expect(resolvePlaybackFrame(multiWreck, "left", "wreck", 0)?.rows[0]![0]).toBe("g");
  });

  it("paints pixels with mirror symmetry, moves anchor/muzzle, manages moving frames, and upgrades to 8 facings", () => {
    let sheet = buildStarterSpriteSheet("vehicle", "cannon");
    sheet = paintSpritePixel(sheet, { kind: "still", facing: "front" }, 2, 1, "g", true);
    expect(sheet.facings.front!.still[1]![2]).toBe("g");
    expect(sheet.facings.front!.still[1]![13]).toBe("g");

    sheet = setSpriteAnchor(sheet, 9, 12);
    expect(sheet.anchor).toEqual([9, 12]);

    sheet = setSpriteMuzzle(sheet, "right", "coax", 14, 5);
    expect(sheet.facings.right!.muzzles.coax).toEqual([14, 5]);

    sheet = addMovingFrame(sheet, "front");
    expect(sheet.facings.front!.moving.length).toBe(3);
    sheet = removeMovingFrame(sheet, "front", 2);
    expect(sheet.facings.front!.moving.length).toBe(2);
    // Cannot drop below minimum 2 moving frames
    sheet = removeMovingFrame(sheet, "front", 0);
    expect(sheet.facings.front!.moving.length).toBe(2);

    // Mirror-left playback fallback before explicit left exists
    const leftFallback = resolvePlaybackFrame(sheet, "left", "still", 0);
    expect(leftFallback?.mirrored).toBe(true);

    // Upgrade to full 8-way D-22-9 facings
    sheet = upgradeToEightFacings(sheet);
    expect(Object.keys(sheet.facings).length).toBe(8);
    expect(validateSpriteSheet(sheet)).toEqual([]);

    // Resize clamps anchor & muzzle cleanly
    const resized = resizeSpriteSheet(sheet, 10, 10);
    expect(resized.anchor[0]).toBeLessThan(10);
    expect(resized.anchor[1]).toBeLessThan(10);
    expect(validateSpriteSheet(resized)).toEqual([]);
    expect(resolveMaterialColor("team", "crimson")).toBe("#e11d48");
  });

  it("catches invalid partial diagonal facings, out-of-bounds anchor, and unknown palette glyphs", () => {
    const sheet = buildStarterSpriteSheet("vehicle");
    sheet.facings.front_right = sheet.facings.right;
    sheet.anchor = [99, 99];
    sheet.facings.front!.still[0] = "Z" + sheet.facings.front!.still[0]!.slice(1);
    const issues = validateSpriteSheet(sheet);
    expect(issues.some((i) => i.message.includes("Ground anchor"))).toBe(true);
    expect(issues.some((i) => i.message.includes("Eight-facing sheet is missing"))).toBe(true);
    expect(issues.some((i) => i.message.includes("not in palette"))).toBe(true);
  });

  it("supports flood fill, frame shift/flip, copy-still, one-click auto-repair, and unit weapon muzzle sync", () => {
    let sheet = buildStarterSpriteSheet("vehicle", "cannon");
    const target = { kind: "still" as const, facing: "front" as const };

    // Flood fill top-left empty corner with lamp 'g' and verify mirrorX fills top-right too
    sheet = floodFillSpriteFrame(sheet, target, 0, 0, "g", true);
    expect(sheet.facings.front!.still[0]![0]).toBe("g");
    expect(sheet.facings.front!.still[0]![15]).toBe("g");

    // Shift right by 1px vacates column 0 with '.'
    const shifted = shiftSpriteFrame(sheet, target, 1, 0);
    expect(shifted.facings.front!.still[0]![0]).toBe(".");
    expect(shifted.facings.front!.still[0]![1]).toBe("g");

    // Flip horizontally reverses asymmetric pixel
    const asym = paintSpritePixel(buildStarterSpriteSheet("vehicle"), target, 1, 0, "g", false);
    const flipped = flipSpriteFrameHorizontal(asym, target);
    expect(flipped.facings.front!.still[0]![14]).toBe("g");

    // Copy still into moving[0]
    const syncedMove = copyStillToMovingFrame(asym, "front", 0);
    expect(syncedMove.facings.front!.moving[0]).toEqual(asym.facings.front!.still);

    // Corrupt a sheet across anchor, palette duplicates, ragged rows, unknown glyphs, partial diagonals, moving count, and wreck
    const broken = buildStarterSpriteSheet("vehicle", "cannon");
    broken.anchor = [99, 99];
    broken.palette.push({ glyph: "t", material: "team" });
    broken.facings.front_right = broken.facings.right;
    broken.facings.front!.still[0] = "Z" + broken.facings.front!.still[0]!.slice(1, 10);
    broken.facings.front!.moving = [broken.facings.front!.still];
    broken.wreck = [];
    expect(validateSpriteSheet(broken).length).toBeGreaterThanOrEqual(5);

    const { sheet: repaired, fixedCount } = repairSpriteSheet(broken);
    expect(fixedCount).toBeGreaterThanOrEqual(5);
    expect(validateSpriteSheet(repaired)).toEqual([]);
    expect(Object.keys(repaired.facings).length).toBe(8);

    // Audit & sync muzzles against bound unit weapon slots
    const muzzleBefore = auditSpriteMuzzlesAgainstUnits(repaired, ["cannon_105", "coax_mg"]);
    expect(muzzleBefore.score).toBeLessThan(100);
    expect(muzzleBefore.findings.some((f) => f.code === "UNKNOWN_MUZZLE_WEAPON")).toBe(true);
    expect(muzzleBefore.findings.some((f) => f.code === "MISSING_PRIMARY_MUZZLE")).toBe(true);

    const { sheet: syncedMuzzles, fixedCount: muzzleFixes } = syncSpriteMuzzlesToUnits(repaired, [
      "cannon_105",
      "coax_mg",
    ]);
    expect(muzzleFixes).toBeGreaterThanOrEqual(3);
    const muzzleAfter = auditSpriteMuzzlesAgainstUnits(syncedMuzzles, ["cannon_105", "coax_mg"]);
    expect(muzzleAfter.score).toBe(100);
    expect(muzzleAfter.findings).toEqual([]);
    expect(syncedMuzzles.facings.front!.muzzles.cannon_105).toEqual([8, 3]);
  });

  it("handles negative playback steps safely, pads ragged rows on paint, and strips blank muzzle keys on repair", () => {
    const sheet = buildStarterSpriteSheet("vehicle", "cannon");
    const negMove = resolvePlaybackFrame(sheet, "front", "moving", -1);
    expect(negMove?.rows).toHaveLength(14);
    const negWreck = resolvePlaybackFrame(sheet, "front", "wreck", -3);
    expect(negWreck?.rows).toHaveLength(14);

    // Painting beyond a ragged short row pads instead of leaving sparse slots
    sheet.facings.front!.still[0] = "kk";
    const painted = paintSpritePixel(sheet, { kind: "still", facing: "front" }, 14, 0, "g", false);
    expect(painted.facings.front!.still[0]).toHaveLength(16);
    expect(painted.facings.front!.still[0]![14]).toBe("g");

    // Repair strips blank muzzle keys and trims padded keys
    painted.facings.front!.muzzles["   "] = [4, 4];
    painted.facings.front!.muzzles[" coax "] = [99, 99];
    const { sheet: repaired, fixedCount } = repairSpriteSheet(painted);
    expect(fixedCount).toBeGreaterThanOrEqual(2);
    expect("   " in repaired.facings.front!.muzzles).toBe(false);
    expect(repaired.facings.front!.muzzles.coax).toEqual([15, 13]);
    expect(validateSpriteSheet(repaired)).toEqual([]);

    // No-op repair & muzzle sync preserve sheet reference, out-of-range removeMovingFrame is safe, NaN step wraps to 0
    const noopRepair = repairSpriteSheet(repaired);
    expect(noopRepair.fixedCount).toBe(0);
    expect(noopRepair.sheet).toBe(repaired);

    const added = addMovingFrame(repaired, "front");
    expect(removeMovingFrame(added, "front", -1)).toBe(added);
    expect(removeMovingFrame(added, "front", 99)).toBe(added);
    expect(resolvePlaybackFrame(repaired, "front", "moving", Number.NaN)?.rows).toHaveLength(14);

    // Painting a frame with fewer rows than sheet.height pads rows cleanly without undefined holes
    repaired.facings.front!.still = ["kk"];
    const paddedPaint = paintSpritePixel(repaired, { kind: "still", facing: "front" }, 5, 10, "g", false);
    expect(paddedPaint.facings.front!.still).toHaveLength(14);
    expect(paddedPaint.facings.front!.still[10]![5]).toBe("g");
  });

  it("B-408: a repair keeps the pixels and the entry of a glyph whose material it does not know", () => {
    const doc = applySpriteSheetToDoc(null, buildStarterSpriteSheet("vehicle", "cannon")) as {
      sprites: { palette: Record<string, string>; anchor: number[] };
    };
    doc.sprites.palette.t = "chrome";
    const sheet = parseSpriteSheet(doc as unknown as JsonValue)!;
    const issues = validateSpriteSheet(sheet);
    expect(issues).toHaveLength(1);
    expect(issues[0]!.message).toContain('"t" has the unknown material "chrome"');
    expect(repairSpriteSheet(sheet).fixedCount).toBe(0);

    doc.sprites.anchor = [99, 99];
    const { sheet: repaired, fixedCount } = repairSpriteSheet(parseSpriteSheet(doc as unknown as JsonValue)!);
    expect(fixedCount).toBe(1);
    expect(applySpriteSheetToDoc(null, repaired)).toEqual({ sprites: { ...doc.sprites, anchor: [15, 13] } });
  });

  it("B-408: a livery changes nothing on a second press, and leaves an author's own materials to Standard Hull", () => {
    const stock = buildStarterSpriteSheet("vehicle", "cannon");
    for (const own of [{}, { t: "team-dark", m: "steel-dark", x: "steel-dark", y: "rubber", z: "team" }]) {
      const palette = [...stock.palette.filter((e) => !(e.glyph in own)), ...Object.entries(own).map(([glyph, material]) => ({ glyph, material }))];
      for (const { id } of SPRITE_LIVERY_SCHEMES) {
        const once = applySpriteMaterialLivery({ ...stock, palette } as SpriteSheetModel, id);
        expect(applySpriteMaterialLivery(once.sheet, id).changedEntries, id).toBe(0);
      }
    }
    // Back to the stock materials from any livery, and from one livery to another as from the stock.
    const hiVis = applySpriteMaterialLivery(stock, "high_vis_industrial").sheet;
    expect(applySpriteMaterialLivery(hiVis, "standard_hull").sheet.palette).toEqual(stock.palette);
    expect(applySpriteMaterialLivery(hiVis, "faction_parade").sheet.palette)
      .toEqual(applySpriteMaterialLivery(stock, "faction_parade").sheet.palette);

    const tracks = { ...stock, palette: [{ glyph: "t", material: "rubber" }, { glyph: "s", material: "lamp" }] } as SpriteSheetModel;
    expect(applySpriteMaterialLivery(tracks, "standard_hull").changedEntries).toBe(0);
  });
});
