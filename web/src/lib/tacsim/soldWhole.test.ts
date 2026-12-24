/** No planner asks for a part of a lot that the server sells only whole, however cheap it is (53a B-473). */
import { describe, expect, it } from "vitest";
import { bayJob, bayOf, historyOf } from "../fixtures/heldFeeds";
import {
  buildBayRefitPartsPlan,
  buildCrewPayrollBurnAdvisor,
  buildFieldRepairBalePlanner,
  buildHistoryPriceSignalAdvisor,
  buildMunitionsRestockPlan,
  buildOptimalCargoMixPlan,
  buildRecipeProcurementPlan,
  buildRoundTripCircuitPlan,
  buildTriangleTradeLoopPlan,
  rankCorridorTradeOpportunities,
  type TradeAnalyzerSnapshotLike,
} from "./economy";

const lot = (listingId: number, goodId: string, unitPriceMinor: number, quantity: number, soldWhole = false) => ({
  listingId, goodId, itemName: goodId, unitPriceMinor, quantity, funded: true, soldWhole,
});
const IN_PARTS = [
  lot(1, "metals", 15_000, 80), lot(2, "structural_alloys", 38_000, 60), lot(3, "industrial_parts", 45_000, 60), lot(4, "instrument_boards", 90_000, 60),
  lot(5, "provisions", 1_000, 100), lot(6, "tacsim.part.sensor.thermal_mk1", 1_800_000, 4), lot(7, "ammo_he_105", 15_000, 40),
];
const quote = (portId: string, bestBidMinor: number | null, bestAskMinor: number | null) => ({
  venue: portId, portId, portName: portId, bestBidMinor, bidQty: bestBidMinor ? 80 : 0, bestAskMinor, askQty: bestAskMinor ? 80 : 0, isCurrentPort: false,
});
const tradeWith = (asks: ReturnType<typeof lot>[]): TradeAnalyzerSnapshotLike => ({
  venueId: "ceres", clearedVenues: ["stickney", "luna"], portName: "Ceres Freeport", creditsMinor: 90_000_000, asks,
  bids: [{ goodId: "instrument_boards", itemName: "boards", quantity: 40, unitPriceMinor: 120_000, funded: true }],
  stowage: { cargoKg: 0, cargoMaxKg: 100_000, cargoL: 0, cargoMaxL: 120_000, provisionsCrewDays: 4, cargoLines: [] },
  marketBulletins: {
    byGood: {
      metals: [quote("stickney", 26_000, null)],
      structural_alloys: [quote("stickney", null, 35_000), quote("luna", 50_000, null)],
      instrument_boards: [quote("luna", null, 80_000)],
    },
  },
}) as TradeAnalyzerSnapshotLike;

const bay = bayOf(
  { components: [{ component: "thermal_sensor", part: { good: "tacsim.part.sensor.thermal_mk1" } }] },
  bayJob("replace:thermal_sensor", 400),
  bayJob("rearm:cannon_105", 6, { job: { kind: "rearm", good: "ammo_he_105", rounds: 25, units: 25 } }),
);
const cheapNow = historyOf("metals", [[190, 170], [200, 180], [210, 190]]);
const plans: [string, (trade: TradeAnalyzerSnapshotLike) => unknown][] = [
  ["a recipe", (trade) => buildRecipeProcurementPlan(trade, "tv_prospector", 1)],
  ["parts for the bay", (trade) => buildBayRefitPartsPlan(trade, bay, 16)],
  ["rounds", (trade) => buildMunitionsRestockPlan(trade, bay)],
  ["a mix of cargo", (trade) => buildOptimalCargoMixPlan(trade, "stickney")],
  ["a round trip", (trade) => buildRoundTripCircuitPlan(trade, null, 5)],
  ["a triangle", (trade) => buildTriangleTradeLoopPlan(trade, null, 4)],
  ["stores for the crew", (trade) => buildCrewPayrollBurnAdvisor({ crewCount: 1, dailyWageMinor: 20_000, passengers: [] }, trade)],
  ["spares", (trade) => buildFieldRepairBalePlanner(bay, trade)],
];

describe("a lot that is sold whole", () => {
  const whole = IN_PARTS.map((ask) => lot(ask.listingId + 100, ask.goodId, 1, 500, true));
  it.each(plans)("is no part of the plan for %s", (_, plan) => {
    const without = JSON.stringify(plan(tradeWith(IN_PARTS)));
    expect(without).toMatch(/\+market\/quote [1-7]=\d+/);
    expect(JSON.stringify(plan(tradeWith([...whole, ...IN_PARTS])))).toBe(without);
  });

  it("is no part of the corridors that pay, nor of a price that looks low", () => {
    const both = tradeWith([...whole, ...IN_PARTS]);
    expect(rankCorridorTradeOpportunities(both)).toEqual(rankCorridorTradeOpportunities(tradeWith(IN_PARTS)));
    const signal = buildHistoryPriceSignalAdvisor(cheapNow, both);
    expect(signal.buyDipQuoteCommand).toMatch(/^\+market\/quote 1=\d+$/);
  });

  it("can be quoted when it is one unit", () => {
    const one = tradeWith([lot(9, "tacsim.part.sensor.thermal_mk1", 5_000, 1, true)]);
    expect(JSON.stringify(buildBayRefitPartsPlan(one, bay, 16))).toContain("+market/quote 9=1");
  });
});
