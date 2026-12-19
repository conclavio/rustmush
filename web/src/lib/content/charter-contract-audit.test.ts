import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { extractNpcModels } from "./npc-editor";
import {
  auditCharterContracts,
  repairCharterContracts,
} from "./charter-contract-audit";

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
});
