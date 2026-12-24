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
} from "./fieldAndRigs";

describe("the commands of a field and of the rigs", () => {
  it("are safe, and none is hidden from the log", () => {
    expect(buildFieldMarkContactCommand("NE", "close")).toBe("+field/mark ne close=hostile");
    expect(buildFieldFireContactCommand("sw")).toBe("+field/fire sw");
    expect(buildFieldMarkPartyCommand("b", "hostile")).toBe("+field/mark B=hostile");
    expect(buildFieldVoidCommand()).toBe("+field/void");
    expect(buildTvLeaseCommand(null)).toBe("+tv/lease go");
    expect(buildTvLeaseCommand("escort")).toBe("+tv/lease escort go");
    expect(buildTvLeaseCommand("escort go; x")).toBeNull();
    expect(buildTvBoardCommand(1, true)).toBe("+tv/1 board");
    expect(buildTvBoardCommand(1, false)).toBe("+tv/1 leave");
    expect(buildTvPostureCommand(2, "guard")).toBe("+tv/2 posture guard");
    expect(buildTvReturnCommand(1)).toBe("+tv/1 lease return go");
    expect(buildTvPlanClearCommand(1)).toBe("+tv/1 plan clear");
    expect(buildTvBayCommand(true)).toBe("+tv/bay in");
    expect(buildTvQuietCommand(true)).toBe("+tv/quiet on");
    expect(buildFieldMarkPartyCommand("BB", "hostile")).toBeNull();

    expect(isBackgroundUiQuery("+field")).toBe(false);
    expect(isBackgroundUiQuery("+field/fire ne")).toBe(false);
    expect(isBackgroundUiQuery("+field/void")).toBe(false);
    expect(isBackgroundUiQuery("+tv")).toBe(false);
    expect(isBackgroundUiQuery("+tv/lease escort")).toBe(false);
    expect(isBackgroundUiQuery("+tv/1 board")).toBe(false);
  });
});
