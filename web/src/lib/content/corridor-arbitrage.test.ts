import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  auditCorridorArbitrageStability,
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
        r12: { kind: "route", def: { from: "p1", to: "p2", legs: [{ to: "p2", base_s: 86400 }] } },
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

  it("audits intra-port exploits, runaway spreads, bad prices, and locked/depleted sites", () => {
    const brokenDoc = {
      manifest: { id: "tacsim.lane.test_arbitrage", version: 1 },
      entries: {
        ceres_stickney: {
          kind: "route",
          def: { from: "ceres_freeport", to: "stickney_yards", legs: [{ to: "stickney_yards", base_s: 86400 }] },
        },
        ceres_port: {
          kind: "port",
          def: {
            venue: "Ceres Freeport",
            location: "ceres_freeport",
            vendors: [
              {
                org: "freeport_exchange",
                asks: [
                  { good: "metals", price_major: 200 },
                  { good: "volatiles", price_major: 40 },
                  { good: "broken_good", price_major: 0 },
                  { good: "strategic_ore", price_major: 800 },
                ],
                bids: [
                  { good: "metals", price_major: 230, intake: 50 },
                  { good: "water", price_major: 50, intake: 0 },
                ],
              },
            ],
          },
        },
        stickney_port: {
          kind: "port",
          def: {
            venue: "Stickney Yards",
            location: "stickney_yards",
            vendors: [
              {
                org: "kasei",
                asks: [{ good: "water", price_major: 30 }],
                bids: [
                  { good: "volatiles", price_major: 200, intake: 400 },
                  { good: "strategic_ore", price_major: 700, intake: 20 },
                  { good: "metals", price_major: 280, intake: 300 },
                ],
              },
            ],
          },
        },
        locked_site: {
          kind: "port",
          def: {
            venue: "Locked Crater",
            location: "locked_crater",
            site: {
              tenure: { default: "held" },
              blocks: {
                A: { tenure: "held", holder: "org.syndicate", worked_permille: 920 },
                B: { tenure: "held", holder: "org.syndicate", worked_permille: 900 },
                C: { tenure: "held", holder: "org.syndicate", worked_permille: 880 },
                D: { tenure: "held", holder: "org.syndicate", worked_permille: 860 },
                E: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                F: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                G: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                H: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                I: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                J: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                K: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                L: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                M: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                N: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                O: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
                P: { tenure: "held", holder: "org.syndicate", worked_permille: 850 },
              },
            },
          },
        },
      },
    };

    const before = auditCorridorArbitrageStability(brokenDoc, SAMPLE_GOODS);
    expect(before.ready).toBe(false);
    expect(before.intraPortLoopCount).toBe(1);
    expect(before.nonPositivePriceCount).toBe(1);
    expect(before.runawaySpreadCount).toBe(1);
    expect(before.zeroIntakeBidCount).toBe(1);
    expect(before.invertedSpreadCount).toBe(1);
    expect(before.lockedMiningSiteCount).toBe(1);
    expect(before.depletedMiningSiteCount).toBe(1);
    expect(before.errorCount).toBe(3);
    expect(before.warnCount).toBe(4);

  });

  it("flags NO_PROFITABLE_TRADE_LANES on dead two-port economies", () => {
    const deadDoc = {
      entries: {
        a: { kind: "port", def: { venue: "A", vendors: [{ asks: [{ good: "metals", price_major: 300 }], bids: [] }] } },
        b: { kind: "port", def: { venue: "B", vendors: [{ asks: [], bids: [{ good: "metals", price_major: 250, intake: 50 }] }] } },
      },
    };
    const deadRep = auditCorridorArbitrageStability(deadDoc);
    expect(deadRep.ready).toBe(false);
    expect(deadRep.findings.some((f) => f.code === "NO_PROFITABLE_TRADE_LANES")).toBe(true);

    const shippedPath = path.resolve(
      process.cwd(),
      "..",
      "crates",
      "tacsim",
      "content",
      "lane",
      "ceres_phobos.json",
    );
    const shippedDoc = JSON.parse(fs.readFileSync(shippedPath, "utf8"));
    const shipped = auditCorridorArbitrageStability(shippedDoc);
    expect(shipped.findings.some((f) => f.code === "INTRA_PORT_ARBITRAGE_LOOP" && f.portId === "stickney_port" && f.goodId === "structural_alloys")).toBe(true);
  });

  it("compares a bid only with asks at ports a route joins to it (B-184)", () => {
    // Titan sells water cheaply, but no route joins Titan to Stickney.
    const lane = (joined: boolean) => ({
      entries: {
        titan: { kind: "port", def: { location: "titan_loc", vendors: [{ asks: [{ good: "volatiles", price_major: 40 }], bids: [] }] } },
        ceres: { kind: "port", def: { location: "ceres_loc", vendors: [{ asks: [{ good: "volatiles", price_major: 100 }], bids: [] }] } },
        stickney: { kind: "port", def: { location: "stickney_loc", vendors: [{ asks: [], bids: [{ good: "volatiles", price_major: 200, intake: 10 }] }] } },
        ceres_stickney: { kind: "route", def: { from: "ceres_loc", to: "stickney_loc", legs: [{ to: "stickney_loc", base_s: 86400 }] } },
        ...(joined
          ? { titan_stickney: { kind: "route", def: { from: "titan_loc", to: "stickney_loc", legs: [{ to: "stickney_loc", base_s: 86400 }] } } }
          : {}),
      },
    });
    const apart = computeCorridorArbitrage(lane(false))[0]!;
    expect([apart.buyPortId, apart.sellPortId, apart.marginPct]).toEqual(["ceres", "stickney", 100]);
    expect(auditCorridorArbitrageStability(lane(false)).runawaySpreadCount).toBe(0);
    expect(computeCorridorArbitrage(lane(true))[0]!.buyPortId).toBe("titan");
    expect(auditCorridorArbitrageStability(lane(true)).runawaySpreadCount).toBe(1);

    // Nothing joins the only two ports that trade: the row shows no route, and it is not a finding.
    const alone = lane(false) as { entries: Record<string, unknown> };
    delete alone.entries.ceres;
    expect(computeCorridorArbitrage(alone as never)[0]!.routeDays).toBeNull();
    expect(auditCorridorArbitrageStability(alone as never).runawaySpreadCount).toBe(0);
  });
});
