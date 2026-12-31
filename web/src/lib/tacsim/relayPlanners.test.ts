/** The relay cards of the advisor: who may order a pair, and where the foundry's commands are (53c, CL.59). */
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";
import {
  buildRelayManufacturingAdvisor,
  buildRelayServiceTariffAdvisor,
  buildRelayTrunkCoverageAtlas,
  buildTwoStageRelayChainPlanner,
  type TradeAnalyzerSnapshotLike,
} from "./economy";

const OFFICIALS = "Only officials of the lunar foundry can order blanks and pairs there.";
const lot = (good: string, qty: number) => ({ good, label: good, qty });

describe("the relay cards of the advisor", () => {
  const stocked = {
    venueId: "luna",
    locker: { items: [lot("structural_alloys", 400), lot("instrument_boards", 400), lot("relay_blank", 4)] },
    bids: [{ listingId: 1, goodId: "relay_blank", unitPriceMinor: 90_000_000, quantity: 4 }],
  } as unknown as TradeAnalyzerSnapshotLike;
  const cheap = {
    venueId: "titan",
    bids: [{ listingId: 1, goodId: "relay_blank", unitPriceMinor: 1, quantity: 4 }],
  } as unknown as TradeAnalyzerSnapshotLike;

  it("say on each of them that a player cannot order a pair, whatever the player holds", () => {
    expect(buildRelayManufacturingAdvisor(stocked).status).toBe("ready_to_craft");
    expect(buildRelayManufacturingAdvisor(cheap).status).toBe("negative_spread");
    expect(buildRelayManufacturingAdvisor(null).status).toBe("buy_inputs");
    for (const trade of [stocked, cheap, null])
      for (const plan of [
        buildRelayManufacturingAdvisor(trade), buildRelayServiceTariffAdvisor(trade),
        buildTwoStageRelayChainPlanner(trade), buildRelayTrunkCoverageAtlas(trade),
      ]) {
        expect(plan.advisoryNote).toContain(OFFICIALS);
        expect(`${plan.statusLabel} ${plan.advisoryNote}`).not.toMatch(/manufacture|fabricate|@wo|@facility|\bready\b/i);
      }
  });

  it("send no command of the foundry or of the relief cruiser: the Squad window has both", () => {
    for (const file of ["src/lib/tacsim/economy.ts", "src/components/TacsimPortModals.svelte"])
      expect(readFileSync(resolve(process.cwd(), file), "utf8"), file).not.toMatch(/\+relay(?:pair|fleet)/);
  });
});
