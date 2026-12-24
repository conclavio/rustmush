import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildIntelClearCommand,
  buildNpcLoreCommand,
  buildNpcRelationshipCommand,
  buildRecapCommand,
  buildTimestopCommand,
} from "./sceneAndNpcIntel";

describe("sceneAndNpcIntel (Wave T)", () => {
  it("builds safe commands, and hides none of them", () => {
    expect(buildTimestopCommand("start")).toBe("+timestop");
    expect(buildTimestopCommand("next")).toBe("+timestop/next");
    expect(buildRecapCommand()).toBe("+recap");
    expect(buildRecapCommand(2)).toBe("+recap/archive 2");
    expect(buildIntelClearCommand()).toBe("+intel/clear");
    expect(buildNpcRelationshipCommand("Ilse=")).toBe("+npc/relationship Ilse");
    expect(buildNpcLoreCommand("Ilse", "ceres\ncharter")).toBe("+npc/lore Ilse=ceres charter");
    expect(buildNpcLoreCommand("Ilse", "   ")).toBeNull();

    for (const asked of [
      "+scene", "+timestop", "+timestop/who", "+timestop/next", "+recap", "+recap/archive 0", "+intel", "+intel Dante",
      "+intel/clear", "+npc/relationship Ilse", "+npc/lore Ilse=charter",
    ]) {
      expect(isBackgroundUiQuery(asked), asked).toBe(false);
    }
  });
});
