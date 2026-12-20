import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeCorridorServiceReadiness,
  auditCorridorNetwork,
  healCorridorNetworkServices,
  symmetrizeAsymmetricRoutes,
} from "./corridor-network-audit";

function buildCorridorFixture(): JsonValue {
  return {
    manifest: { id: "tacsim.lane.test", version: 1, kind: "campaign_seed" },
    entries: {
      ceres_freeport: { kind: "location", def: { label: "Ceres", body: "ceres" } },
      stickney_yards: { kind: "location", def: { label: "Ceres Rim", body: "ceres" } },
      lost_rock: { kind: "location", def: { label: "Lost Rock", body: "vesta" } },
      ceres_port: {
        kind: "port",
        def: {
          location: "ceres_freeport",
          venue: "ceres",
          orgs: [
            { id: "exchange", name: "Freeport Exchange", capital_major: 250000 },
          ],
          vendors: [
            {
              org: "exchange",
              asks: [
                { good: "propellant", price_major: 40 },
                { good: "provisions", price_major: 10 },
              ],
              bids: [{ good: "metals", price_major: 190, intake: 200 }],
            },
          ],
          routes: { stickney: ["ceres_stickney"] },
        },
      },
      stickney_port: {
        kind: "port",
        def: {
          location: "stickney_yards",
          venue: "stickney",
          orgs: [{ id: "kasei", name: "Kasei Metals", capital_major: 40000 }],
          vendors: [
            {
              org: "ghost_org",
              asks: [{ good: "metals", price_major: 210 }],
              bids: [],
            },
          ],
          routes: { ceres: ["stickney_ceres", "nonexistent_route"] },
        },
      },
      lost_port: {
        kind: "port",
        def: {
          location: "lost_rock",
          venue: "lost",
          site: { name: "Lost Rock Site" },
        },
      },
      ceres_stickney: {
        kind: "route",
        def: {
          from: "ceres_freeport",
          to: "stickney_yards",
          legs: [{ to: "stickney_yards", base_s: 100000 }],
          propellant: 4,
        },
      },
      stickney_ceres: {
        kind: "route",
        def: {
          from: "stickney_yards",
          to: "ceres_freeport",
          legs: [{ to: "ceres_freeport", base_s: 160000 }],
          propellant: 8,
        },
      },
    },
  };
}

describe("auditCorridorNetwork & symmetrizeAsymmetricRoutes", () => {
  it("flags isolated ports, dangling route refs, thin capital, missing supplies, vendor org mismatch, and asymmetric pairs", () => {
    const doc = buildCorridorFixture();
    const report = auditCorridorNetwork(doc);

    expect(report.anchorLocationId).toBe("ceres_freeport");
    expect(report.portCount).toBe(3);
    expect(report.hubCount).toBe(2);
    expect(report.siteCount).toBe(1);
    expect(report.reachablePortCount).toBe(2);
    expect(report.stronglyConnected).toBe(false);
    expect(report.totalCorridorCapitalCr).toBe(290000);
    expect(report.asymmetricPairs).toHaveLength(1);
    expect(report.asymmetricPairs[0]?.deltaPct).toBe(38);

    const codes = report.findings.map((f) => f.code);
    expect(codes).toContain("ISOLATED_PORT");
    expect(codes).toContain("MISSING_PORT_ROUTE_REF");
    expect(codes).toContain("UNASSIGNED_VENDOR_ORG");
    expect(codes).toContain("MISSING_ESSENTIAL_SUPPLY");
    expect(codes).toContain("THIN_PORT_CAPITAL");
    expect(codes).toContain("ASYMMETRIC_ROUTE_PAIR");
  });

  it("symmetrizes asymmetric opposing routes in one click", () => {
    const doc = buildCorridorFixture();
    const { doc: repaired, fixedCount } = symmetrizeAsymmetricRoutes(doc);
    expect(fixedCount).toBe(1);

    const after = auditCorridorNetwork(repaired);
    expect(after.asymmetricPairs).toHaveLength(0);
    expect(
      after.findings.some((f) => f.code === "ASYMMETRIC_ROUTE_PAIR"),
    ).toBe(false);

    const entries = (repaired as Record<string, Record<string, unknown>>).entries ?? {};
    const fwdDef = (entries.ceres_stickney as Record<string, Record<string, unknown>>)?.def ?? {};
    const revDef = (entries.stickney_ceres as Record<string, Record<string, unknown>>)?.def ?? {};
    expect((fwdDef.legs as Array<{ base_s: number }>)[0]?.base_s).toBe(130000);
    expect((revDef.legs as Array<{ base_s: number }>)[0]?.base_s).toBe(130000);
    expect(fwdDef.propellant).toBe(6);
    expect(revDef.propellant).toBe(6);
  });

  it("proportionally rescales multi-leg routes when prefixSum exceeds avgSec, and flags self-loops and zero-duration routes", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.lane.multileg", version: 1 },
      entries: {
        a: { kind: "location", def: { label: "A" } },
        b: { kind: "location", def: { label: "B" } },
        p_a: { kind: "port", def: { location: "a", venue: "A", orgs: [{ id: "o", capital_major: 200000 }], vendors: [{ org: "o", asks: [{ good: "propellant", price_major: 40 }, { good: "provisions", price_major: 10 }], bids: [] }] } },
        p_b: { kind: "port", def: { location: "b", venue: "B", orgs: [{ id: "o", capital_major: 200000 }], vendors: [{ org: "o", asks: [{ good: "propellant", price_major: 40 }, { good: "provisions", price_major: 10 }], bids: [] }] } },
        a_to_b: {
          kind: "route",
          def: {
            from: "a",
            to: "b",
            legs: [
              { to: "mid1", base_s: 50000 },
              { to: "mid2", base_s: 50000 },
              { to: "b", base_s: 50000 },
            ],
            propellant: 4,
          },
        },
        b_to_a: {
          kind: "route",
          def: { from: "b", to: "a", legs: [{ to: "a", base_s: 30000 }], propellant: 4 },
        },
        loop_zero: {
          kind: "route",
          def: { from: "a", to: "a", legs: [{ to: "a", base_s: 0 }] },
        },
      },
    };
    const before = auditCorridorNetwork(doc);
    expect(before.findings.some((f) => f.code === "SELF_LOOP_ROUTE")).toBe(true);
    expect(before.findings.some((f) => f.code === "NON_POSITIVE_ROUTE_DURATION")).toBe(true);
    expect(before.asymmetricPairs).toHaveLength(1);

    const { doc: sym, fixedCount } = symmetrizeAsymmetricRoutes(doc);
    expect(fixedCount).toBe(1);
    const after = auditCorridorNetwork(sym);
    expect(after.asymmetricPairs).toHaveLength(0);
    const entries = (sym as Record<string, Record<string, unknown>>).entries ?? {};
    const legs = (((entries.a_to_b as Record<string, Record<string, unknown>>)?.def?.legs ?? []) as Array<{ base_s: number }>);
    const sum = legs.reduce((acc, l) => acc + l.base_s, 0);
    expect(sum).toBe(90000);
    expect(legs.every((l) => l.base_s >= 1)).toBe(true);
  });

  it("flags UNASSIGNED_VENDOR_ORG even when port orgs is empty and ignores 0s broken routes during fastest-pair selection", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.lane.edge", version: 1 },
      entries: {
        a: { kind: "location", def: { label: "A" } },
        b: { kind: "location", def: { label: "B" } },
        p_a: { kind: "port", def: { location: "a", venue: "A", orgs: [], vendors: [{ org: "undeclared_org", asks: [{ good: "propellant", price_major: 40 }, { good: "provisions", price_major: 10 }], bids: [] }] } },
        p_b: { kind: "port", def: { location: "b", venue: "B", orgs: [{ id: "o", capital_major: 200000 }], vendors: [{ org: "o", asks: [{ good: "propellant", price_major: 40 }, { good: "provisions", price_major: 10 }], bids: [] }] } },
        ab_ok: { kind: "route", def: { from: "a", to: "b", legs: [{ to: "b", base_s: 100000 }], propellant: 4 } },
        ab_zero: { kind: "route", def: { from: "a", to: "b", legs: [{ to: "b", base_s: 0 }], propellant: 4 } },
        ba_ok: { kind: "route", def: { from: "b", to: "a", legs: [{ to: "a", base_s: 100000 }], propellant: 4 } },
      },
    };
    const rep = auditCorridorNetwork(doc);
    expect(rep.findings.some((f) => f.code === "UNASSIGNED_VENDOR_ORG" && f.entryId === "p_a")).toBe(true);
    expect(rep.asymmetricPairs).toHaveLength(0);
  });

  it("ignores leg.base_s duration asymmetry on inter-body routes (B-133)", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.lane.interbody", version: 1 },
      entries: {
        ceres_freeport: { kind: "location", def: { label: "Ceres", body: "ceres" } },
        stickney_yards: { kind: "location", def: { label: "Stickney", body: "phobos" } },
        p_c: { kind: "port", def: { location: "ceres_freeport", venue: "ceres", orgs: [{ id: "o", capital_major: 200000 }], vendors: [{ org: "o", asks: [{ good: "propellant", price_major: 40 }, { good: "provisions", price_major: 10 }], bids: [] }] } },
        p_s: { kind: "port", def: { location: "stickney_yards", venue: "stickney", orgs: [{ id: "o", capital_major: 200000 }], vendors: [{ org: "o", asks: [{ good: "propellant", price_major: 40 }, { good: "provisions", price_major: 10 }], bids: [] }] } },
        r_fwd: { kind: "route", def: { from: "ceres_freeport", to: "stickney_yards", legs: [{ to: "stickney_yards", base_s: 100000 }], propellant: 0 } },
        r_rev: { kind: "route", def: { from: "stickney_yards", to: "ceres_freeport", legs: [{ to: "ceres_freeport", base_s: 300000 }], propellant: 0 } },
      },
    };
    const rep = auditCorridorNetwork(doc);
    expect(rep.asymmetricPairs).toHaveLength(0);
    const sym = symmetrizeAsymmetricRoutes(doc);
    expect(sym.fixedCount).toBe(0);
  });

  it("heals shipped ceres_phobos.json one-way legs and reaches 100% service readiness idempotently", () => {
    const lanePath = path.resolve(process.cwd(), "../crates/tacsim/content/lane/ceres_phobos.json");
    const shipped = JSON.parse(fs.readFileSync(lanePath, "utf-8")) as JsonValue;
    const before = analyzeCorridorServiceReadiness(shipped);
    expect(before.hubCount).toBeGreaterThanOrEqual(5);
    expect(before.networkErrorCount).toBe(0);

    const healed = healCorridorNetworkServices(shipped);
    if (before.needsHealing) {
      expect(healed.healed).toBe(true);
    }
    const after = analyzeCorridorServiceReadiness(healed.doc);
    expect(after.routeSymmetryPct).toBe(100);
    expect(after.fuelCoveragePct).toBe(100);
    expect(after.provisionsCoveragePct).toBe(100);
    expect(after.readinessScore).toBe(100);
    expect(after.readinessGrade).toBe("A");
    expect(healCorridorNetworkServices(healed.doc).healed).toBe(false);
  });
});
