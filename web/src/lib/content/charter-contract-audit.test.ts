import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { extractNpcModels } from "./npc-editor";
import {
  analyzeCharterPackReadiness,
  auditCatalogCharterPortfolio,
  auditCharterContracts,
  healCharterPackFull,
  isCharterPortfolioPackDoc,
  repairCharterContracts,
  type CharterPortfolioPackInput,
} from "./charter-contract-audit";
import type { PortCatalogEntry } from "./store";

describe("crew_offer parsing & auditCharterContracts", () => {
  it("extracts shipped crew_offer and passenger fare-band entries properly", () => {
    const crewDoc: JsonValue = {
      manifest: { id: "tacsim.crew.ceres", version: 2, kind: "campaign_seed" },
      entries: {
        "npc.ilya": {
          kind: "npc",
          def: {
            name: "Ilya Mendes",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: ["+sortie"] },
          },
        },
        "crew.ilya": {
          kind: "crew_offer",
          def: {
            npc: "npc.ilya",
            terms: { schema: 1, port: "ceres", mission_scope: "subordinate_operator", duties: ["mining", "recovery"] },
          },
        },
      },
    };
    const models = extractNpcModels(crewDoc);
    expect(models).toHaveLength(1);
    expect(models[0]?.role).toBe("crew");
    expect(models[0]?.crewTerms?.duties).toEqual(["mining", "recovery"]);
    expect(models[0]?.crewTerms?.entryKind).toBe("crew_offer");
  });

  it("flags inverted & unfunded passenger fare band, same origin/dest, and empty crew duties, then repairs", () => {
    const brokenDoc: JsonValue = {
      manifest: { id: "tacsim.passengers.broken", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.nadia": {
          kind: "npc",
          def: {
            name: "Nadia",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: [] },
          },
        },
        "passenger.nadia": {
          kind: "passenger",
          def: {
            npc: "npc.nadia",
            origin: "ceres",
            destination: "ceres",
            opening_fare_minor: 60000,
            max_fare_minor: 40000,
            funding_minor: 30000,
          },
        },
        "npc.ilya": {
          kind: "npc",
          def: {
            name: "Ilya",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: [] },
          },
        },
        "crew.ilya": {
          kind: "crew_offer",
          def: {
            npc: "npc.ilya",
            terms: { schema: 1, port: "ceres", duties: [] },
          },
        },
      },
    };

    const rep = auditCharterContracts(brokenDoc);
    expect(rep.crewCount).toBe(1);
    expect(rep.passengerCount).toBe(1);
    expect(rep.findings.some((f) => f.code === "SAME_ORIGIN_DESTINATION")).toBe(true);
    expect(rep.findings.some((f) => f.code === "INVERTED_FARE_BAND")).toBe(true);
    expect(rep.findings.some((f) => f.code === "UNFUNDED_MAX_FARE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "EMPTY_CREW_DUTIES")).toBe(true);
    expect(rep.findings.some((f) => f.code === "MISSING_CHARTER_COMMAND")).toBe(true);

    const { doc: fixed, fixedCount } = repairCharterContracts(brokenDoc);
    expect(fixedCount).toBeGreaterThanOrEqual(5);
    const after = auditCharterContracts(fixed);
    expect(after.errorCount).toBe(0);
    expect(after.warnCount).toBe(0);
  });

  it("validates technician duty, flags unknown/duplicate duties, missing ports, and unfunded legacy fare_minor or absent fare fields, then repairs cleanly", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.charters.edge", version: 1 },
      entries: {
        "npc.tech": { kind: "npc", def: { name: "Tech", profile: { command_refs: ["+sortie"] } } },
        "crew.tech": {
          kind: "crew_offer",
          def: {
            npc: "npc.tech",
            terms: { schema: 1, port: "ceres", duties: ["technician", "technician", "piracy"] },
          },
        },
        "npc.legacy": { kind: "npc", def: { name: "Legacy", profile: { command_refs: ["+passage"] } } },
        "passenger.legacy": {
          kind: "passenger",
          def: {
            npc: "npc.legacy",
            origin: "",
            destination: "stickney",
            fare_minor: 40000,
            funding_minor: 15000,
          },
        },
        "npc.nofare": { kind: "npc", def: { name: "NoFare", profile: { command_refs: ["+passage"] } } },
        "passenger.nofare": {
          kind: "passenger",
          def: {
            npc: "npc.nofare",
            origin: "ceres",
            destination: "stickney",
            funding_minor: 10000,
          },
        },
      },
    };

    const rep = auditCharterContracts(doc);
    expect(rep.dutyCounts.technician).toBe(2);
    expect(rep.findings.some((f) => f.code === "UNKNOWN_CREW_DUTY")).toBe(true);
    expect(rep.findings.some((f) => f.code === "DUPLICATE_CREW_DUTY")).toBe(true);
    expect(rep.findings.some((f) => f.code === "MISSING_CONTRACT_PORT")).toBe(true);
    expect(rep.findings.filter((f) => f.code === "UNFUNDED_MAX_FARE").length).toBe(1);
    expect(rep.findings.some((f) => f.code === "INVERTED_FARE_BAND")).toBe(true);

    const { doc: fixed, fixedCount } = repairCharterContracts(doc);
    expect(fixedCount).toBeGreaterThanOrEqual(5);
    const after = auditCharterContracts(fixed);
    expect(after.errorCount).toBe(0);
    expect(after.warnCount).toBe(0);
    expect(after.dutyCounts.technician).toBe(1);

    // Same-pack prefixed NPC references resolve cleanly in both audit and repair
    const prefixedDoc: JsonValue = {
      manifest: { id: "tacsim.cast.prefixed", version: 1 },
      entries: {
        "npc.vera": { kind: "npc", def: { name: "Vera", profile: { command_refs: [] } } },
        "crew.vera": { kind: "crew_offer", def: { npc: "tacsim.cast.prefixed.npc.vera", terms: { port: "ceres", duties: ["mining"] } } },
      },
    };
    const prefBefore = auditCharterContracts(prefixedDoc);
    expect(prefBefore.findings.some((f) => f.code === "ORPHAN_CONTRACT_NPC")).toBe(false);
    expect(prefBefore.findings.some((f) => f.code === "MISSING_CHARTER_COMMAND")).toBe(true);
    const { doc: prefFixed, fixedCount: prefFixes } = repairCharterContracts(prefixedDoc);
    expect(prefFixes).toBe(1);
    expect(auditCharterContracts(prefFixed).findings).toEqual([]);
  });

  it("synthesizes orphan NPCs, rebinds unknown corridor ports, expands flat fares, bootstraps empty packs, and heals idempotently", () => {
    const ports: PortCatalogEntry[] = [
      { id: "ceres", venue: "ceres", location: "ceres", area: "belt", rooms: {}, orgs: [], vendors: [] },
      { id: "stickney", venue: "stickney", location: "stickney", area: "mars", rooms: {}, orgs: [], vendors: [] },
    ];

    // 1) Empty charter pack bootstrap
    const emptyDoc: JsonValue = {
      manifest: { id: "tacsim.charters.empty", version: 1, kind: "campaign_seed" },
      entries: {},
    };
    const emptyBefore = analyzeCharterPackReadiness(emptyDoc, ports);
    expect(emptyBefore.hasCharters).toBe(false);
    expect(emptyBefore.findings.some((f) => f.code === "EMPTY_CHARTER_PACK" && f.autoFixable)).toBe(true);
    expect(emptyBefore.readyForRelease).toBe(false);
    const emptyHeal = healCharterPackFull(emptyDoc, ports);
    expect(emptyHeal.changed).toBe(true);
    expect(emptyHeal.bootstrappedContractsCount).toBe(2);
    expect(emptyHeal.seededCoverageCount).toBe(4);
    expect(emptyHeal.afterScore).toBe(100);
    expect(emptyHeal.afterGrade).toBe("A");
    expect(healCharterPackFull(emptyHeal.doc, ports).changed).toBe(false);

    // 2) Single-port catalog makes passenger UNKNOWN_CONTRACT_PORT non-auto-fixable (avoids SAME_ORIGIN_DESTINATION)
    const onePortDoc: JsonValue = {
      manifest: { id: "tacsim.charters.oneport", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.solo": { kind: "npc", def: { name: "Solo", profile: { command_refs: ["+passage"] } } },
        "passenger.solo": {
          kind: "passenger",
          def: {
            npc: "npc.solo",
            origin: "ceres",
            destination: "ghost_port",
            opening_fare_minor: 30000,
            max_fare_minor: 50000,
            funding_minor: 50000,
          },
        },
      },
    };
    const onePortRep = analyzeCharterPackReadiness(onePortDoc, [ports[0]!]);
    expect(
      onePortRep.findings.some((f) => f.code === "UNKNOWN_CONTRACT_PORT" && !f.autoFixable),
    ).toBe(true);
  });

  it("knows a port by its venue alone, and heals an entry id into one", () => {
    const port = (id: string, venue: string, location: string): PortCatalogEntry => ({
      id, venue, location, area: "", rooms: {}, orgs: [], vendors: [],
    });
    const ports = [port("ceres_port", "ceres", "ceres_freeport"), port("stickney_port", "stickney", "stickney_yards")];
    const doc = JSON.parse(
      fs.readFileSync(path.resolve(__dirname, "../../../../crates/tacsim/content/passengers/ceres.json"), "utf8"),
    ) as { entries: Record<string, { def: Record<string, unknown> }> };
    const terms = (d: unknown) => (d as typeof doc).entries["passenger.nadia"]!.def;
    terms(doc).origin = "ceres_port";
    terms(doc).destination = "stickney_yards";
    const before = analyzeCharterPackReadiness(doc as unknown as JsonValue, ports);
    expect(before.findings.filter((f) => f.code === "UNKNOWN_CONTRACT_PORT")).toHaveLength(2);
    const healed = terms(healCharterPackFull(doc as unknown as JsonValue, ports).doc);
    expect([healed.origin, healed.destination]).toEqual(["ceres", "stickney"]);
  });

  it("verifies all shipped crew and passenger packs pass Grade A readiness and heal cleanly to 100%", () => {
    const repoRoot = path.resolve(__dirname, "../../../..");
    const shippedPorts: PortCatalogEntry[] = [
      { id: "ceres", venue: "ceres", location: "ceres", area: "belt", rooms: {}, orgs: [], vendors: [] },
      { id: "stickney", venue: "stickney", location: "stickney", area: "mars", rooms: {}, orgs: [], vendors: [] },
    ];
    const shippedPaths = [
      "crates/tacsim/content/crew/ceres.json",
      "crates/tacsim/content/passengers/ceres.json",
      "crates/tacsim/content/passengers/stickney.json",
      "crates/tacsim/content/passengers/stickney_v1.json",
    ];
    for (const rel of shippedPaths) {
      const doc = JSON.parse(fs.readFileSync(path.join(repoRoot, rel), "utf8")) as JsonValue;
      const before = analyzeCharterPackReadiness(doc, shippedPorts);
      expect(before.totalErrors).toBe(0);
      expect(before.grade).toBe("A");
      expect(before.readyForRelease).toBe(true);

      const healed = healCharterPackFull(doc, shippedPorts);
      expect(healed.afterScore).toBe(100);
      expect(healed.afterGrade).toBe("A");
      expect(healCharterPackFull(healed.doc, shippedPorts).changed).toBe(false);
    }
  });

  it("cross-audits all shipped passenger, crew, and corridor packs for 100% round-trip symmetry and guards empty portfolios", () => {
    const repoRoot = path.resolve(__dirname, "../../../..");
    const relPaths = [
      "crates/tacsim/content/passengers/ceres.json",
      "crates/tacsim/content/passengers/stickney.json",
      "crates/tacsim/content/passengers/stickney_v1.json",
      "crates/tacsim/content/crew/ceres.json",
      "crates/tacsim/content/lane/ceres_phobos.json",
    ];
    const inputs: CharterPortfolioPackInput[] = relPaths.map((rel) => ({
      packId: rel.replace(/^crates\/tacsim\/content\//, ""),
      doc: JSON.parse(fs.readFileSync(path.join(repoRoot, rel), "utf8")) as JsonValue,
    }));

    expect(isCharterPortfolioPackDoc(inputs[0]?.doc)).toBe(true);
    expect(isCharterPortfolioPackDoc(inputs[3]?.doc)).toBe(true);
    expect(isCharterPortfolioPackDoc(inputs[4]?.doc)).toBe(false);
    expect(isCharterPortfolioPackDoc(null)).toBe(false);

    const report = auditCatalogCharterPortfolio(inputs, []);
    expect(report.totalCharterPacks).toBe(4);
    expect(report.activePackCount).toBe(3);
    expect(report.historicalSnapshotCount).toBe(1);
    expect(report.readyPackCount).toBe(4);
    expect(report.corridorPacksLinked).toBe(1);
    expect(report.activeCrewCount).toBe(3);
    expect(report.activePassengerCount).toBe(2);
    expect(report.totalActiveFundingCr).toBe(1000);
    expect(report.coveredDuties).toEqual(["combat", "mining", "recovery"]);
    expect(report.missingDuties).toEqual(["technician"]);
    expect(report.activeRouteLegs).toEqual(["ceres->stickney", "stickney->ceres"]);
    expect(report.oneWayRouteLegs).toEqual([]);
    expect(report.returnSymmetryPct).toBe(100);
    expect(report.routablePassengerCount).toBe(2);
    expect(report.unroutablePassengerCount).toBe(0);
    expect(report.errorCount).toBe(0);
    expect(report.warningCount).toBe(1);
    expect(report.portfolioScore).toBe(95);
    expect(report.grade).toBe("A");
    expect(report.markdownReport).toContain("## Multi-Pack Passenger, Crew & Corridor Charter Portfolio Matrix");

    const emptyRep = auditCatalogCharterPortfolio([], []);
    expect(emptyRep.totalCharterPacks).toBe(0);
    expect(emptyRep.portfolioScore).toBe(0);
    expect(emptyRep.grade).toBe("F");
    expect(emptyRep.findings.map((f) => f.code)).toEqual(["EMPTY_CHARTER_PORTFOLIO"]);
  });
});
