import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildGuestAddCommand,
  buildGuestRemoveCommand,
  buildHomeLeaveCommand,
  buildReleaseFocusCommand,
  buildStationCommand,
  emptyQuartersAndRelayState,
  foldQuartersAndRelayOutput,
  prepareFreshHome,
} from "./quartersAndRelay";

describe("quartersAndRelay parsers, safe commands, and silent query rules", () => {
  it("parses +home tenancies, guests, notices, and guest-only invitations", () => {
    let state = prepareFreshHome(emptyQuartersAndRelayState());
    state =
      foldQuartersAndRelayOutput(
        state,
        [
          "Tenancy #14 — Berth Suite 4B (property #3) · active",
          "  tenants: Nadia, Mitya",
          "  guests: Leila, Dov",
          "  waiting for you: Rent due in 2 days.",
          "Foundry Loft: you are a guest here.",
        ].join("\n"),
      ).next;

    expect(state.tenancies).toHaveLength(2);
    expect(state.tenancies[0]).toMatchObject({
      tenancyId: "14",
      propertyName: "Berth Suite 4B",
      propertyId: "3",
      status: "active",
      tenants: ["Nadia", "Mitya"],
      guests: ["Leila", "Dov"],
      pendingNotice: "Rent due in 2 days.",
      isGuestOnly: false,
    });
    expect(state.tenancies[1]).toMatchObject({
      propertyName: "Foundry Loft",
      isGuestOnly: true,
    });

    expect(buildGuestAddCommand("Ilse", "14")).toBe("+guest add Ilse home=#14");
    expect(buildGuestRemoveCommand("Dov", "14")).toBe("+guest remove Dov home=#14");
    expect(buildHomeLeaveCommand("14")).toBe("+home/leave #14");
    expect(buildGuestAddCommand("Bad\n@shutdown", "14")).toBeNull();
  });

  it("parses +stations control billets and proxy seats with focus commands", () => {
    let state = emptyQuartersAndRelayState();
    state =
      foldQuartersAndRelayOutput(
        state,
        [
          "Your billets:",
          "  Phoenix (#77) — `helm` (pilot) [FOCUSED]",
          "  Rig 1 (#88) — `drill` (operator)",
          "  Escort 2 — `gunnery` (seat: you are directing Mitya) [FOCUSED]",
        ].join("\n"),
      ).next;

    expect(state.billets).toHaveLength(3);
    expect(state.billets[0]).toMatchObject({
      unitName: "Phoenix (#77)",
      stationId: "helm",
      role: "pilot",
      isFocused: true,
      isProxySeat: false,
    });
    expect(state.billets[2]).toMatchObject({
      unitName: "Escort 2",
      stationId: "gunnery",
      isProxySeat: true,
      proxyNpcName: "Mitya",
    });

    // The server finds the unit by its number alone from inside it, and "Rig 1" names no number (53a B-080).
    expect(buildStationCommand("+focus", state.billets[1]!.unitName, "drill")).toBe("+focus #88/drill");
    expect(buildStationCommand("+focus", "Rig 1", "drill")).toBeNull();
    expect(buildStationCommand("+focus", "Rig 1 (#88)", "drill/x")).toBeNull();
    expect(buildReleaseFocusCommand(false)).toBe("+focus/release");
    expect(buildReleaseFocusCommand(true)).toBe("+seat/leave");
  });

  it("silences only read-only quarters/billets queries and never silences mutations", () => {
    expect(isBackgroundUiQuery("+home")).toBe(true);
    expect(isBackgroundUiQuery("+guest")).toBe(true);
    expect(isBackgroundUiQuery("+stations")).toBe(true);
    expect(isBackgroundUiQuery("+focus")).toBe(true);
    expect(isBackgroundUiQuery("+relay")).toBe(false);
    expect(isBackgroundUiQuery("+relay/receipts")).toBe(false);

    expect(isBackgroundUiQuery("+home/leave #14")).toBe(false);
    expect(isBackgroundUiQuery("+guest add Ilse")).toBe(false);
    expect(isBackgroundUiQuery("+focus Phoenix/helm")).toBe(false);
    expect(isBackgroundUiQuery("+focus/release")).toBe(false);
    expect(isBackgroundUiQuery("+relay/buy 9")).toBe(false);
  });
});
