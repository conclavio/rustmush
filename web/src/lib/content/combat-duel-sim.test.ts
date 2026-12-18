import { describe, expect, it } from "vitest";
import {
  simulateSpaceTorpedoScreen,
  simulateUnitDuel,
} from "./combat-duel-sim";
import { buildNewUnitDraft } from "./studio-wizards";
import { extractUnitShipModel } from "./unit-ship-editor";

describe("combat-duel-sim", () => {
  it("simulates weapon hit probability, breach time, TTK, thermal state, and incoming survivability", () => {
    const tankDraft = buildNewUnitDraft({
      slug: "duel_tank",
      label: "Duel Tank",
      archetype: "line_tank",
    });
    const tank = extractUnitShipModel(tankDraft.primary.doc)!;
    const close = simulateUnitDuel(tank, {
      targetPresetId: "line_tank",
      rangeM: 800,
      targetFacet: "front",
    });
    const far = simulateUnitDuel(tank, {
      targetPresetId: "line_tank",
      rangeM: 2800,
      targetFacet: "front",
    });
    expect(close.weapons).toHaveLength(1);
    expect(close.totalEffectiveDps).toBeGreaterThan(far.totalEffectiveDps);
    expect(close.timeToBreachS).not.toBeNull();
    expect(close.timeToKillS!).toBeGreaterThan(close.timeToBreachS!);
    expect(close.incomingThreats).toHaveLength(3);
  });

  it("matches Doc 49 CC.8 space torpedo screen math (warship vs hauler screen)", () => {
    // 1 defense laser + 2 rotaries stops a twin salvo (2 torpedoes)
    const warship = simulateSpaceTorpedoScreen({
      defenceLasers: 1,
      rotaryPds: 2,
      salvoSize: 2,
    });
    expect(warship.leakerCount).toBe(0);
    expect(warship.screenRating).toBe("Warship Screen (Stops Salvo)");

    // 2 rotaries alone stops 1 of 2 torpedoes (hauler screen leaks 1)
    const hauler = simulateSpaceTorpedoScreen({
      defenceLasers: 0,
      rotaryPds: 2,
      salvoSize: 2,
    });
    expect(hauler.interceptedCount).toBe(1);
    expect(hauler.leakerCount).toBe(1);
    expect(hauler.expectedHullDamage).toBe(180);
    expect(hauler.screenRating).toBe("Hauler Screen (Leaks)");
  });
});
