import { describe, expect, it } from "vitest";
import {
  buildInterceptCommand,
  buildInterceptReleaseCommand,
  buildOrderAckCommand,
  buildOrderIssueCommand,
  buildSeatAcceptCommand,
  buildSeatActivateCommand,
  buildSeatLeaveCommand,
  buildStakeoutEndCommand,
  buildStakeoutStartCommand,
  buildTravelCancelCommand,
} from "./travelSeatsOrders";

describe("travelSeatsOrders (Wave S)", () => {
  it("builds safe commands and respects read-only silent query classification", () => {
    expect(buildTravelCancelCommand()).toBe("+travel/cancel");
    expect(buildStakeoutStartCommand("Gate\nSeven")).toBe("+stakeout Gate Seven");
    // The whole name, however long it is.
    expect(buildStakeoutStartCommand("Gate ".repeat(20))).toBe(`+stakeout ${"Gate ".repeat(20).trim()}`);
    expect(buildStakeoutEndCommand()).toBe("+stakeout/end");
    expect(buildInterceptCommand("Red Courier")).toBe("+intercept Red Courier");
    expect(buildInterceptReleaseCommand("Red Courier")).toBe("+intercept/release Red Courier");
    expect(buildSeatAcceptCommand("12", "4")).toBe("+seat/accept op12/seat4");
    expect(buildSeatActivateCommand("op12", "seat4")).toBe("+seat/activate op12/seat4");
    expect(buildSeatLeaveCommand()).toBe("+seat/leave");
    expect(buildOrderAckCommand("11")).toBe("+orders/ack #11");
    expect(buildOrderIssueCommand("Phoenix=", "Hold\norbit")).toBe("+order Phoenix=Hold orbit");
    expect(buildSeatAcceptCommand("0", "seat4")).toBeNull();
  });
});
