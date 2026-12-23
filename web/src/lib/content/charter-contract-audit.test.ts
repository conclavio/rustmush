import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { extractNpcModels } from "./npc-editor";
import {
  analyzeCharterPackReadiness,
  auditCatalogCharterPortfolio,
  auditCharterContracts,
  isCharterPortfolioPackDoc,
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

  it("flags inverted & unfunded passenger fare band, same origin/dest, and empty crew duties", () => {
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
  });

  it("validates technician duty, flags unknown/duplicate duties, missing ports, and unfunded legacy fare_minor or absent fare fields", () => {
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

    // A reference may carry its own pack id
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

    // B-350: the game has no `+crew`, so an NPC whose only command it is cannot tell a captain how to hire.
    const withCommands = (refs: string[]): JsonValue => ({
      manifest: { id: "tacsim.cast.prefixed", version: 1 },
      entries: {
        "npc.vera": { kind: "npc", def: { name: "Vera", profile: { command_refs: refs } } },
        "crew.vera": { kind: "crew_offer", def: { npc: "npc.vera", terms: { port: "ceres", duties: ["mining"] } } },
      },
    });
    const codes = (refs: string[]) => auditCharterContracts(withCommands(refs)).findings.map((f) => f.code);
    expect(codes(["+crew"])).toContain("MISSING_CHARTER_COMMAND");
    expect(codes(["+sortie"])).not.toContain("MISSING_CHARTER_COMMAND");
  });

  it("asks for the venue when a contract names a port by its entry id (B-191)", () => {
    const ports: PortCatalogEntry[] = [
      { id: "ceres_port", venue: "ceres", location: "ceres", area: "belt", rooms: {}, orgs: [], vendors: [] },
      { id: "stickney_port", venue: "stickney", location: "phobos", area: "mars", rooms: {}, orgs: [], vendors: [] },
    ];
    const charters = (port: string, destination: string): JsonValue => ({
      manifest: { id: "tacsim.charters.venues", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.solo": { kind: "npc", def: { name: "Solo", profile: { command_refs: ["+passage", "+sortie"] } } },
        "crew.solo": { kind: "crew_offer", def: { npc: "npc.solo", terms: { schema: 1, port, duties: ["mining"] } } },
        "passenger.solo": {
          kind: "passenger",
          def: {
            npc: "npc.solo",
            origin: "ceres",
            destination,
            opening_fare_minor: 30000,
            max_fare_minor: 50000,
            funding_minor: 50000,
          },
        },
      },
    });
    expect(auditCharterContracts(charters("ceres", "stickney"), ports).findings).toEqual([]);
    expect(auditCharterContracts(charters("ceres_port", "phobos"), ports).findings.map((f) => f.message)).toEqual([
      'Crew contract "crew.solo" port "ceres_port" is not a venue; the game looks for "ceres".',
      'Passenger "passenger.solo" destination "phobos" is not a venue; the game looks for "stickney".',
    ]);
  });

  it("reports an empty pack and a one-way route, and changes neither (B-190)", () => {
    const empty: JsonValue = { manifest: { id: "tacsim.charters.empty", version: 1 }, entries: {} };
    const report = analyzeCharterPackReadiness(empty);
    expect(report.findings.map((f) => f.code)).toEqual(["EMPTY_CHARTER_PACK"]);
    expect(report.autoFixableCount).toBe(0);
    for (const rel of ["crew/ceres.json", "passengers/ceres.json", "passengers/stickney.json"]) {
      const file = path.resolve(__dirname, "../../../../crates/tacsim/content", rel);
      const doc = JSON.parse(fs.readFileSync(file, "utf8")) as JsonValue;
      expect(analyzeCharterPackReadiness(doc).totalErrors).toBe(0);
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
