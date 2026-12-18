import { describe, expect, it } from "vitest";
import {
  addMovingFrame,
  applySpriteSheetToDoc,
  buildStarterSpriteSheet,
  paintSpritePixel,
  parseSpriteSheet,
  removeMovingFrame,
  resizeSpriteSheet,
  resolveMaterialColor,
  resolvePlaybackFrame,
  setSpriteAnchor,
  setSpriteMuzzle,
  upgradeToEightFacings,
  validateSpriteSheet,
} from "./sprite-sheet-editor";

describe("sprite-sheet-editor", () => {
  it("builds valid starter sheets for vehicle, walker, and drone and round-trips through look JSON", () => {
    for (const kind of ["vehicle", "walker", "drone"] as const) {
      const sheet = buildStarterSpriteSheet(kind, "autocannon");
      expect(validateSpriteSheet(sheet)).toEqual([]);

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
});
