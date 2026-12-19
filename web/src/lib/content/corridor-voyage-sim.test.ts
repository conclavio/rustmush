import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { simulateCorridorVoyages } from "./corridor-voyage-sim";

function makeCorridorDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.lane.ceres_phobos", version: 1 },
    entries: {
      ceres_port: {
        kind: "port",
        def: {
          venue: "Ceres Freeport",
          location: "ceres",
          vendors: [
            {
              asks: [
                { good: "metals", price_major: 200 },
                { good: "ice_ore", price_major: 40 },
                { good: "strategic_ore", price_major: 200 },
              ],
              bids: [],
            },
          ],
        },
      },
      stickney_port: {
        kind: "port",
        def: {
          venue: "Stickney Yards",
          location: "stickney",
          vendors: [
            {
              asks: [],
              bids: [
                { good: "metals", price_major: 260 },
                { good: "ice_ore", price_major: 95 },
                { good: "strategic_ore", price_major: 1500 },
              ],
            },
          ],
        },
      },
      "route.ceres_stickney": {
        kind: "route",
        def: {
          from: "ceres",
          to: "stickney",
          duration_days: 4,
          hazard: 2,
        },
      },
    },
  };
}

describe("corridor-voyage-sim", () => {
  it("computes Dijkstra voyage days, net profit after operating cost, and flags dominant trade outliers", () => {
    const goods = [
      { id: "metals", label: "Metals", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "ice_ore", label: "Ice Ore", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "strategic_ore", label: "Strategic Ore", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
    ];
    const drayRep = simulateCorridorVoyages(makeCorridorDoc(), goods, "dray");
    expect(drayRep.legs).toHaveLength(3);
    expect(drayRep.bestLeg?.goodId).toBe("strategic_ore");
    expect(drayRep.bestLeg?.effectiveDays).toBe(4);
    // 100 units * (1500 - 200) = 130,000 gross - (4 * 800) = 126,800 net => 31,700 cr/day
    expect(drayRep.bestLeg?.netProfitCr).toBe(126800);
    expect(drayRep.outlierCount).toBe(1);
    expect(drayRep.warnings[0]).toContain("Dominant trade outlier");

    const fastRep = simulateCorridorVoyages(makeCorridorDoc(), goods, "dray_p");
    expect(fastRep.bestLeg?.effectiveDays).toBeLessThan(drayRep.bestLeg!.effectiveDays);
    expect(fastRep.bestLeg?.unitsLoaded).toBe(86);
  });
});
