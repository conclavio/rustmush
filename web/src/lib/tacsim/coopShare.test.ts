import { describe, expect, it } from "vitest";

import port from "../fixtures/port/port_trade.json";
import { buildBidVsAskNetProceedsAdvisor } from "./economy";
import {
  computeAskTradePreview,
  computeBidProfitPreview,
  coopSharePermilleOf,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  estimateDestinationCargoNetPnl,
  evaluatePersonalPostPricing,
  matchesExchangeSearchAndFilter,
  type PortTradeSnapshot,
} from "./tradePlans";
import { coopStatement } from "./treasury";

type Json = Record<string, unknown>;

/** Twenty tonnes of yard fittings in a hold on the charter, which paid 520 cr each. The catalog says 400, the house of the program 520. */
function fittings(over: { minor?: number; chartered?: boolean } = {}): PortTradeSnapshot {
  const frame = JSON.parse(JSON.stringify(port)) as Json;
  const stowage = (frame["ship"] as Json)["stowage"] as Json;
  const [row] = stowage["items"] as Json[];
  const good = { good: "industrial_parts", good_label: "yard fittings, crated" };
  stowage["charter_locked"] = over.chartered ?? true;
  stowage["items"] = [
    {
      ...row, ...good, label: "yard fittings, crated", qty: 20, movable_qty: 20, total_mass_kg: 20_000, reference_minor: 40_000,
      avg_cost_minor: 52_000, total_cost_minor: 1_040_000, cost_source: "purchased", bid_here: null,
    },
  ];
  const bid = (frame["listings"] as Json[]).find((one) => one["side"] === "bid")!;
  const minor = over.minor ?? 60_000;
  frame["listings"] = [{ ...bid, ...good, id: 18, available_qty: 40, unit_price_minor: minor, net_unit_minor: minor, is_personal: false, funded: true }];
  const quote = { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 60_000, best_bid_qty: 40, bid_qty: 40, is_current_port: false };
  frame["market_bulletins"] = { by_good: { industrial_parts: [quote] } };
  return decodePortTradeFeed(frame, new Map(), emptyPortTradeSnapshot());
}

const papers = (share: number | null) => coopStatement(share === null ? undefined : { status: "active", in_force: true, share_permille: share }, undefined);

describe("the Co-op's share of a sale", () => {
  it("is that of the pilot's own papers, and nothing without a charter", () => {
    const chartered = { charterLocked: true };
    expect(coopSharePermilleOf(chartered, papers(300))).toBe(300);
    expect(coopSharePermilleOf(chartered, papers(null))).toBe(250);
    expect(coopSharePermilleOf(chartered, papers(0))).toBe(250);
    expect(coopSharePermilleOf(chartered)).toBe(250);
    // The server's flag counts, also while a buyout waits.
    expect(coopSharePermilleOf(chartered, coopStatement({ status: "buyout_pending", share_permille: 300 }, undefined))).toBe(300);
    expect(coopSharePermilleOf({ charterLocked: false }, papers(300))).toBe(0);
    expect(coopSharePermilleOf(null, papers(300))).toBe(0);
  });

  it("is taken of what is over the price of the program's house, and not over that on the lot", () => {
    const trade = fittings();
    const sale = (share: number | null) =>
      computeBidProfitPreview(trade.bids[0]!, 20, trade.stowage, { coopSharePermille: coopSharePermilleOf(trade.stowage, papers(share)) });
    expect(sale(null)).toMatchObject({ grossMinor: 1_200_000, netProceedsMinor: 1_160_000, profitMinor: 120_000 });
    expect(sale(300)).toMatchObject({ netProceedsMinor: 1_152_000, profitMinor: 112_000 });
    const free = fittings({ chartered: false });
    expect(computeBidProfitPreview(free.bids[0]!, 20, free.stowage)).toMatchObject({ netProceedsMinor: 1_200_000, profitMinor: 160_000 });
  });

  it("is the same in every sum of the trade desk", () => {
    const trade = fittings();
    const own = { coopSharePermille: 300 };
    expect(estimateDestinationCargoNetPnl("stickney", trade.stowage, trade.marketBulletins, own)!.netPnlMinor).toBe(112_000);
    const ask = { ...trade.bids[0]!, side: "ask" as const, unitPriceMinor: 52_000 };
    expect(computeAskTradePreview(trade, "ceres", ask, 20, new Map(), trade.stowage, true, own).projectedProfitMinor).toBe(112_000);
    // 1 % to post it, 3 % and 1 % when it is sold, and the share.
    expect(evaluatePersonalPostPricing("industrial_parts", 600, trade, trade.stowage, own)!.estHoldProceedsMinor).toBe(1_200_000 - 60_000 - 48_000);
    expect(buildBidVsAskNetProceedsAdvisor(trade, papers(300)).coopSharePermille).toBe(300);
    // They cost 578 cr each. A quarter leaves 580 of the 600, and 300 permille leaves 576.
    const [line] = trade.stowage.cargoLines;
    const dear = { ...trade.stowage, cargoLines: [{ ...line!, avgCostMinor: 57_800, totalCostMinor: 1_156_000 }] };
    const shows = (share: number) => matchesExchangeSearchAndFilter(trade.bids[0]!, "", "profitable", dear, trade, "ceres", { coopSharePermille: share });
    expect([shows(250), shows(300)]).toEqual([true, false]);
  });
});
