import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildMusterLockCommand,
  buildRelayFleetConsentCommand,
  buildRelayFleetFundCommand,
  buildRelayFleetRefitCommand,
  buildRelayFleetRemoveCommand,
  buildRelayPairCargoCommand,
  buildRelayPairCollectCommand,
  buildRelayPairDiscoverCommand,
  buildRelayPairStockCommand,
} from "./relayFoundryAndMuster";

describe("the commands of the foundry, the relief cruiser and the muster", () => {
  it("builds safe commands and hides none of them", () => {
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
    expect(buildMusterLockCommand("12")).toBe("+muster/lock op12");
    expect(buildRelayFleetRefitCommand("short")).toBeNull();

    // No window reads their answers, so whoever asks sees them in the log.
    for (const typed of ["+relaypair", "+relaypair/stock", "+relayfleet", "+relayfleet/fund", "+muster op12", "+muster/lock op12"]) {
      expect(isBackgroundUiQuery(typed), typed).toBe(false);
    }
  });
});
