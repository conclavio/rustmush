import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildInterceptCommand,
  buildInterceptReleaseCommand,
  buildOrderAckCommand,
  buildOrderIssueCommand,
  buildSeatAcceptCommand,
  buildSeatActivateCommand,
  buildSeatDeclineCommand,
  buildSeatLeaveCommand,
  buildStakeoutEndCommand,
  buildStakeoutStartCommand,
  buildTravelCancelCommand,
  buildTravelDepartCommand,
  emptyTravelSeatsOrdersState,
  foldTravelSeatsOrdersOutput,
} from "./travelSeatsOrders";

describe("travelSeatsOrders (Wave S)", () => {
  it("folds +travel routes", () => {
    let state = emptyTravelSeatsOrdersState();
    state = foldTravelSeatsOrdersOutput(
      state,
      [
        "From here you can travel to:",
        "  Stickney Depot           by foot     via the North Ridge Road       about 2 minutes",
        "  Occator Rim              by rover    via the Crater Freightway      about 45 seconds  (leaves from West Airlock)",
        "+travel <place>[/<mode>] sets out; +travel/status on the way.",
      ].join("\n"),
    ).next;

    expect(state.routes).toHaveLength(2);
    expect(state.routes[0]).toMatchObject({
      place: "Stickney Depot",
      mode: "foot",
      way: "North Ridge Road",
      eta: "about 2 minutes",
      leavesFrom: "",
    });
    expect(state.routes[1]?.leavesFrom).toBe("West Airlock");

  });

  it("B-341: a seat that the player accepted stays theirs in the next list", () => {
    let state = emptyTravelSeatsOrdersState();
    const fold = (text: string) => (state = foldTravelSeatsOrdersOutput(state, text).next);
    const list = (taken: string) =>
      fold(
        `Seats offered to you:\n  seat4 — operation op12, station \`helm\`${taken}\n  seat7 — operation op12, station \`sensors\` (taken)`,
      );
    const mine = () => state.seats.map((s) => s.isAcceptedByMe);
    list("");
    fold("You accept seat seat4 on operation op12. It is dormant: `+seat/activate op12/seat4` when you are ready to drive it.");
    list(" (taken)");
    expect(mine()).toEqual([true, false]);
    list(" (taken)");
    expect(mine()).toEqual([true, false]);
    // The seat was given back, and then someone else took it.
    list("");
    list(" (taken)");
    expect(mine()).toEqual([false, false]);
  });

  it("folds +seat/* lifecycle", () => {
    let state = emptyTravelSeatsOrdersState();
    state = foldTravelSeatsOrdersOutput(
      state,
      [
        "Seats offered to you:",
        "  seat4 — operation op12, station `helm`",
        "  seat7 — operation op12, station `sensors` (taken)",
      ].join("\n"),
    ).next;

    expect(state.seats).toHaveLength(2);
    expect(state.seats[0]).toMatchObject({
      seatId: "seat4",
      operationId: "op12",
      station: "helm",
      isTaken: false,
    });
    expect(state.seats[1]?.isTaken).toBe(true);

    state = foldTravelSeatsOrdersOutput(
      state,
      "You accept seat seat4 on operation op12. It is dormant: `+seat/activate op12/seat4` when you are ready to drive it.",
    ).next;
    expect(state.seats[0]?.isAcceptedByMe).toBe(true);

    state = foldTravelSeatsOrdersOutput(
      state,
      "You take seat seat4: you now direct Elena Vance at `helm`. Your own character stays where it is and cannot act. (3 channel(s) granted.)",
    ).next;
    expect(state.activeSeatId).toBe("seat4");
    expect(state.activeSeatNpc).toBe("Elena Vance");
    expect(state.activeSeatStation).toBe("helm");
  });

  it("builds safe commands and respects read-only silent query classification", () => {
    expect(buildTravelDepartCommand("Stickney Depot", "foot")).toBe("+travel Stickney Depot/foot");
    expect(buildTravelCancelCommand()).toBe("+travel/cancel");
    expect(buildStakeoutStartCommand("Gate\nSeven")).toBe("+stakeout Gate Seven");
    // The whole name, however long it is.
    expect(buildStakeoutStartCommand("Gate ".repeat(20))).toBe(`+stakeout ${"Gate ".repeat(20).trim()}`);
    expect(buildStakeoutEndCommand()).toBe("+stakeout/end");
    expect(buildInterceptCommand("Red Courier")).toBe("+intercept Red Courier");
    expect(buildInterceptReleaseCommand("Red Courier")).toBe("+intercept/release Red Courier");
    expect(buildSeatAcceptCommand("12", "4")).toBe("+seat/accept op12/seat4");
    expect(buildSeatDeclineCommand("op12", "seat4")).toBe("+seat/decline op12/seat4");
    expect(buildSeatActivateCommand("op12", "seat4")).toBe("+seat/activate op12/seat4");
    expect(buildSeatLeaveCommand()).toBe("+seat/leave");
    expect(buildOrderAckCommand("11")).toBe("+orders/ack #11");
    expect(buildOrderIssueCommand("Phoenix=", "Hold\norbit")).toBe("+order Phoenix=Hold orbit");
    expect(buildSeatAcceptCommand("0", "seat4")).toBeNull();

    expect(isBackgroundUiQuery("+travel")).toBe(true);
    // Their desk reads a feed, so who types one reads the answer in the log.
    expect(isBackgroundUiQuery("+travel/status")).toBe(false);
    expect(isBackgroundUiQuery("+travel Stickney")).toBe(false);
    expect(isBackgroundUiQuery("+travel/cancel")).toBe(false);
    expect(isBackgroundUiQuery("+stakeout")).toBe(false);
    expect(isBackgroundUiQuery("+stakeout Gate Seven")).toBe(false);
    expect(isBackgroundUiQuery("+seat/list")).toBe(true);
    expect(isBackgroundUiQuery("+seat/accept op12/seat4")).toBe(false);
    expect(isBackgroundUiQuery("+orders")).toBe(false);
    expect(isBackgroundUiQuery("+orders/ack #11")).toBe(false);
    expect(isBackgroundUiQuery("+order Phoenix=Go")).toBe(false);
  });
});
