import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  buildFleetTradeAssignmentMatrix,
  simulateCorridorVoyages,
} from "./corridor-voyage-sim";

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
          legs: [{ to: "stickney", base_s: 345600, hazard: 2 }],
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

  it("parses shipped legs[].base_s, hazard, interdiction, directed routes, stowage holds, and thin bids", () => {
    const shippedStyleDoc: JsonValue = {
      manifest: { id: "tacsim.lane.ceres_phobos", version: 55 },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            venue: "ceres",
            location: "ceres_freeport",
            vendors: [
              {
                stock: [{ good: "metal_ore", qty: 500 }],
                asks: [{ good: "metal_ore", price_major: 60 }],
                bids: [{ good: "structural_alloys", price_major: 520, intake: 40 }],
              },
            ],
          },
        },
        stickney_port: {
          kind: "port",
          def: {
            venue: "stickney",
            location: "stickney_yards",
            vendors: [
              {
                stock: [{ good: "structural_alloys", qty: 7000 }],
                asks: [{ good: "structural_alloys", price_major: 450 }],
                bids: [{ good: "metal_ore", price_major: 160, intake: 240 }],
              },
            ],
          },
        },
        ceres_stickney: {
          kind: "route",
          def: {
            from: "ceres_freeport",
            to: "stickney_yards",
            legs: [
              { to: "kirkwood_depot", base_s: 86400, hazard: 4, interdiction: 3 },
              { to: "stickney_yards", base_s: 777600 },
            ],
          },
        },
      },
    };
    const goods = [
      { id: "metal_ore", label: "Metal Ore", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "structural_alloys", label: "Structural Alloys", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
    ];

    const drayRep = simulateCorridorVoyages(shippedStyleDoc, goods, "dray");
    const oreLeg = drayRep.legs.find((l) => l.goodId === "metal_ore");
    const alloyLeg = drayRep.legs.find((l) => l.goodId === "structural_alloys");

    // 86400 + 777600 = 864000s = 10 days; hazard 4, interdiction 3
    expect(oreLeg?.effectiveDays).toBe(10);
    expect(oreLeg?.cumulativeHazard).toBe(4);
    expect(oreLeg?.cumulativeInterdiction).toBe(3);
    expect(oreLeg?.stowageIncompatible).toBe(true);
    expect(oreLeg?.usedReverseFallback).toBe(false);
    expect(drayRep.incompatibleLegCount).toBe(1);

    // Reverse leg stickney -> ceres has no directed route, so fallback is flagged + thin bid (40 < 100) capped at 40 units
    expect(alloyLeg?.usedReverseFallback).toBe(true);
    expect(alloyLeg?.thinMarket).toBe(true);
    expect(alloyLeg?.unitsLoaded).toBe(40);
    expect(alloyLeg?.stowageIncompatible).toBe(false);

    // Switching to Dray-P accepts stow.ore cleanly
    const drayPRep = simulateCorridorVoyages(shippedStyleDoc, goods, "dray_p");
    expect(drayPRep.incompatibleLegCount).toBe(0);
    expect(drayPRep.legs.find((l) => l.goodId === "metal_ore")?.stowageIncompatible).toBe(false);
  });

  it("flags completely unreachable trade legs when no route connects buy and sell ports", () => {
    const isolatedDoc: JsonValue = {
      manifest: { id: "tacsim.lane.isolated", version: 1 },
      entries: {
        port_a: { kind: "port", def: { venue: "Alpha", location: "loc_a", vendors: [{ asks: [{ good: "metals", price_major: 100 }], bids: [] }] } },
        port_b: { kind: "port", def: { venue: "Beta", location: "loc_b", vendors: [{ asks: [], bids: [{ good: "metals", price_major: 300, intake: 200 }] }] } },
      },
    };
    const rep = simulateCorridorVoyages(isolatedDoc, [], "dray");
    expect(rep.unreachableLegCount).toBe(1);
    expect(rep.legs[0]?.unreachableRoute).toBe(true);
    expect(rep.warnings.some((w) => w.includes("No corridor route connects"))).toBe(true);

    // Sums bid intake across multiple vendors bidding the same max price at a port
    const multiBidDoc: JsonValue = {
      manifest: { id: "tacsim.lane.multibid", version: 1 },
      entries: {
        port_a: { kind: "port", def: { venue: "A", location: "a", vendors: [{ asks: [{ good: "metals", price_major: 100 }], bids: [] }] } },
        port_b: { kind: "port", def: { venue: "B", location: "b", vendors: [{ asks: [], bids: [{ good: "metals", price_major: 250, intake: 60 }] }, { asks: [], bids: [{ good: "metals", price_major: 250, intake: 70 }] }] } },
        r: { kind: "route", def: { from: "a", to: "b", legs: [{ to: "b", base_s: 172800 }] } },
      },
    };
    const mbRep = simulateCorridorVoyages(multiBidDoc, [], "dray");
    expect(mbRep.legs[0]?.sellBidIntake).toBe(130);
    expect(mbRep.legs[0]?.thinMarket).toBe(false);
  });

  it("evaluates all 3 freighter hulls simultaneously into a Multi-Hull Convoy Assignment Matrix (PR 249)", () => {
    const goods = [
      { id: "iron_ore", label: "Iron Ore", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "luxury_chips", label: "Luxury Chips", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
      { id: "grain_bulk", label: "Grain Bulk", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
    ];
    const doc: JsonValue = {
      manifest: { id: "tacsim.lane.convoy_test", version: 1 },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            venue: "Ceres",
            location: "ceres",
            vendors: [{ asks: [{ good: "iron_ore", price_major: 100 }, { good: "luxury_chips", price_major: 400 }, { good: "grain_bulk", price_major: 50 }], bids: [] }],
          },
        },
        mars_port: {
          kind: "port",
          def: {
            venue: "Mars",
            location: "mars",
            vendors: [{ asks: [], bids: [{ good: "iron_ore", price_major: 240, intake: 200 }, { good: "luxury_chips", price_major: 720, intake: 200 }, { good: "grain_bulk", price_major: 95, intake: 200 }] }],
          },
        },
        "route.cm": { kind: "route", def: { from: "ceres", to: "mars", duration_days: 4, hazard: 2 } },
      },
    };
    const mat = buildFleetTradeAssignmentMatrix(doc, goods);
    expect(mat.activeHullCount).toBe(3);
    expect(mat.grade).toBe("A");
    expect(mat.hullDiversityScore).toBe(100);
    expect(mat.obsoleteHullIds).toEqual([]);
    expect(mat.assignments.map((a) => `${a.goodId}:${a.recommendedHullId}`)).toEqual([
      "luxury_chips:corvette",
      "iron_ore:dray_p",
      "grain_bulk:dray",
    ]);
    expect(mat.markdownMatrix).toContain("### Multi-Hull Fleet Convoy Profitability Matrix");
  });
});
