import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildFieldFireContactCommand,
  buildFieldMarkContactCommand,
  buildFieldMarkPartyCommand,
  buildFieldVoidCommand,
  buildTvBayCommand,
  buildTvBoardCommand,
  buildTvLeaseCommand,
  buildTvPlanClearCommand,
  buildTvPostureCommand,
  buildTvQuietCommand,
  buildTvReturnCommand,
  emptyFieldAndRigsState,
  foldFieldAndRigsOutput,
} from "./fieldAndRigs";

describe("fieldAndRigs (Wave V)", () => {
  it("folds +field ROE status, friendly-fire alerts, and +tv rig bay slots", () => {
    let state = emptyFieldAndRigsState();
    state = foldFieldAndRigsOutput(
      state,
      [
        "Field 7 is open on Freeport Commons. Your party is A; 3 parties are on the ground.",
        "Your party now marks party B Hostile.",
        "Party C was a friend of yours: +field/void cancels the standing your party's fire on it cost, until your next command or ten IC minutes.",
      ].join("\n"),
    ).next;

    expect(state.inField).toBe(true);
    expect(state.fieldOrdinal).toBe("7");
    expect(state.fieldSite).toBe("Freeport Commons");
    expect(state.myPartyLetter).toBe("A");
    expect(state.partiesCount).toBe(3);
    expect(state.partyMarks).toEqual([{ partyLetter: "B", mark: "Hostile" }]);
    expect(state.friendlyFireVoidPending).toBe(true);

    state = foldFieldAndRigsOutput(
      state,
      "Voided as friendly fire: 2 standing change(s) your party's fire caused.",
    ).next;
    expect(state.friendlyFireVoidPending).toBe(false);

    state = foldFieldAndRigsOutput(
      state,
      [
        "Rig 1: OCC-44, in the bay; charge 94 %; leased from Occator for 120 IC days more; hopper empty.",
        "Rig 2: empty. Occator leases rigs at the Vehicle Desk in Ceres Freeport.",
        "Occator leases you OCC-88 into the Phoenix's bay as rig 2: 2500.00cr now for 168 IC days, and 15000.00cr held on your account as a deposit. To sign it, type: +tv/lease escort go",
        "You will not hear other rigs' soundings.",
      ].join("\n"),
    ).next;

    expect(state.rigs).toHaveLength(2);
    expect(state.rigs[0]).toMatchObject({
      slot: 1,
      mark: "OCC-44",
      chargePct: 94,
      leaseStatus: "active",
    });
    expect(state.rigs[1]?.isEmpty).toBe(true);
    expect(state.pendingLeasePreviewCmd).toBe("+tv/lease escort go");
    expect(state.quietSoundings).toBe(true);
  });

  it("builds safe commands and classifies read-only silent queries", () => {
    expect(buildFieldMarkContactCommand("NE", "close")).toBe("+field/mark ne close=hostile");
    expect(buildFieldFireContactCommand("sw")).toBe("+field/fire sw");
    expect(buildFieldMarkPartyCommand("b", "hostile")).toBe("+field/mark B=hostile");
    expect(buildFieldVoidCommand()).toBe("+field/void");
    expect(buildTvLeaseCommand(true, false)).toBe("+tv/lease escort");
    expect(buildTvLeaseCommand(true, true)).toBe("+tv/lease escort go");
    expect(buildTvBoardCommand(1, true)).toBe("+tv/1 board");
    expect(buildTvBoardCommand(1, false)).toBe("+tv/1 leave");
    expect(buildTvPostureCommand(2, "guard")).toBe("+tv/2 posture guard");
    expect(buildTvReturnCommand(1, true)).toBe("+tv/1 lease return go");
    expect(buildTvPlanClearCommand(1)).toBe("+tv/1 plan clear");
    expect(buildTvBayCommand(true)).toBe("+tv/bay in");
    expect(buildTvQuietCommand(true)).toBe("+tv/quiet on");
    expect(buildFieldMarkPartyCommand("BB", "hostile")).toBeNull();

    expect(isBackgroundUiQuery("+field")).toBe(true);
    expect(isBackgroundUiQuery("+field/fire ne")).toBe(false);
    expect(isBackgroundUiQuery("+field/void")).toBe(false);
    expect(isBackgroundUiQuery("+tv")).toBe(true);
    expect(isBackgroundUiQuery("+tv/lease escort")).toBe(false);
    expect(isBackgroundUiQuery("+tv/1 board")).toBe(false);
  });
});
