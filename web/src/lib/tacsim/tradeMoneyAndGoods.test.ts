// The trade desks price what a buyer wants, spend what the player has, and take goods from where the
// server takes them (review 53a). The rows are read from the frame that the server writes.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

import {
  buildCargoLiquidationPlan,
  buildCommoditySpreadMatrixAdvisor,
  buildDebtSolvencyPlan,
  buildGroundWeaponMountCraftAdvisor,
  buildHistoryPriceSignalAdvisor,
  buildJobAndTradeStackPlan,
  buildLockerEconomicsAdvisor,
  buildNetWorthAllocationAdvisor,
  buildNpcHaulerCompetitionAdvisor,
  buildOptimalCargoMixPlan,
  buildOrbitalClusterMiningPlanner,
  buildRoundTripCircuitPlan,
  formatEscortPostByModeCommand,
  formatHaulPostCommand,
  formatPersonalBidCommand,
  formatPersonalPostCommand,
  optionWordProblem,
  ORG_WORD_HINT,
  rankCorridorTradeOpportunities,
  type TradeAnalyzerSnapshotLike,
} from "./economy";
import { haulRow } from "../fixtures/jobRows";
import { jobFacts } from "./jobsDesk";
import { buildFallbackGoodsTable, emptyStowageSnapshot } from "./trade";
import { postedBid } from "./reference";
import { evaluateOrbitalRockAssayValueMinor, type OrbitalRockAssay } from "./space-fire";
import type { StowageSnapshot } from "./spatial";
import {
  bestLoad,
  bestRun,
  bulletinSaleValueMinor,
  computeBidProfitPreview,
  computeBestRoundTripBulletinLoops,
  computeBulletinArbitrageOpportunities,
  computeBulletinSpreadMatrix,
  computeCargoPortfolioSummary,
  computeSellableCargoOffers,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  estimateDestinationCargoNetPnl,
  estimateDestinationCargoPayout,
  evaluateDestinationBackhaulBrief,
  evaluateGroundChartSites,
  evaluateHaulPostReadiness,
  evaluateHistoryLiveBookContext,
  evaluateSailingOrderLegPreview,
  evaluateWorksRecipeMargin,
  formatCargoNetPnl,
  matchesExchangeSearchAndFilter,
  planPortLockerBulkMoves,
  type PortTradeSnapshot,
} from "./tradePlans";
import { debtsOf, historyOf } from "../fixtures/heldFeeds";
import { buy, depart, filedPlan, sell, step } from "../fixtures/hulls";
import { planProfit } from "./planProfit";

type Json = Record<string, unknown>;

function serverFrame(): Json {
  return JSON.parse(
    readFileSync(resolve(__dirname, "../fixtures/port/port_trade.json"), "utf-8"),
  ) as Json;
}

function decode(frame: Json): PortTradeSnapshot {
  return decodePortTradeFeed(frame, new Map(), emptyPortTradeSnapshot());
}

/** The server's own frame with other rows of cargo, in the hold and in an open locker. */
function frameWith(hold: Json[], locker: Json[] = []): Json {
  const frame = serverFrame();
  const stowage = (frame["ship"] as Json)["stowage"] as Json;
  const row = (stowage["items"] as Json[])[0]!;
  // The bids of these tests are only on the board, as an older server has them.
  delete row["bid_here"];
  stowage["items"] = hold.map((over) => ({ ...row, ...over }));
  stowage["charter_locked"] = false;
  frame["locker"] = {
    ...(frame["locker"] as Json),
    open: true,
    vault_id: 77,
    items: locker.map((over) => ({ ...row, ...over })),
  };
  return frame;
}

/** The first bid that the server's frame lists, which is a port house's, with other values. */
function bidRow(over: Json): Json {
  const listings = serverFrame()["listings"] as Json[];
  return { ...listings.find((row) => row["side"] === "bid" && row["is_personal"] === false)!, ...over };
}

const UNKNOWN: Json = {
  avg_cost_minor: null,
  avg_cost_text: null,
  total_cost_minor: null,
  total_cost_text: null,
  cost_source: "unknown",
};

function quote(port: string, over: Json): Json {
  return {
    venue: port,
    port_id: port,
    port_name: port,
    best_bid_minor: null,
    best_bid_qty: 0,
    bid_qty: 0,
    best_ask_minor: null,
    best_ask_qty: 0,
    ask_qty: 0,
    is_current_port: port === "ceres",
    ...over,
  };
}

describe("a cost that the server does not know (B-040)", () => {
  it("gives no profit, whatever the good and its stowage are", () => {
    const trade = decode(frameWith([{ good: "metal_ore", label: "metal ore", stowage: "stow.ore", ...UNKNOWN }]));
    const bid = { ...trade.bids[0]!, goodId: "metal_ore", unitPriceMinor: 7_000, quantity: 9, funded: true };
    expect(trade.stowage.cargoLines[0]).toMatchObject({ costSource: "unknown", avgCostMinor: null });
    expect(computeBidProfitPreview(bid, 3, trade.stowage)).toMatchObject({
      profitMinor: null,
      unitBasisMinor: null,
      label: "Cost unknown",
    });
    expect(matchesExchangeSearchAndFilter(bid, "", "profitable", trade.stowage, trade, "ceres")).toBe(false);

    const mined = decode(
      frameWith([{ good: "metal_ore", ...UNKNOWN, avg_cost_minor: 0, total_cost_minor: 0, cost_source: "mined" }]),
    );
    expect(computeBidProfitPreview(bid, 3, mined.stowage).profitMinor).toBeGreaterThan(0);
  });

  it("stays out of the profit on the whole hold, and says so", () => {
    const frame = frameWith([
      { good: "metals", qty: 3, avg_cost_minor: 20_000, total_cost_minor: 60_000, cost_source: "purchased" },
      { good: "volatiles", label: "water ice", qty: 5, ...UNKNOWN },
    ]);
    frame["market_bulletins"] = {
      by_good: {
        metals: [quote("stickney", { best_bid_minor: 28_000, best_bid_qty: 40, bid_qty: 40 })],
        volatiles: [quote("stickney", { best_bid_minor: 20_000, best_bid_qty: 40, bid_qty: 40 })],
      },
    };
    const trade = decode(frame);
    const summary = computeCargoPortfolioSummary(trade, trade.stowage);
    expect(summary.estimatedBestMarketValueMinor).toBe(3 * 28_000 + 5 * 20_000);
    expect(summary.estimatedNetPnlMinor).toBe(3 * 8_000);
    expect(summary.unknownCostLotCount).toBe(1);

    const net = estimateDestinationCargoNetPnl("stickney", trade.stowage, trade.marketBulletins)!;
    expect(net).toMatchObject({ hasBasis: true, hasUnknownCost: true, netPnlMinor: 3 * 8_000 });
    expect(formatCargoNetPnl(net)).toBe("+240cr over cost, some cost unknown, before fuel");
    expect(formatCargoNetPnl({ ...net, hasBasis: false })).toBe("cost unknown, before fuel");
    expect(formatCargoNetPnl({ ...net, netPnlMinor: -30_000, hasUnknownCost: false })).toBe("300cr under cost, before fuel");
  });
});

describe("a best price covers only the units at it (B-041)", () => {
  const frame = frameWith([]);
  frame["market_bulletins"] = {
    by_good: {
      structural_alloys: [
        quote("ceres", { best_ask_minor: 100, best_ask_qty: 1, ask_qty: 7_001 }),
        quote("stickney", { best_bid_minor: 52_000, best_bid_qty: 60, bid_qty: 90 }),
      ],
    },
  };
  const trade = decode(frame);

  it("reads the units at the best price from the server's row", () => {
    const real = decode(serverFrame());
    const rows = (serverFrame()["market_bulletins"] as { by_good: Record<string, Json[]> }).by_good;
    for (const [good, quotes] of Object.entries(real.marketBulletins!.byGood)) {
      expect(quotes.map((q) => [q.askQty, q.bidQty]), good).toEqual(
        rows[good]!.map((q) => [q["best_ask_qty"], q["best_bid_qty"]]),
      );
    }
  });

  it("prices one unit, not the port's stock", () => {
    const [row] = computeBulletinSpreadMatrix({ marketBulletins: trade.marketBulletins });
    expect(row).toMatchObject({ bookDepthQty: 1, estLoadProfitMinor: 51_900 });
  });

  it("gives a run that the chart does not show no net an hour, and lists it after those that have one", () => {
    const quote = (port: string, bid: number | null, ask: number | null) => ({
      venue: port, portId: port, portName: port, bestBidMinor: bid, bestBidText: null, bidQty: bid ? 20 : 0,
      bestAskMinor: ask, bestAskText: null, askQty: ask ? 20 : 0, isCurrentPort: port === "ceres",
    });
    const marketBulletins = {
      ...trade.marketBulletins!,
      byGood: {
        metals: [quote("ceres", null, 20_000), quote("stickney", 30_000, null)],
        instrument_boards: [quote("luna", null, 90_000), quote("titan", 150_000, null)],
      },
    };
    const matrix = (sortBy: "spread" | "net_per_hour", routes: boolean) =>
      computeBulletinSpreadMatrix({
        marketBulletins, currentVenue: "ceres", sortBy,
        passages: routes ? { port: "ceres", to: { stickney: { secs: 6 * 86_400, soloDays: 7, burnT: 18 } } } : null,
      });
    expect(matrix("net_per_hour", false).map((row) => row.netProfitPerHourMinor)).toEqual([null, null]);
    expect(matrix("net_per_hour", false)[0]!.goodSlug).toBe("instrument_boards");
    const [first, second] = matrix("net_per_hour", true);
    expect(first).toMatchObject({
      // The hours of the flight, and not the crew-days: those are the stores. A day of the game is a real hour.
      goodSlug: "metals", routeDays: 6, estTripCostMinor: 18 * 4_000 + 7 * 1_000, netProfitPerHourMinor: 100 * Math.round((2_000 - 790) / 6),
    });
    expect(second).toMatchObject({ goodSlug: "instrument_boards", routeDays: null, estTripCostMinor: null });
  });

  it("lists every buyer of a good together, the nearest first, and counts goods and not rows", () => {
    const quote = (port: string, bid: number | null, ask: number | null) => ({
      venue: port, portId: port, portName: port, bestBidMinor: bid, bestBidText: null, bidQty: bid ? 20 : 0,
      bestAskMinor: ask, bestAskText: null, askQty: ask ? 20 : 0, isCurrentPort: port === "ceres",
    });
    const marketBulletins = {
      ...trade.marketBulletins!,
      byGood: {
        metals: [quote("ceres", null, 20_000), quote("luna", 60_000, null), quote("deimos", 90_000, null), quote("stickney", 30_000, null)],
        volatiles: [quote("ceres", null, 5_000), quote("stickney", 21_000, null)],
      },
    };
    const passages = { port: "ceres", to: { stickney: { secs: 500_000, soloDays: 6, burnT: 73 }, luna: { secs: 400_000, soloDays: 5, burnT: 57 } } };
    const runs = computeBulletinSpreadMatrix({ marketBulletins, currentVenue: "ceres", passages });
    expect(runs.map((row) => [row.goodSlug, row.sellPortId])).toEqual([
      ["metals", "luna"], ["metals", "stickney"], ["metals", "deimos"], ["volatiles", "stickney"],
    ]);
    // A banner takes the run that earns the most, wherever it stands.
    expect(bestRun(runs)?.sellPortId).toBe("deimos");
    expect(bestRun([])).toBeNull();

    const asks = [["metals", 20_000], ["volatiles", 5_000]].map(([goodId, unitPriceMinor], at) => ({ listingId: at + 1, side: "ask", goodId, itemName: goodId, quantity: 20, unit: "t", unitPriceMinor, funded: true })) as never;
    const here = (maxResults: number) =>
      computeBulletinArbitrageOpportunities({ venue: "ceres", asks, marketBulletins, goodsById: buildFallbackGoodsTable(), stowage: { ...emptyStowageSnapshot(), cargoMaxKg: 100_000, cargoMaxL: 120_000 }, creditsMinor: 90_000_000, passages, maxResults });
    expect(here(1).map((run) => run.destPortId)).toEqual(["luna", "stickney", "deimos"]);
    expect(here(2)).toHaveLength(4);
    expect(bestLoad(here(1))?.destPortId).toBe("deimos");
    const ranked = rankCorridorTradeOpportunities({ venueId: "ceres", asks, marketBulletins, passages, creditsMinor: 90_000_000 }, 1);
    expect(ranked.map((run) => run.destPortId)).toEqual(["luna", "stickney", "deimos"]);
  });

  it("offers no loop and no cargo back over a leg that no ship clears for", () => {
    const quote = (port: string, bid: number | null, ask: number | null) => ({
      venue: port, portId: port, portName: port, bestBidMinor: bid, bestBidText: null, bidQty: bid ? 20 : 0,
      bestAskMinor: ask, bestAskText: null, askQty: ask ? 20 : 0, isCurrentPort: port === "ceres",
    });
    // Ceres clears for Luna, and Luna only for Titan and Deimos.
    const between = (far: string) => ({
      ...trade.marketBulletins!,
      byGood: {
        metals: [quote("ceres", null, 20_000), quote(far, 60_000, null)],
        structural_alloys: [quote(far, null, 30_000), quote("ceres", 90_000, null), quote("deimos", 40_000, null)],
      },
    });
    const board = (far: string) => {
      const marketBulletins = between(far);
      const asks = [{ listingId: 1, side: "ask", goodId: "metals", itemName: "metals", quantity: 20, unit: "t", unitPriceMinor: 20_000, funded: true }] as never;
      return {
        loops: computeBestRoundTripBulletinLoops(computeBulletinSpreadMatrix({ marketBulletins, currentVenue: "ceres" })).length,
        circuits: buildRoundTripCircuitPlan({ venueId: "ceres", asks, marketBulletins, creditsMinor: 90_000_000 }).length,
        back: evaluateDestinationBackhaulBrief(far, "ceres", { ...trade, marketBulletins }, null)?.bestBackhaul?.sellPortId,
      };
    };
    expect(board("stickney")).toEqual({ loops: 2, circuits: 1, back: "ceres" });
    expect(board("luna")).toEqual({ loops: 0, circuits: 0, back: "deimos" });
  });

  it("prices a cargo as posted at every port until a bulletin comes, and never beside one", () => {
    const ice = { ...emptyStowageSnapshot(), cargoLines: [{ good: "volatiles", label: "water ice", qty: 10 }] } as never;
    const gross = (port: string, bulletins: never | null) => estimateDestinationCargoPayout(port, ice, bulletins)?.estGrossMinor ?? 0;
    expect(["stickney", "luna", "deimos"].map((port) => gross(port, null))).toEqual(
      (["stickney", "luna", "deimos"] as const).map((port) => 10 * postedBid(port, "volatiles")!.price_minor),
    );
    const read = { ...trade.marketBulletins!, byGood: { volatiles: [{ venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 21_000, bidQty: 50 }] } } as never;
    expect([gross("stickney", read), gross("luna", read)]).toEqual([210_000, 0]);
  });

  it("has no posted price beside a bulletin that names no good", () => {
    const ice = { ...emptyStowageSnapshot(), cargoLines: [{ good: "volatiles", label: "water ice", qty: 10 }] } as never;
    expect(estimateDestinationCargoPayout("stickney", ice, null)).not.toBeNull();
    expect(estimateDestinationCargoPayout("stickney", ice, { ...trade.marketBulletins!, byGood: {} })).toBeNull();
  });

  it("knows the profit at the posted price until a bulletin comes, as it knows the payout", () => {
    const posted = postedBid("stickney", "volatiles")!;
    const held = decode(frameWith([{ good: "volatiles", label: "water ice", qty: posted.cap + 1, avg_cost_minor: 100, total_cost_minor: 100 * (posted.cap + 1), cost_source: "purchased" }]));
    const live = {
      ...trade.marketBulletins!,
      byGood: { volatiles: [{ venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: posted.price_minor, bidQty: posted.cap }] },
    } as never;
    const net = estimateDestinationCargoNetPnl("stickney", held.stowage, null)!;
    expect(net).toMatchObject({ hasBasis: true, matchedCostBasisMinor: 100 * posted.cap });
    expect(net.netPnlMinor).toBe(estimateDestinationCargoNetPnl("stickney", held.stowage, live)!.netPnlMinor);
  });

  it("sells no more of a plan's goods than it could buy at that price", () => {
    const filed = [
      step(1, "", buy("structural_alloys", 50), "ceres"),
      step(2, "", depart("stickney"), "ceres"),
      step(3, "", sell("structural_alloys", 50), "stickney"),
    ];
    expect(planProfit(filedPlan(filed).steps, trade, null)).toMatchObject({ spentMinor: 100, earnedMinor: 52_000 });
  });

  it("walks the asks for what an order leg spends, and the bid for what it earns", () => {
    const ask = decode(serverFrame()).asks[0]!;
    const asks = [
      { ...ask, goodId: "structural_alloys", unitPriceMinor: 100, quantity: 1 },
      { ...ask, goodId: "structural_alloys", unitPriceMinor: 45_000, quantity: 7_000 },
    ];
    const leg = evaluateSailingOrderLegPreview(
      "buy", "structural_alloys", "count", 70, null, "stickney", { ...trade, asks }, trade.stowage,
    )!;
    expect(leg.estTotalMinor).toBe(100 + 69 * 45_000);
    expect(leg.estTripProfitMinor).toBe(60 * 52_000 - (100 + 59 * 45_000));
  });

  it("counts what the credits buy down the asks, not at the cheapest price", () => {
    const ask = decode(serverFrame()).asks[0]!;
    const poor = {
      ...trade,
      creditsMinor: 1_000_000,
      asks: [
        { ...ask, goodId: "structural_alloys", unitPriceMinor: 45_000, quantity: 7_000 },
        { ...ask, goodId: "structural_alloys", unitPriceMinor: 100, quantity: 1 },
      ],
    };
    const leg = evaluateSailingOrderLegPreview(
      "buy", "structural_alloys", "count", 50, null, "stickney", poor, poor.stowage,
    )!;
    expect(leg).toMatchObject({ affordableQty: 23, shortCredits: true, recommendedClampQty: 23 });
    expect(evaluateHistoryLiveBookContext("structural_alloys", null, null, poor, poor.stowage)).toMatchObject({
      liveAskQty: 7_001,
      affordableBuyUnits: 23,
    });
  });

  describe("and one high bid for a unit never hides the port that takes the rest", () => {
    const cargo = frameWith([{ good: "structural_alloys", qty: 50, movable_qty: 50 }]);
    cargo["market_bulletins"] = {
      by_good: {
        structural_alloys: [
          quote("titan", { best_bid_minor: 77_000, best_bid_qty: 1, bid_qty: 721 }),
          quote("ceres", { best_bid_minor: 52_000, best_bid_qty: 400, bid_qty: 400, best_ask_minor: 20_000, best_ask_qty: 90 }),
          quote("stickney", { best_bid_minor: 51_000, best_bid_qty: 400, bid_qty: 400 }),
        ],
      },
    };
    const held = decode(cargo);

    it("in the value of the hold and of a works batch", () => {
      expect(computeCargoPortfolioSummary(held, held.stowage).estimatedBestMarketValueMinor).toBe(50 * 52_000);
      const recipe = { id: "structural_alloys", inputsSummary: "5 metals", outputSummary: "4 structural_alloys" };
      expect(evaluateWorksRecipeMargin(recipe, held, held.stowage)).toMatchObject({
        outputValueMinor: 4 * 52_000,
        bestSellPortName: "ceres",
      });
    });

    it("in the spreads", () => {
      const [row] = computeBulletinSpreadMatrix({ marketBulletins: held.marketBulletins });
      expect(row).toMatchObject({ sellPortId: "stickney", bookDepthQty: 90, estLoadProfitMinor: 90 * 31_000 });
      const lane = buildNpcHaulerCompetitionAdvisor(held).rows.find((r) => r.goodSlug === "structural_alloys")!;
      expect(lane).toMatchObject({ destPortId: "stickney", lotProfitMinor: lane.lotTonnes * 31_000 });
      expect(lane.lotTonnes).toBeGreaterThan(1);
    });

    it("in the spread matrix, and nor does one cheap unit on offer", () => {
      const cheap = quote("luna", { best_ask_minor: 100, best_ask_qty: 1, ask_qty: 1 });
      const bulletin = (cargo["market_bulletins"] as { by_good: Record<string, Json[]> }).by_good;
      const rows = [...bulletin["structural_alloys"]!, cheap];
      const trade = decode({ ...cargo, market_bulletins: { by_good: { structural_alloys: rows } } });
      trade.clearedVenues = ["stickney"];
      expect(buildCommoditySpreadMatrixAdvisor(trade).rows[0]).toMatchObject({
        cheapestAskPortId: "ceres",
        bestBidPortId: "stickney",
        executableUnits: 90,
        estExecutableProfitMinor: 90 * 31_000,
        plotSellCommand: "+ship/plan stickney",
      });
      // The server's own bulletin: Luna's alloys at 400 cr, and Ligeia Terminal's 760 cr for 720 t.
      const alloys = (from: PortTradeSnapshot) =>
        buildCommoditySpreadMatrixAdvisor(from).rows.find((r) => r.goodSlug === "structural_alloys");
      const real = decode(serverFrame());
      expect(alloys(real)).toMatchObject({ cheapestAskPortId: "luna", bestBidPortId: "titan", executableUnits: 100 });
      real.marketBulletins!.byGood["structural_alloys"]!.find((q) => q.portId === "titan")!.bidQty = 2;
      expect(alloys(real)).toMatchObject({ cheapestAskPortId: "luna", bestBidPortId: "ceres", executableUnits: 100 });
    });

    it("in the value of an orbital rock, which counts no more ore than a port wants", () => {
      const real = decode(serverFrame());
      const rock = {
        reserves: [
          { goodId: "strategic_ore", tonnes: 40 },
          { goodId: "carbon_ore", tonnes: 100 },
          { goodId: "gravel", tonnes: 9 },
        ],
      } as unknown as OrbitalRockAssay;
      const value = (): number =>
        evaluateOrbitalRockAssayValueMinor(rock, (good, tonnes) => bulletinSaleValueMinor(real, good, tonnes));
      // Stickney wants 12 t of strategic ore at 700 cr, and Ligeia Terminal pays 55 cr for 120 t of carbon ore.
      expect(value()).toBe(12 * 70_000 + 100 * 5_500);
      const ore = real.marketBulletins!.byGood["strategic_ore"]!;
      ore.push({ ...ore[0]!, portId: "luna", portName: "luna", bestBidMinor: 500_000, bidQty: 1 });
      expect(value()).toBe(12 * 70_000 + 100 * 5_500);
    });

    it("on the ground chart and the cluster planner, against the server's own bulletin", () => {
      const real = decode(serverFrame());
      const { bestOverall } = evaluateGroundChartSites(
        [{ letter: "A", best: "carbon, rich", best_line: "", passage: "", here: false } as never],
        "carbon",
        real,
        real.stowage,
      );
      // Stickney pays 60 cr for 20 t of carbon ore, and Ligeia Terminal 55 cr for 120 t.
      expect(bestOverall).toMatchObject({ bestPortLabel: "Ligeia Terminal", estHoldGrossMinor: 100 * 5_500 });
      const small = { ...real, marketBulletins: held.marketBulletins };
      small.marketBulletins!.byGood["metal_ore"] = small.marketBulletins!.byGood["structural_alloys"]!;
      const row = buildOrbitalClusterMiningPlanner(small).rows.find((r) => r.bestOreSlug === "metal_ore")!;
      expect(row.fullHoldGrossMinor).toBeGreaterThan(77_000);
    });
  });
});

describe("sales and deliveries take from where the server takes them (B-042)", () => {
  const PLANT = "tacsim.part.plant.light_mk1";
  const HOUSE = { id: 134, good: "metals", available_qty: 9, unit_price_minor: 20_000 };
  const PLAYER = { ...HOUSE, is_personal: true };

  /** `hold` and `locker` are lots in the shape of the server's rows, and `bid` is one of its bids. */
  function desk(hold: Json[], locker: Json[], bid: Json, ship: Json | null = {}): PortTradeSnapshot {
    const frame = frameWith(hold, locker);
    frame["listings"] = [bidRow(bid)];
    frame["ship"] = ship && { ...(frame["ship"] as Json), ...ship };
    return decode(frame);
  }
  const metals = (qty: number, loose = qty): Json[] => (qty > 0 ? [{ good: "metals", qty, movable_qty: loose }] : []);
  const signal = (trade: PortTradeSnapshot) => {
    return buildHistoryPriceSignalAdvisor(historyOf("metals", [[null, 100], [null, 100]], { venue: trade.venueId }), trade);
  };

  it("loads the locker's goods for a port house, which buys from a docked hold only", () => {
    const trade = desk(metals(0), metals(5), HOUSE);
    const load = `@inv/move 77/metals:5=${trade.stowage.vaultId}`;
    expect(buildCargoLiquidationPlan(trade).rows[0]).toMatchObject({
      sellLocalCommand: null,
      sellLockerCommand: null,
      loadLockerQty: 5,
      loadLockerCommand: load,
    });
    expect(signal(trade)).toMatchObject({ sellPeakCommand: null, sellLockerCommand: null, loadLockerCommand: load });
    expect(signal(trade).advisoryNote).toContain("load 5 unit(s) from the locker into the hold, then sell them");

    const both = desk(metals(6), metals(5), HOUSE);
    expect(buildCargoLiquidationPlan(both).rows[0]).toMatchObject({
      sellLocalCommand: "+market/sell 134=6",
      loadLockerQty: 3,
    });
  });

  it("names the locker as the source for a player's own bid", () => {
    const trade = desk(metals(2), metals(5), PLAYER);
    const sale = {
      sellLockerCommand: "+market/sell 134=5 from=77",
      loadLockerCommand: null,
    };
    expect(buildCargoLiquidationPlan(trade).rows[0]).toMatchObject({ sellLocalCommand: "+market/sell 134=2", ...sale });
    expect(signal(trade)).toMatchObject({ sellPeakCommand: "+market/sell 134=2", ...sale });
  });

  it("sells loose goods and one part at a time, and no sealed lot", () => {
    const sealed = desk(metals(7, 5), [], HOUSE);
    expect(buildCargoLiquidationPlan(sealed).rows[0]!.sellLocalCommand).toBe("+market/sell 134=5");
    expect(signal(sealed).sellPeakCommand).toBe("+market/sell 134=5");
    expect(computeSellableCargoOffers(sealed.bids, sealed.stowage)[0]).toMatchObject({ sellQty: 5, sellAll: false });
    // Goods that are sold and have not left yet are not for sale again, and the server names the bid for the rest.
    const [line] = sealed.stowage.cargoLines;
    const offered = (over: object) => computeSellableCargoOffers(sealed.bids, { ...sealed.stowage, cargoLines: [{ ...line!, ...over }] });
    expect(offered({ handingOverQty: 5 })).toEqual([]);
    expect(offered({ bidHere: { listingId: 134, unitPriceMinor: 1, priceText: "", qty: 5 } })).toHaveLength(1);
    expect(offered({ bidHere: { listingId: 9, unitPriceMinor: 1, priceText: "", qty: 5 } })).toEqual([]);
    expect(offered({ bidHere: null })).toEqual([]);
    const parts = desk([{ good: PLANT, qty: 4, movable_qty: 0 }], [], { ...HOUSE, good: PLANT });
    expect(buildCargoLiquidationPlan(parts).rows[0]!.sellLocalCommand).toBe("+market/sell 134=1");
    expect(computeSellableCargoOffers(parts.bids, parts.stowage)[0]).toMatchObject({ sellQty: 1, sellAll: false });
  });

  it("sells nothing from the hold of a ship that is not here", () => {
    for (const ship of [{ docked: false, port: null }, { docked: true, port: "stickney_port" }]) {
      expect(buildCargoLiquidationPlan(desk(metals(5), metals(5), HOUSE, ship)).rows[0]).toMatchObject({
        sellLocalCommand: null,
        loadLockerCommand: null,
      });
    }
  });

  it("a haul ships the locker's loose goods, not its sealed lots", () => {
    const trade = desk(metals(9), metals(10, 5), HOUSE);
    expect(evaluateHaulPostReadiness(10, "metals", "luna", 100, trade, trade.stowage)).toMatchObject({
      lockerQty: 5,
      isReady: false,
      quickFixCommand: `@inv/move ${trade.stowage.vaultId}/metals:5=77`,
    });
  });
});

describe("a zero balance is a balance (B-043)", () => {
  const trade = (creditsMinor: number, hasCreditBalance = true): TradeAnalyzerSnapshotLike => ({
    venueId: "ceres",
    creditsMinor,
    hasCreditBalance,
    asks: [{ listingId: 9, goodId: "metals", quantity: 40, unitPriceMinor: 20_000 }],
    stowage: { cargoKg: 0, cargoMaxKg: 100_000, cargoL: 0, cargoMaxL: 120_000 },
    marketBulletins: {
      byGood: {
        metals: [
          { venue: "stickney", portId: "stickney", portName: "Stickney", bestBidMinor: 28_000, bidQty: 40, bestAskMinor: null, askQty: 0, isCurrentPort: false },
        ],
      },
    },
  });
  const loads = (t: TradeAnalyzerSnapshotLike): number[] => [
    buildOptimalCargoMixPlan(t, "stickney").allocations[0]?.allocatedQty ?? 0,
    rankCorridorTradeOpportunities(t)[0]?.recommendedQty ?? 0,
    buildRoundTripCircuitPlan(t)[0]?.outbound.recommendedQty ?? 0,
  ];

  it("buys nothing with no credits, and what the credits cover with some", () => {
    expect(loads(trade(0))).toEqual([0, 0, 0]);
    expect(loads(trade(1_000))).toEqual([0, 0, 0]);
    expect(loads(trade(60_000))).toEqual([3, 3, 3]);
  });

  it("stops when the plan has spent the last credit", () => {
    const t = trade(40_000);
    const two: TradeAnalyzerSnapshotLike = {
      ...t,
      asks: [
        { listingId: 9, goodId: "metals", quantity: 2, unitPriceMinor: 20_000 },
        { listingId: 10, goodId: "volatiles", quantity: 40, unitPriceMinor: 10_000 },
      ],
      marketBulletins: {
        byGood: {
          ...t.marketBulletins!.byGood,
          volatiles: [{ ...t.marketBulletins!.byGood!["metals"]![0]!, bestBidMinor: 11_000 }],
        },
      },
    };
    expect(buildOptimalCargoMixPlan(two, "stickney").totalSpendMinor).toBe(40_000);
  });

  it("limits nothing while the server has sent no balance", () => {
    expect(loads(trade(0, false))).toEqual([40, 40, 40]);
  });

  it("stacks no job whose bond the player cannot pay", () => {
    const jobs = jobFacts({ rows: [haulRow({ good: "metals", massKg: 10_000, volumeL: 4_000, bondMinor: 5_000 })] });
    expect(buildJobAndTradeStackPlan(jobs, trade(0), "stickney").matchedJobCount).toBe(0);
    expect(buildJobAndTradeStackPlan(jobs, trade(5_000), "stickney").matchedJobCount).toBe(1);
  });
});

describe("an option that is not one word (B-061)", () => {
  const lot = "lot#0123456789abcdef";
  const escort = { mode: "haul" as const, haulJobId: "42", feeCredits: 100, commit: true };

  it("builds no command, and says why", () => {
    expect(formatHaulPostCommand(5, "metals", "luna", 100, true, { asOrg: "Vesta Carrying" })).toBeNull();
    expect(formatHaulPostCommand(5, "metals", "luna", 100, true, { asOrg: "vcc", intoOrg: "Vesta Carrying" })).toBeNull();
    expect(formatEscortPostByModeCommand({ ...escort, asOrg: "Vesta Carrying" })).toBeNull();
    expect(formatPersonalPostCommand(lot, 5, 0, null, "Vesta Carrying")).toBeNull();
    expect(formatPersonalPostCommand(lot, 5, 0, "Two Words")).toBeNull();
    expect(formatPersonalBidCommand("metals", 1, 5, 77, 0, "Two Words")).toBeNull();
    expect(optionWordProblem(["As org", "Vesta Carrying", ORG_WORD_HINT])).toBe(
      "As org takes one word: the organization's alias or its #id.",
    );
    expect(optionWordProblem(["As org", " org:vcc ", ORG_WORD_HINT], ["To", "", "x"])).toBeNull();
  });

  it("sends an organization by name, by org: and by id", () => {
    for (const org of ["vcc", "org:vcc", "#12"]) {
      expect(formatHaulPostCommand(5, "metals", "luna", 100, true, { asOrg: org })).toContain(` as=${org} go`);
      expect(formatEscortPostByModeCommand({ ...escort, asOrg: org })).toContain(` as=${org} go`);
    }
  });
});

it("a works batch is worth what the port buys of it (B-072)", () => {
  // The server's own row: a filled bid stays on the board, unfunded.
  const mg = (available: number) => {
    const frame = serverFrame();
    frame["listings"] = [
      bidRow({
        id: 9,
        good: "tacsim.part.weapon.mg_coax",
        unit_price_minor: 150_000,
        available_qty: available,
        funded: available > 0,
      }),
    ];
    return buildGroundWeaponMountCraftAdvisor(decode(frame));
  };
  const row = (quantity: number) => mg(quantity).rows.find((r) => r.recipeId === "mount_mg")!;
  expect(row(0)).toMatchObject({ buybackUnitMinor: 150_000, sellableQty: 0, batchBuybackMinor: 0 });
  expect(mg(0).topPerWuRecipeId).not.toBe("mount_mg");
  const unread = buildGroundWeaponMountCraftAdvisor({ bids: [] }).rows.find((r) => r.recipeId === "mount_mg")!;
  expect(unread).toMatchObject({ sellableQty: 4, batchBuybackMinor: 600_000 });
  expect(row(4)).toMatchObject({ outputQty: 10, sellableQty: 4, batchBuybackMinor: 600_000 });
  expect(row(1)).toMatchObject({ sellableQty: 1, batchBuybackMinor: 150_000 });
  expect(mg(1).topPerWuRecipeId).not.toBe("mount_mg");
  expect(mg(4).advisoryNote).toContain("a port buys up to 4, refills 1 per IC day");
});

describe("what the cargo is worth", () => {
  it("adds the hold and the locker, and counts goods that only another port buys (B-084)", () => {
    const trade: TradeAnalyzerSnapshotLike = {
      venueId: "ceres",
      creditsMinor: 2_500_000,
      bids: [{ listingId: 1, goodId: "volatiles", quantity: 90, unitPriceMinor: 10_000, funded: true }],
      stowage: { cargoLines: [{ good: "metals", qty: 100 }] },
      locker: { open: true, items: [{ good: "volatiles", qty: 20 }] },
      marketBulletins: {
        byGood: {
          metals: [
            { venue: "stickney", portId: "stickney", portName: "Stickney", bestBidMinor: 28_000, bidQty: 100, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    };
    const plan = buildCargoLiquidationPlan(trade);
    const worth = buildNetWorthAllocationAdvisor(trade, plan, buildLockerEconomicsAdvisor(trade, plan));
    expect(worth.holdCargoMinor).toBe(2_800_000);
    expect(worth.lockerCargoMinor).toBe(200_000);
    expect(worth.liquidityPct).toBe(45);
  });

  it("walks down the bids and names what stays unsold (B-085)", () => {
    const plan = buildCargoLiquidationPlan({
      venueId: "ceres",
      hullDocked: true,
      hullPort: "ceres_port",
      bids: [
        { listingId: 2, goodId: "strategic_ore", quantity: 8, unitPriceMinor: 50_000, funded: true },
        { listingId: 1, goodId: "strategic_ore", quantity: 12, unitPriceMinor: 60_000, funded: true },
        { listingId: 3, goodId: "strategic_ore", quantity: 80, unitPriceMinor: 90_000, funded: false },
      ],
      stowage: { cargoLines: [{ good: "strategic_ore", qty: 100, movableQty: 100 }] },
      marketBulletins: {
        byGood: {
          strategic_ore: [
            { venue: "stickney", portId: "stickney", portName: "Stickney", bestBidMinor: 70_000, bidQty: 12, bestAskMinor: null, askQty: 0, isCurrentPort: false },
          ],
        },
      },
    });
    expect(plan.rows[0]).toMatchObject({
      localValueMinor: 12 * 60_000 + 8 * 50_000,
      localUnsoldQty: 80,
      localSellQty: 12,
      remoteValueMinor: 12 * 70_000,
      remoteUnsoldQty: 88,
      bestAction: "sell_local",
    });
  });

  it("values a refined batch at what its buyer wants (B-085)", () => {
    const plan = buildCargoLiquidationPlan({
      venueId: "ceres",
      bids: [
        { listingId: 1, goodId: "metals", quantity: 2, unitPriceMinor: 28_000, funded: true },
        { listingId: 2, goodId: "metal_ore", quantity: 240, unitPriceMinor: 7_000, funded: true },
      ],
      stowage: { cargoLines: [{ good: "metal_ore", qty: 20 }] },
    });
    expect(plan.rows[0]).toMatchObject({ refinedValueMinor: 2 * 28_000, bestAction: "sell_local" });
  });
});

it("the debt list already holds the locker's rent (B-087)", () => {
  const trade: TradeAnalyzerSnapshotLike = { creditsMinor: 30_000, locker: { open: true, arrearsMinor: 20_000 } };
  const debts = debtsOf({ id: 3, amount_minor: 20_000, amount_text: "200.00cr" });
  expect(buildDebtSolvencyPlan(debts, trade)).toMatchObject({ totalObligationsMinor: 20_000, canClearAllNow: true });
  expect(buildDebtSolvencyPlan(null, trade)).toMatchObject({ totalObligationsMinor: 20_000, lockerArrearsMinor: 20_000 });
  // Nobody is free of debt before the list is read, nor when it does not say how much one is.
  expect(buildDebtSolvencyPlan(null, {})).toMatchObject({ status: "unread", statusLabel: "Not Read" });
  expect(buildDebtSolvencyPlan([], {})).toMatchObject({ status: "debt_free" });
  const unsaid = debtsOf({ amount_minor: undefined, amount_text: undefined });
  expect(buildDebtSolvencyPlan(unsaid, {})).toMatchObject({ statusLabel: "Amount Unknown", canClearAllNow: false });
});

it("stow all and load all take loose goods only (B-223)", () => {
  const trade = decode(
    frameWith(
      [
        { good: "tacsim.part.plant.light_mk1", qty: 1, movable_qty: 0, total_mass_kg: 300, total_volume_l: 100 },
        { good: "metals", qty: 5, movable_qty: 2, total_mass_kg: 5_000, total_volume_l: 2_000 },
      ],
      [{ good: "volatiles", qty: 4, movable_qty: 3, total_mass_kg: 4_000, total_volume_l: 4_000 }],
    ),
  );
  const st: StowageSnapshot = trade.stowage;
  const plan = planPortLockerBulkMoves(st, trade.locker, st.cargoLines, trade.locker!.items);
  expect(plan.stowCommands).toEqual([`@inv/move ${st.vaultId}/metals:2=77`]);
  expect(plan.loadCommands).toEqual([`@inv/move 77/volatiles:3=${st.vaultId}`]);
});
