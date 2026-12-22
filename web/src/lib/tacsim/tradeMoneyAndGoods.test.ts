// The trade desks price what a buyer wants, spend what the player has, and take goods from where the
// server takes them (review 53a). The rows are read from the frame that the server writes.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

import {
  buildCargoLiquidationPlan,
  buildDebtSolvencyPlan,
  buildGroundWeaponMountCraftAdvisor,
  buildHistoryPriceSignalAdvisor,
  buildIndustryQueueTracker,
  buildJobAndTradeStackPlan,
  buildLockerEconomicsAdvisor,
  buildNetWorthAllocationAdvisor,
  buildOptimalCargoMixPlan,
  buildRoundTripCircuitPlan,
  formatEscortAcceptCommand,
  formatEscortPostByModeCommand,
  formatHaulAcceptCommand,
  formatHaulPostCommand,
  formatPersonalBidCommand,
  formatPersonalPostCommand,
  optionWordProblem,
  ORG_WORD_HINT,
  rankCorridorTradeOpportunities,
  type TradeAnalyzerSnapshotLike,
} from "./economy";
import type { StowageSnapshot } from "./spatial";
import {
  computeBidProfitPreview,
  computeBulletinSpreadMatrix,
  computeCargoPortfolioSummary,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  estimateDestinationCargoNetPnl,
  evaluateSailingOrderLegPreview,
  evaluateSailingPlanPnl,
  formatCargoNetPnl,
  matchesExchangeSearchAndFilter,
  planPortLockerBulkMoves,
  type PortTradeSnapshot,
} from "./trade";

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
    expect(formatCargoNetPnl(net)).toBe("+240cr net, some cost unknown");
    expect(formatCargoNetPnl({ ...net, hasBasis: false })).toBe("cost unknown");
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

  it("sells no more of a plan's goods than it could buy at that price", () => {
    const plan = evaluateSailingPlanPnl(
      [
        { summary: "buy structural_alloys, 50 t", portLabel: "ceres" },
        { summary: "depart for stickney now" },
        { summary: "sell structural_alloys, 50 t" },
      ],
      trade,
      null,
    );
    expect(plan).toMatchObject({ estBuyOutlayMinor: 100, estSellRevenueMinor: 52_000 });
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
});

describe("sales and deliveries take from the hold (B-042)", () => {
  const bids = [{ listingId: 134, goodId: "metals", quantity: 9, unitPriceMinor: 20_000, funded: true }];
  const trade = (hold: number, locker: number): TradeAnalyzerSnapshotLike => ({
    venueId: "ceres",
    bids,
    stowage: {
      vaultId: 41,
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      cargoLines: hold > 0 ? [{ good: "metals", qty: hold }] : [],
    },
    locker: {
      open: true,
      vaultId: 77,
      items: [{ good: "metals", qty: locker, movableQty: locker, unitMassKg: 1_000, unitVolumeL: 400 }],
    },
  });

  it("sells the hold's stock, and the locker's only by name", () => {
    expect(buildCargoLiquidationPlan(trade(0, 5)).rows[0]).toMatchObject({
      sellLocalCommand: null,
      sellLockerCommand: "+market/sell 134=5 from=77",
    });
    expect(buildCargoLiquidationPlan(trade(2, 5)).rows[0]).toMatchObject({
      sellLocalCommand: "+market/sell 134=2",
      sellLockerCommand: "+market/sell 134=5 from=77",
    });
    const week = { week: "w1", askMajor: null, bidMajor: 1 };
    const signal = buildHistoryPriceSignalAdvisor(
      { goodLabel: "metals", rowsNewestFirst: [week, week], askAvgMajor: null, bidAvgMajor: 100 } as never,
      trade(2, 5),
    );
    expect(signal).toMatchObject({
      sellPeakCommand: "+market/sell 134=2",
      sellLockerCommand: "+market/sell 134=5 from=77",
    });
  });

  it("delivers what the hold carries, and offers to load the rest", () => {
    const order = {
      orderId: "12",
      facility: "works" as const,
      recipe: "structural_alloys",
      quantity: 1,
      stateText: "needs bill",
      phase: "needs_bill" as const,
      progressDone: null,
      progressTotal: null,
      buyCommand: "+works/buy 12",
      collectCommand: "+works/collect 12",
      cancelCommand: "+works/cancel 12",
      shortfalls: [{ goodSlug: "metals", requiredQty: 5 }],
    };
    const none = buildIndustryQueueTracker([order], trade(0, 5));
    expect(none.orders[0]).toMatchObject({
      canDeliverFromHold: false,
      deliverCommand: null,
      loadFromLockerCommand: "@inv/move 77/metals:5=41",
    });
    expect(none.priorityActionCommand).toBe("@inv/move 77/metals:5=41");
    const some = buildIndustryQueueTracker([order], trade(2, 5));
    expect(some.orders[0]).toMatchObject({
      deliverCommand: "+works/deliver 12=metals 2",
      loadFromLockerCommand: "@inv/move 77/metals:3=41",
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
    const job = {
      id: "1", kind: "Haul", subject: "10 t to stickney", payText: "100.00cr", bondText: "50.00cr",
      termText: "", poster: "", takeCommand: "", primaryLabel: "", primaryCommand: "", previewCommand: null,
    };
    expect(buildJobAndTradeStackPlan([job], trade(0), "stickney").matchedJobCount).toBe(0);
    expect(buildJobAndTradeStackPlan([job], trade(5_000), "stickney").matchedJobCount).toBe(1);
  });
});

describe("an option that is not one word (B-061)", () => {
  const lot = "lot#0123456789abcdef";
  const escort = { mode: "haul" as const, haulJobId: "42", feeCredits: 100, commit: true };

  it("builds no command, and says why", () => {
    expect(formatHaulPostCommand(5, "metals", "luna", 100, true, { asOrg: "Vesta Carrying" })).toBeNull();
    expect(formatHaulPostCommand(5, "metals", "luna", 100, true, { asOrg: "vcc", intoOrg: "Vesta Carrying" })).toBeNull();
    expect(formatHaulAcceptCommand("7", true, "Vesta Carrying")).toBeNull();
    expect(formatEscortPostByModeCommand({ ...escort, asOrg: "Vesta Carrying" })).toBeNull();
    expect(formatEscortAcceptCommand("7", "#12", true, "Vesta Carrying")).toBeNull();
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
  const mg = (quantity: number) =>
    buildGroundWeaponMountCraftAdvisor({
      bids: [{ listingId: 1, goodId: "tacsim.part.weapon.mg_coax", quantity, unitPriceMinor: 150_000, funded: true }],
    });
  const row = (quantity: number) => mg(quantity).rows.find((r) => r.recipeId === "mount_mg")!;
  expect(row(4)).toMatchObject({ outputQty: 10, sellableQty: 4, batchBuybackMinor: 600_000 });
  expect(row(1)).toMatchObject({ sellableQty: 1, batchBuybackMinor: 150_000 });
  expect(mg(1).bestProfitPerWuRecipeId).not.toBe("mount_mg");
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
      bids: [
        { listingId: 2, goodId: "strategic_ore", quantity: 8, unitPriceMinor: 50_000, funded: true },
        { listingId: 1, goodId: "strategic_ore", quantity: 12, unitPriceMinor: 60_000, funded: true },
        { listingId: 3, goodId: "strategic_ore", quantity: 80, unitPriceMinor: 90_000, funded: false },
      ],
      stowage: { cargoLines: [{ good: "strategic_ore", qty: 100 }] },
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
  const debts = [
    { id: "L", amountText: "200.00cr", creditor: "Ceres port locker", state: "due" as const, payCommand: "+debts/pay L" },
  ];
  expect(buildDebtSolvencyPlan(debts, trade)).toMatchObject({ totalObligationsMinor: 20_000, canClearAllNow: true });
  expect(buildDebtSolvencyPlan(null, trade)).toMatchObject({ totalObligationsMinor: 20_000, lockerArrearsMinor: 20_000 });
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
