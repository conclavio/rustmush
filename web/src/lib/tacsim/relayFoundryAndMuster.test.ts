import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildMusterCommand,
  buildRelayFleetConsentCommand,
  buildRelayFleetFundCommand,
  buildRelayFleetRefitCommand,
  buildRelayFleetRemoveCommand,
  buildRelayPairCargoCommand,
  buildRelayPairCollectCommand,
  buildRelayPairDiscoverCommand,
  buildRelayPairStockCommand,
  emptyRelayFoundryAndMusterState,
  foldRelayFoundryAndMusterOutput,
} from "./relayFoundryAndMuster";

describe("relayFoundryAndMuster (Wave U)", () => {
  it("folds +relaypair, +relayfleet, and +muster output accurately", () => {
    let state = emptyRelayFoundryAndMusterState();
    state = foldRelayFoundryAndMusterOutput(
      state,
      [
        "Lunar relay foundry #410 at #88; org:12; vault v9. Recipe relay/pair/1 consumes one relay blank.",
        "Original blank stock issued: true; blanks received: 4; blanks issued: 6 / 8; fabrication receipts: 2 / 8.",
        "Work order 0123456789abcdef, consumed lot lot-4, collected: false",
      ].join("\n"),
    ).next;

    expect(state.hasFoundryData).toBe(true);
    expect(state.facilityId).toBe("410");
    expect(state.blanksIssued).toBe(6);
    expect(state.installableLimit).toBe(8);
    expect(state.receipts).toEqual([
      { workOrderHex: "0123456789abcdef", consumedLot: "lot-4", collected: false },
    ]);

    state = foldRelayFoundryAndMusterOutput(
      state,
      "A Half Afloat: 5/8; hull #701; 4 of 6 treasury payments; Postmaster #33 consent true; refit false; launched false; mounted false. +relayfleet/fund;",
    ).next;
    expect(state.hasFleetData).toBe(true);
    expect(state.fleetProgress).toBe(5);
    expect(state.fleetHullId).toBe("701");
    expect(state.treasuryPayments).toBe(4);
    expect(state.postmasterConsent).toBe(true);

    state = foldRelayFoundryAndMusterOutput(
      state,
      [
        "Muster for operation op12 (roster locked):",
        "  Phoenix `helm` — a player character",
        "  Phoenix `sensors` — VACANT",
        "1 vacancy(ies) — the operation stands.",
      ].join("\n"),
    ).next;
    expect(state.hasMusterData).toBe(true);
    expect(state.musterOperationId).toBe("op12");
    expect(state.rosterLocked).toBe(true);
    expect(state.vacancies).toBe(1);
    expect(state.musterSlots).toHaveLength(2);
    expect(state.musterSlots[1]?.isVacant).toBe(true);
  });

  it("builds safe commands and classifies silent read-only queries", () => {
    expect(buildRelayPairStockCommand()).toBe("+relaypair/stock");
    expect(buildRelayPairCollectCommand("wo#0123456789ABCDEF")).toBe(
      "+relaypair/collect wo#0123456789abcdef",
    );
    expect(buildRelayPairCargoCommand(true, "901")).toBe("+relaypair/load #901");
    expect(buildRelayPairCargoCommand(false, "#901")).toBe("+relaypair/unload #901");
    expect(buildRelayPairDiscoverCommand("#901")).toBe("+relaypair/discover #901");
    expect(buildRelayFleetFundCommand()).toBe("+relayfleet/fund");
    expect(buildRelayFleetConsentCommand()).toBe("+relayfleet/consent yes");
    expect(buildRelayFleetRefitCommand("0123456789abcdef")).toBe(
      "+relayfleet/refit wo#0123456789abcdef",
    );
    expect(buildRelayFleetRemoveCommand()).toBe("+relayfleet/remove");
    expect(buildMusterCommand("12", false)).toBe("+muster op12");
    expect(buildMusterCommand("op12", true)).toBe("+muster/lock op12");
    expect(buildRelayFleetRefitCommand("short")).toBeNull();

    expect(isBackgroundUiQuery("+relaypair")).toBe(true);
    expect(isBackgroundUiQuery("+relaypair/stock")).toBe(false);
    expect(isBackgroundUiQuery("+relayfleet")).toBe(true);
    expect(isBackgroundUiQuery("+relayfleet/fund")).toBe(false);
    expect(isBackgroundUiQuery("+muster op12")).toBe(true);
    expect(isBackgroundUiQuery("+muster/lock op12")).toBe(false);
  });
});
