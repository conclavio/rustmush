import { describe, expect, it } from "vitest";
import {
  buildCorridorMapLayout,
  computeClaimBlockHeat,
  computeCorridorArbitrage,
} from "./corridor-arbitrage";
import type { GoodCatalogEntry } from "./store";

const SAMPLE_LANE = {
  manifest: { id: "tacsim.lane.ceres_phobos", version: 55 },
  entries: {
    ceres: { kind: "body", def: { orbit_au: 2.77, phase_deg_at_epoch: 320 } },
    phobos: { kind: "body", def: { orbit_au: 1.54, phase_deg_at_epoch: 110 } },
    ceres_freeport: { kind: "location", def: { label: "Ceres Freeport", body: "ceres" } },
    stickney_yards: { kind: "location", def: { label: "Stickney Yards", body: "phobos" } },
    freeport_commons: { kind: "location", def: { label: "Freeport Commons", body: "ceres" } },
    ceres_port: {
      kind: "port",
      def: {
        location: "ceres_freeport",
        venue: "ceres",
        vendors: [
          {
            org: "org.exchange",
            asks: [{ good: "metals", price_major: 100 }],
            bids: [{ good: "industrial_parts", price_major: 520, intake: 60 }],
          },
        ],
      },
    },
    stickney_port: {
      kind: "port",
      def: {
        location: "stickney_yards",
        venue: "stickney",
        vendors: [
          {
            org: "org.yards",
            asks: [{ good: "industrial_parts", price_major: 380 }],
            bids: [{ good: "metals", price_major: 175, intake: 120 }],
          },
        ],
      },
    },
    commons_port: {
      kind: "port",
      def: {
        location: "freeport_commons",
        venue: "commons",
        site: { name: "Freeport Commons", tenure: { default: "commons" } },
      },
    },
    ceres_stickney: {
      kind: "route",
      def: {
        from: "ceres_freeport",
        to: "stickney_yards",
        legs: [{ to: "stickney_yards", base_s: 864000, hazard: 4, interdiction: 3 }],
      },
    },
  },
};

const SAMPLE_GOODS: GoodCatalogEntry[] = [
  {
    id: "metals",
    label: "Metal concentrate",
    family: "metals",
    class: "commodity",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
    reference_major: 120,
  },
  {
    id: "industrial_parts",
    label: "Industrial parts",
    family: "manufactured",
    class: "commodity",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000, "si.volume_l": 1800 },
    reference_major: 420,
  },
];

describe("corridor-arbitrage", () => {
  it("projects Solar Corridor ports, mining sites, and routes onto an orbital SVG map", () => {
    const map = buildCorridorMapLayout(SAMPLE_LANE, 580, 280);
    expect(map.nodes).toHaveLength(3);
    expect(map.edges).toHaveLength(1);
    expect(map.edges[0]?.durationDays).toBe(10);
    expect(map.edges[0]?.maxHazard).toBe(4);
    expect(map.nodes.find((n) => n.id === "freeport_commons")?.isMiningSite).toBe(true);
    expect(map.rings).toHaveLength(4);
  });

  it("computes cross-port trade arbitrage spreads, Dray hold profit capped by intake, sky flip-burn days, and same-port loop warnings", () => {
    const rows = computeCorridorArbitrage(SAMPLE_LANE, SAMPLE_GOODS);
    expect(rows).toHaveLength(2);
    // industrial_parts: 520 - 380 = +140 cr/t * min(66 t hold, 60 t bid intake) = 8,400 cr
    // metals: 175 - 100 = +75 cr/t * min(100 t hold, 120 t bid intake) = 7,500 cr
    // Inter-body ceres <-> phobos uses dynamic sky flip-burn (~5.8 days) rather than leg.base_s
    expect(rows[0]?.goodId).toBe("industrial_parts");
    expect(rows[0]?.fullHoldProfitCr).toBe(8400);
    expect(rows[0]?.routeDays).toBeGreaterThan(5);
    expect(rows[0]?.routeDays).toBeLessThan(6.5);
    expect(rows[0]?.profitPerDayCr).toBe(Math.round(8400 / rows[0]!.routeDays!));
    expect(rows[0]?.isSamePortLoop).toBe(false);

    const metalsRow = rows.find((r) => r.goodId === "metals");
    expect(metalsRow?.fullHoldProfitCr).toBe(7500);

    // Same-port arbitrage loop detection
    const loopDoc = {
      entries: {
        bad_port: {
          kind: "port",
          def: {
            venue: "loop",
            vendors: [
              {
                org: "v1",
                asks: [{ good: "metals", price_major: 100 }],
                bids: [{ good: "metals", price_major: 130, intake: 50 }],
              },
            ],
          },
        },
      },
    };
    const loopRows = computeCorridorArbitrage(loopDoc, SAMPLE_GOODS);
    expect(loopRows[0]?.isSamePortLoop).toBe(true);

    // Tied bid prices prefer higher intake deterministically
    const tieDoc = {
      entries: {
        p1: { kind: "port", def: { venue: "P1", vendors: [{ asks: [{ good: "metals", price_major: 100 }], bids: [{ good: "metals", price_major: 150, intake: 20 }] }] } },
        p2: { kind: "port", def: { venue: "P2", vendors: [{ asks: [], bids: [{ good: "metals", price_major: 150, intake: 90 }] }] } },
      },
    };
    const tieRows = computeCorridorArbitrage(tieDoc, SAMPLE_GOODS);
    expect(tieRows[0]?.sellPortId).toBe("p2");
    expect(tieRows[0]?.bidIntake).toBe(90);
  });

  it("maps mining site claim blocks to tenure heatmap styling and depletion percentage", () => {
    const held = computeClaimBlockHeat({
      id: "A",
      tenure: "held",
      holder: "org.miners",
      prospectivity: 80,
      worked_permille: 450,
    });
    expect(held.workedPct).toBe(45);
    expect(held.borderColor).toBe("#d29922");

    const commons = computeClaimBlockHeat({
      id: "B",
      tenure: "commons",
      holder: "",
      prospectivity: 50,
      worked_permille: 200,
    });
    expect(commons.borderColor).toBe("#58a6ff");
  });
});
