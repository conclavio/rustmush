import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  auditCorridorArbitrageStability,
  buildCorridorMapLayout,
  computeClaimBlockHeat,
  computeCorridorArbitrage,
  stabilizeCorridorArbitrage,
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

  it("audits intra-port exploits, runaway spreads, bad prices, locked/depleted sites, and stabilizes idempotently", () => {
    const brokenDoc = {
      manifest: { id: "tacsim.lane.test_arbitrage", version: 1 },
      entries: {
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
    expect(before.autoFixableCount).toBe(6);

    const stab1 = stabilizeCorridorArbitrage(brokenDoc, SAMPLE_GOODS);
    expect(stab1.changed).toBe(true);
    expect(stab1.afterReport.ready).toBe(true);
    expect(stab1.afterReport.errorCount).toBe(0);
    expect(stab1.afterReport.intraPortLoopCount).toBe(0);
    expect(stab1.afterReport.runawaySpreadCount).toBe(0);
    expect(stab1.afterReport.zeroIntakeBidCount).toBe(0);
    expect(stab1.afterReport.nonPositivePriceCount).toBe(0);
    expect(stab1.afterReport.lockedMiningSiteCount).toBe(0);
    expect(stab1.afterReport.depletedMiningSiteCount).toBe(0);
    expect(stab1.afterReport.grade).toBe("A");
    expect(stab1.afterReport.score).toBe(97);

    const stab2 = stabilizeCorridorArbitrage(stab1.doc, SAMPLE_GOODS);
    expect(stab2.changed).toBe(false);
    expect(stab2.fixesApplied).toBe(0);
  });

  it("flags NO_PROFITABLE_TRADE_LANES on dead two-port economies and heals shipped ceres_phobos.json", () => {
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
    const shippedBefore = auditCorridorArbitrageStability(shippedDoc);
    expect(shippedBefore.intraPortLoopCount).toBe(1);
    expect(shippedBefore.findings.some((f) => f.code === "INTRA_PORT_ARBITRAGE_LOOP" && f.portId === "stickney_port" && f.goodId === "structural_alloys")).toBe(true);

    const shippedStab1 = stabilizeCorridorArbitrage(shippedDoc);
    expect(shippedStab1.changed).toBe(true);
    expect(shippedStab1.afterReport.ready).toBe(true);
    expect(shippedStab1.afterReport.grade).toBe("A");
    expect(shippedStab1.afterReport.errorCount).toBe(0);

    const shippedStab2 = stabilizeCorridorArbitrage(shippedStab1.doc);
    expect(shippedStab2.changed).toBe(false);
  });
});
