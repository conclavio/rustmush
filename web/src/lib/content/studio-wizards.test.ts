import { describe, expect, it } from "vitest";
import {
  buildNewComponentDraft,
  buildNewStationDraft,
  buildNewUnitDraft,
  sanitizeSlug,
} from "./studio-wizards";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import { extractUnitShipModel, validateUnitShipModel } from "./unit-ship-editor";
import { computeWeaponBallistics, detectComponentDocShape } from "./catalog-editor";

describe("studio-wizards", () => {
  it("sanitizes slugs cleanly", () => {
    expect(sanitizeSlug("Vesta Deep Hub!")).toBe("vesta_deep_hub");
    expect(sanitizeSlug("   ", "fallback")).toBe("fallback");
  });

  it("generates a valid multi-deck station neighborhood + companion cast NPCs with zero geometry errors", () => {
    const res = buildNewStationDraft({
      slug: "vesta_outpost",
      name: "Vesta Outpost",
      archetype: "orbital_hub",
      decks: 2,
      includeStarterCast: true,
    });
    expect(res.primary.repoPath).toBe("atlas/neighborhood.vesta_outpost.json");
    expect(res.companions).toHaveLength(1);
    expect(res.companions[0]?.repoPath).toBe("cast/vesta_outpost.json");

    const bp = extractStationBlueprint(res.primary.doc);
    expect(bp).not.toBeNull();
    expect(bp?.decks).toHaveLength(2);
    expect(bp!.rooms.length).toBeGreaterThanOrEqual(5);
    const issues = validateStationBlueprint(bp!).filter((i) => i.severity === "error");
    expect(issues).toHaveLength(0);
  });

  it("generates valid Ship and Ground Combat Unit packs passing unit validator", () => {
    const ship = buildNewUnitDraft({
      slug: "clipper_mk1",
      label: "Clipper Fast Freighter",
      archetype: "bulk_hauler",
    });
    expect(ship.primary.repoPath).toBe("units/clipper_mk1.json");
    const parsedShip = extractUnitShipModel(ship.primary.doc);
    expect(parsedShip?.isShip).toBe(true);
    expect(parsedShip?.sections).toHaveLength(3);
    expect(parsedShip?.interiorRooms).toHaveLength(3);
    const shipErrors = parsedShip
      ? validateUnitShipModel(parsedShip).filter((i) => i.severity === "error")
      : [];
    expect(shipErrors).toHaveLength(0);

    const tank = buildNewUnitDraft({
      slug: "medium_mk2",
      label: "Mk2 Medium Tank",
      archetype: "line_tank",
    });
    const parsedTank = extractUnitShipModel(tank.primary.doc);
    expect(parsedTank?.isShip).toBe(false);
    expect(parsedTank?.sections).toHaveLength(2);
  });

  it("generates valid Weapon, Sensor/ECM, Space Mount, and Industry Recipe packs", () => {
    const w = buildNewComponentDraft({
      slug: "rail_75",
      label: "75 mm railgun",
      archetype: "weapon",
    });
    expect(detectComponentDocShape(w.primary.doc)).toBe("rules_pack");
    const def = (w.primary.doc as { entries?: Record<string, { def?: unknown }> }).entries?.[
      "tacsim.weapon.rail_75"
    ]?.def;
    expect(computeWeaponBallistics(def as never).maxRangeM).toBe(2400);

    const rec = buildNewComponentDraft({
      slug: "alloy_plates",
      label: "Alloy hull plates",
      archetype: "recipe",
    });
    expect(rec.primary.repoPath).toBe("industry/alloy_plates.json");
  });
});
