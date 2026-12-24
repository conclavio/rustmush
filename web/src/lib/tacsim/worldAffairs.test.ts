import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import { buildOperationAcceptCommand, emptyWorldAffairsState, foldWorldAffairsOutput } from "./worldAffairs";

describe("worldAffairs parsers and command hygiene", () => {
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

    const { next: state, changed } = foldWorldAffairsOutput(emptyWorldAffairsState(), opText);
    expect(changed).toBe(true);
    expect(state.operation.isActive).toBe(true);
    expect(state.operation.operationId).toBe("7");
    expect(state.operation.tankFarmCurrentT).toBe(260);
    expect(state.operation.tankFarmThresholdT).toBe(400);
    expect(state.operation.tankFarmGood).toBe("propellant");
    expect(state.operation.clocks).toHaveLength(2);
    expect(state.operation.openWork).toHaveLength(2);
    expect(buildOperationAcceptCommand(state.operation.openWork[0]!, "#91")).toBe(
      "+haul/accept 81",
    );
    expect(buildOperationAcceptCommand(state.operation.openWork[1]!, "#91")).toBe(
      "+escort/accept 82 with=#91",
    );
    expect(state.operation.pastOperations).toHaveLength(1);
  });

  it("hides the desk's own question, and nothing that a person asks", () => {
    expect(isBackgroundUiQuery("+operation")).toBe(true);
    // The clocks and the chronicle are asked for with a button, and a pressed button hides nothing.
    expect(isBackgroundUiQuery("+clocks")).toBe(false);
    expect(isBackgroundUiQuery("+chronicle")).toBe(false);
    expect(isBackgroundUiQuery("+chronicle/archive 0")).toBe(false);
    // What the window reads from a feed is a player's own question now, so its answer shows.
    for (const asked of ["+factions", "+faction Ceres Freeport", "+standing", "+territory"]) {
      expect(isBackgroundUiQuery(asked), asked).toBe(false);
    }
  });
});
