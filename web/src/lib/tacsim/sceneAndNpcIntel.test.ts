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
  prepareLoreQuery,
  prepareRelationshipQuery,
} from "./sceneAndNpcIntel";

describe("sceneAndNpcIntel (Wave T)", () => {
  it("folds +scene, +recap, +intel, +npc/relationship, and +npc/lore output", () => {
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
        "Recap of Docking Bay Confrontation (scene #42) — as you witnessed it:",
        "  (… 4 earlier event(s) are in the archive: +recap/archive …)",
        '  Elena Vance said, "Hold the clamps."',
      ].join("\n"),
    ).next;
    expect(state.recapHasOlderArchive).toBe(true);
    expect(state.recapLines).toEqual(['Elena Vance said, "Hold the clamps."']);

    // Review B-43: Real +recap/archive header (`mush-scenes/src/commands.rs:1418`)
    state = foldSceneAndNpcIntelOutput(
      state,
      [
        "Recap of Docking Bay Confrontation (scene #42), archive page 2 — as you witnessed it:",
        '  Captain Rook said, "Stand down."',
      ].join("\n"),
    ).next;
    expect(state.recapArchivePage).toBe(2);
    expect(state.recapLines).toEqual(['Captain Rook said, "Stand down."']);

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

    state = prepareRelationshipQuery(state, "Ilse Oduya-Brandt");
    state = foldSceneAndNpcIntelOutput(
      state,
      [
        "Your relationship with this NPC:",
        "Familiarity: known.",
        "Trust: guarded.",
        "Disposition: warm.",
        "Public standing with Ceres Registry: respected. Use +standing for details.",
        "Personal feelings and public reputation are separate; neither grants permissions.",
      ].join("\n"),
    ).next;
    expect(state.relationship).toMatchObject({
      hasData: true,
      targetNpc: "Ilse Oduya-Brandt",
      familiarity: "known",
      trust: "guarded",
      disposition: "warm",
      factionName: "Ceres Registry",
      factionStandingBand: "respected",
    });

    state = prepareLoreQuery(state, "Ilse Oduya-Brandt", "ceres charter");
    state = foldSceneAndNpcIntelOutput(
      state,
      "ceres charter: Founded after the third belt compact.",
    ).next;
    expect(state.loreLines).toEqual(["ceres charter: Founded after the third belt compact."]);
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
    expect(isBackgroundUiQuery("+recap")).toBe(true);
    expect(isBackgroundUiQuery("+recap/archive 0")).toBe(true);
    expect(isBackgroundUiQuery("+intel")).toBe(true);
    expect(isBackgroundUiQuery("+intel Dante")).toBe(true);
    expect(isBackgroundUiQuery("+intel/clear")).toBe(false);
    expect(isBackgroundUiQuery("+npc/relationship Ilse")).toBe(true);
    expect(isBackgroundUiQuery("+npc/lore Ilse=charter")).toBe(true);
  });
});
