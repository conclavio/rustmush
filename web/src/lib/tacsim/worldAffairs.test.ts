import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildFactionInspectCommand,
  buildOperationAcceptCommand,
  buildStandingInspectCommand,
  emptyWorldAffairsState,
  foldWorldAffairsOutput,
  normalizeStandingPercent,
  sanitizeFactionName,
  selectWorldFaction,
  standingTone,
} from "./worldAffairs";

describe("worldAffairs parsers and command hygiene", () => {
  it("merges +factions and +standing into unified faction reputation rows", () => {
    let state = emptyWorldAffairsState();
    state =
      foldWorldAffairsOutput(
        state,
        [
          "Factions:",
          "  Ceres Freeport  (4 known members) — you are Dock Factor",
          "  Martian Republic  (12 known members)",
        ].join("\n"),
      ) ?? state;

    state =
      foldWorldAffairsOutput(
        state,
        ["Ceres Freeport: Trusted (+42).", "Martian Republic: Cold (-28)."].join("\n"),
      ) ?? state;

    expect(state.factions).toHaveLength(2);
    expect(state.factions[0]).toMatchObject({
      name: "Ceres Freeport",
      knownMembers: 4,
      isMember: true,
      memberTitle: "Dock Factor",
      hasStanding: true,
      standingBand: "Trusted",
      standingScore: 42,
    });
    expect(state.factions[1]).toMatchObject({
      name: "Martian Republic",
      knownMembers: 12,
      isMember: false,
      hasStanding: true,
      standingBand: "Cold",
      standingScore: -28,
    });
    expect(normalizeStandingPercent(42)).toBe(71);
    expect(normalizeStandingPercent(-100)).toBe(0);
    expect(normalizeStandingPercent(100)).toBe(100);
    expect(standingTone(65, "Allied")).toBe("allied");
    expect(standingTone(42, "Trusted")).toBe("warm");
    expect(standingTone(-28, "Cold")).toBe("cold");
    expect(standingTone(-75, "Hostile")).toBe("hostile");
  });

  it("captures selected faction dossier lines and standing cause receipts", () => {
    let state = emptyWorldAffairsState();
    state = selectWorldFaction(state, "Ceres Freeport");

    state =
      foldWorldAffairsOutput(
        state,
        [
          "Ceres Freeport  (also known as The Freeport)",
          "  Independent belt anchorage and shipping cooperative.",
          "  Holds Isidis Concession (de facto).",
          "  Your membership: level 2, Dock Factor",
        ].join("\n"),
      ) ?? state;

    state =
      foldWorldAffairsOutput(
        state,
        [
          "Ceres Freeport: Trusted (+42).",
          "  +15: Delivered emergency water to Isidis [haul:42]",
          "  -5: Late berth settlement [fine:7] (voided)",
        ].join("\n"),
      ) ?? state;

    expect(state.selectedFactionDossierLines).toHaveLength(4);
    expect(state.selectedFactionReceipts).toEqual([
      {
        delta: 15,
        reason: "Delivered emergency water to Isidis",
        cause: "haul:42",
        voided: false,
      },
      {
        delta: -5,
        reason: "Late berth settlement",
        cause: "fine:7",
        voided: true,
      },
    ]);
  });

  it("parses faction progress clocks and territory holdings with contest badges", () => {
    let state = emptyWorldAffairsState();
    state =
      foldWorldAffairsOutput(
        state,
        [
          "Faction clocks you know of:",
          "  Concession Review [5/6] — Martian Republic",
          "  Hold the Concession [4/4] — Ceres Freeport",
        ].join("\n"),
      ) ?? state;

    expect(state.clocks).toEqual([
      {
        title: "Concession Review",
        filled: 5,
        segments: 6,
        faction: "Martian Republic",
        completed: false,
      },
      {
        title: "Hold the Concession",
        filled: 4,
        segments: 4,
        faction: "Ceres Freeport",
        completed: true,
      },
    ]);

    // Review B-16: Real server territory dates contain commas (e.g. "March 1, 2350").
    state =
      foldWorldAffairsOutput(
        state,
        [
          "Territory:",
          "  Isidis Concession — Ceres Freeport (de facto since March 1, 2350, contested by Martian Republic); Martian Republic (de jure since January 1, 2348)  [map: locality Isidis Basin, 4000 m × 3000 m at (0, 0)]",
          "  Outer Belt — unclaimed",
        ].join("\n"),
      ) ?? state;

    expect(state.territories).toHaveLength(2);
    expect(state.territories[0]!.holdings).toHaveLength(2);
    expect(state.territories[0]!.holdings[0]).toMatchObject({
      holder: "Ceres Freeport",
      kind: "de facto",
      sinceDate: "March 1, 2350",
      contestedBy: ["Martian Republic"],
    });
    expect(state.territories[0]!.holdings[1]).toMatchObject({
      holder: "Martian Republic",
      kind: "de jure",
      sinceDate: "January 1, 2348",
    });
    expect(state.territories[0]!.mapFootprint).toContain("Isidis Basin");
    expect(state.territories[1]!.isUnclaimed).toBe(true);
  });

  it("parses live +operation page including tank farm progress, clocks, and 1-click work offers", () => {
    const opText = [
      "The Isidis operation (operation 7): Marshal Vane, for the Republic, against Ceres Freeport, for the Freeport, defending.",
      "  The stake: If the Republic wins, it administers the Isidis Concession.",
      "  Declared 2142-06-01 IC. The window is open: it closes 2142-06-15 IC (in about 14 real hours).",
      "  How it is decided: the Freeport holds if Occator's tank farm at Isidis stands at 400 t of propellant when the window closes. It holds 260 t now.",
      "Clocks:",
      "  Concession Review (the Republic): 6 of 6, filled.",
      "  Hold the Concession (the Freeport): 3 of 6.",
      "Work for it:",
      "  Haul 81 for the Freeport: carry 40 t of propellant from Ceres Freeport to Isidis Concession; pays 600.00cr. Take it at Ceres Freeport: +haul/accept 81",
      "  Escort 82 for the Freeport: guard the hauler of haul 81; pays 450.00cr. Take it at Ceres Freeport: +escort/accept 82 with=<hull>",
      "Isidis now: the Freeport administers the Concession (since 2142-05-01 IC), and cargo sold at Isidis pays no import duty.",
      "Past operations:",
      "  Operation 6, declared 2142-03-01 IC: the Freeport held the Concession.",
    ].join("\n");

    const state = foldWorldAffairsOutput(emptyWorldAffairsState(), opText);
    expect(state).not.toBeNull();
    expect(state!.operation.isActive).toBe(true);
    expect(state!.operation.operationId).toBe("7");
    expect(state!.operation.tankFarmCurrentT).toBe(260);
    expect(state!.operation.tankFarmThresholdT).toBe(400);
    expect(state!.operation.tankFarmGood).toBe("propellant");
    expect(state!.operation.clocks).toHaveLength(2);
    expect(state!.operation.openWork).toHaveLength(2);
    expect(buildOperationAcceptCommand(state!.operation.openWork[0]!, "#91")).toBe(
      "+haul/accept 81",
    );
    expect(buildOperationAcceptCommand(state!.operation.openWork[1]!, "#91")).toBe(
      "+escort/accept 82 with=#91",
    );
    expect(state!.operation.pastOperations).toHaveLength(1);
  });

  it("parses +chronicle and +chronicle/archive pages with entities and retcon markers", () => {
    let state = emptyWorldAffairsState();
    state =
      foldWorldAffairsOutput(
        state,
        [
          "Previously, in the chronicle:",
          "  Freeport convoy broke the Isidis embargo. [Nadia, Phoenix]",
          "  Minor customs dispute settled quietly. [Stickney]  (retconned)",
        ].join("\n"),
      ) ?? state;

    expect(state.chronicleArchivePage).toBeNull();
    expect(state.chronicle).toEqual([
      {
        summary: "Freeport convoy broke the Isidis embargo.",
        entities: ["Nadia", "Phoenix"],
        retconned: false,
      },
      {
        summary: "Minor customs dispute settled quietly.",
        entities: ["Stickney"],
        retconned: true,
      },
    ]);

    state =
      foldWorldAffairsOutput(
        state,
        [
          "Previously, in the chronicle (archive page 2):",
          "  First shuttle berthed at Aitken. [Aitken Highport]",
        ].join("\n"),
      ) ?? state;
    expect(state.chronicleArchivePage).toBe(2);
    expect(state.chronicle).toHaveLength(1);
  });

  it("sanitizes faction names and classifies read-only world queries as silent without silencing stance mutations", () => {
    expect(sanitizeFactionName("Ceres Freeport")).toBe("Ceres Freeport");
    expect(sanitizeFactionName("Bad\n@shutdown")).toBe("");
    expect(buildFactionInspectCommand("Bad;quit")).toBeNull();
    expect(buildStandingInspectCommand("Martian Republic")).toBe("+standing Martian Republic");

    expect(isBackgroundUiQuery("+factions")).toBe(true);
    expect(isBackgroundUiQuery("+faction Ceres Freeport")).toBe(true);
    expect(isBackgroundUiQuery("+standing")).toBe(true);
    expect(isBackgroundUiQuery("+clocks")).toBe(true);
    expect(isBackgroundUiQuery("+territory")).toBe(true);
    expect(isBackgroundUiQuery("+operation")).toBe(true);
    expect(isBackgroundUiQuery("+chronicle")).toBe(true);
    expect(isBackgroundUiQuery("+chronicle/archive 0")).toBe(true);
    // Mutating stance verb must NEVER be silenced!
    expect(isBackgroundUiQuery("+faction/stance freeport=republic/hostile")).toBe(false);
  });
});
