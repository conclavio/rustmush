import { describe, expect, it } from "vitest";
import {
  buildIntelClearCommand,
  buildNpcLoreCommand,
  buildNpcRelationshipCommand,
  buildRecapCommand,
  buildTimestopCommand,
} from "./sceneAndNpcIntel";

describe("sceneAndNpcIntel (Wave T)", () => {
  it("builds safe commands", () => {
    expect(buildTimestopCommand("start")).toBe("+timestop");
    expect(buildTimestopCommand("next")).toBe("+timestop/next");
    expect(buildRecapCommand()).toBe("+recap");
    expect(buildRecapCommand(2)).toBe("+recap/archive 2");
    expect(buildIntelClearCommand()).toBe("+intel/clear");
    expect(buildNpcRelationshipCommand("Ilse=")).toBe("+npc/relationship Ilse");
    expect(buildNpcLoreCommand("Ilse", "ceres\ncharter")).toBe("+npc/lore Ilse=ceres charter");
    expect(buildNpcLoreCommand("Ilse", "   ")).toBeNull();
  });
});
