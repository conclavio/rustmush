import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildIntelClearCommand,
  buildIntelQueryCommand,
  buildNpcLoreCommand,
  buildNpcRelationshipCommand,
  buildRecapCommand,
  buildTimestopCommand,
  emptySceneAndNpcIntelState,
  foldSceneAndNpcIntelOutput,
} from "./sceneAndNpcIntel";

describe("sceneAndNpcIntel (Wave T)", () => {
  it("folds +scene and +intel output", () => {
    let state = emptySceneAndNpcIntelState();
    state = foldSceneAndNpcIntelOutput(
      state,
      [
        "Docking Bay Confrontation (scene #42) — active",
        "Round 2 — it is Elena Vance's turn.",
        "Participants (turn order):",
        "  Elena Vance <=",
        "  Captain Rook",
        "Consent:",
        "  rewind: 1 agree",
      ].join("\n"),
    ).next;

    expect(state.inScene).toBe(true);
    expect(state.sceneId).toBe("42");
    expect(state.sceneRound).toBe(2);
    expect(state.participants).toEqual([
      { name: "Elena Vance", isCurrentTurn: true },
      { name: "Captain Rook", isCurrentTurn: false },
    ]);
    expect(state.consentLines).toEqual(["rewind: 1 agree"]);

    state = foldSceneAndNpcIntelOutput(
      state,
      [
        "Your intel log — 2 records, newest first:",
        "    3m ago  Dante [arrival] in Exchange Hall: arrived from West Airlock  (Maren)  [to Free Traders]",
        "   12m ago  Rook [speech]: mentioned Stickney ore  (Dockhand)",
      ].join("\n"),
    ).next;
    expect(state.intelRecords).toHaveLength(2);
    expect(state.intelRecords[0]).toMatchObject({
      ago: "3m",
      subject: "Dante",
      kind: "arrival",
      room: "Exchange Hall",
      provenance: "Maren",
      factionPool: "Free Traders",
    });
  });

  it("builds safe commands and respects read-only silent query rules", () => {
    expect(buildTimestopCommand("start")).toBe("+timestop");
    expect(buildTimestopCommand("next")).toBe("+timestop/next");
    expect(buildRecapCommand()).toBe("+recap");
    expect(buildRecapCommand(2)).toBe("+recap/archive 2");
    expect(buildIntelQueryCommand()).toBe("+intel");
    expect(buildIntelQueryCommand("Dante")).toBe("+intel Dante");
    expect(buildIntelClearCommand()).toBe("+intel/clear");
    expect(buildNpcRelationshipCommand("Ilse=")).toBe("+npc/relationship Ilse");
    expect(buildNpcLoreCommand("Ilse", "ceres\ncharter")).toBe("+npc/lore Ilse=ceres charter");
    expect(buildNpcLoreCommand("Ilse", "   ")).toBeNull();

    expect(isBackgroundUiQuery("+scene")).toBe(true);
    expect(isBackgroundUiQuery("+scene/outcome row=sub")).toBe(false);
    expect(isBackgroundUiQuery("+timestop/who")).toBe(true);
    expect(isBackgroundUiQuery("+timestop")).toBe(false);
    expect(isBackgroundUiQuery("+timestop/next")).toBe(false);
    expect(isBackgroundUiQuery("+recap")).toBe(false);
    expect(isBackgroundUiQuery("+recap/archive 0")).toBe(false);
    expect(isBackgroundUiQuery("+intel")).toBe(true);
    expect(isBackgroundUiQuery("+intel Dante")).toBe(true);
    expect(isBackgroundUiQuery("+intel/clear")).toBe(false);
    expect(isBackgroundUiQuery("+npc/relationship Ilse")).toBe(false);
    expect(isBackgroundUiQuery("+npc/lore Ilse=charter")).toBe(false);
  });
});
