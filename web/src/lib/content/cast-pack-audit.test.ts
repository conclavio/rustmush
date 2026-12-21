import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { extractLorePools, extractNpcModels } from "./npc-editor";
import { emptyCatalog, type CatalogData } from "./store";
import {
  analyzeCastPackReleaseGate,
  analyzeCastTokenAndLoreBudget,
  auditCastPack,
  auditCatalogCastCoverage,
  healCastPackFull,
  healCastPackHygieneAndBudget,
  syncAllPackCommands,
} from "./cast-pack-audit";

const SAMPLE_CAST_PACK: JsonValue = {
  manifest: { id: "tacsim.cast.ceres_freeport", version: 1, kind: "campaign_seed" },
  entries: {
    "lore.port_ceres": {
      kind: "lore",
      def: {
        tag: "port_ceres",
        entries: [{ tier: "public", subject: "Freeport", fact: "Mercurial port.", source: "" }],
      },
    },
    "lore.unused_rumor": {
      kind: "lore",
      def: {
        tag: "unused_rumor",
        entries: [{ tier: "secret", subject: "Ghost", fact: "No one asks.", source: "" }],
      },
    },
    "npc.oduya": {
      kind: "npc",
      def: {
        name: "Oduya",
        room_pack: "neighborhood.ceres_freeport",
        room: "room.c05_registry",
        tier: "major",
        tags: ["port_ceres", "ghost_tag"],
        profile: {
          persona: "Registry clerk who stamps shipping manifests with crisp precision.",
          background: "Freeport veteran.",
          speech_style: "Direct.",
          interfaces: ["quest", "coop"],
          command_refs: [],
          fallback: ["Check the board."],
        },
      },
    },
    "npc.broken": {
      kind: "npc",
      def: {
        name: "Stray Hand",
        room_pack: "neighborhood.ceres_freeport",
        room: "room.deleted_airlock",
        tier: "minor",
        tags: ["port_ceres"],
        profile: {
          persona: "Registry clerk who stamps shipping manifests with crisp precision.",
          background: "Dock hand.",
          speech_style: "Short.",
          interfaces: ["hire"],
          command_refs: [],
          fallback: [],
        },
      },
    },
  },
};

describe("cast-pack-audit", () => {
  it("audits lore coverage, broken rooms, duplicate personas, command drift, and syncs all pack commands", () => {
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [{ id: "room.c05_registry", name: "Registry", zone: "public", tags: [], details: [] }],
    });

    const npcs = extractNpcModels(SAMPLE_CAST_PACK);
    const pools = extractLorePools(SAMPLE_CAST_PACK);
    const report = auditCastPack(npcs, pools, cat);

    expect(report.npcCount).toBe(2);
    expect(report.driftedCommandCount).toBe(2);
    expect(report.findings.some((f) => f.code === "BROKEN_CAST_ROOM")).toBe(true);
    expect(report.findings.some((f) => f.code === "ORPHAN_LORE_POOL")).toBe(true);
    expect(report.findings.some((f) => f.code === "DANGLING_LORE_TAG")).toBe(true);
    expect(report.findings.some((f) => f.code === "DUPLICATE_PERSONA")).toBe(true);
    expect(report.findings.some((f) => f.code === "MISSING_FALLBACK")).toBe(true);
    expect(report.loreCoverage.find((r) => r.tag === "port_ceres")?.subscribers).toHaveLength(2);
    expect(report.loreCoverage.find((r) => r.tag === "unused_rumor")?.orphan).toBe(true);

    const { updated, updatedNpcCount, addedCommandCount } = syncAllPackCommands(
      SAMPLE_CAST_PACK,
      npcs,
    );
    expect(updatedNpcCount).toBe(2);
    expect(addedCommandCount).toBe(3);

    const after = auditCastPack(extractNpcModels(updated), extractLorePools(updated), cat);
    expect(after.driftedCommandCount).toBe(0);
  });

  it("normalizes pack-prefixed room refs and deduplicates repeated NPC lore tags", () => {
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [{ id: "room.c05_registry", name: "Registry", zone: "public", tags: [], details: [] }],
    });
    const doc: JsonValue = {
      manifest: { id: "tacsim.cast.test", version: 1, kind: "campaign_seed" },
      entries: {
        "lore.port_ceres": {
          kind: "lore",
          def: { tag: "port_ceres", entries: [{ tier: "guarded", subject: "Dock", fact: "Busy.", source: "" }] },
        },
        "npc.prefixed": {
          kind: "npc",
          def: {
            name: "Prefixed Clerk",
            room_pack: "neighborhood.ceres_freeport",
            room: "neighborhood.ceres_freeport.room.c05_registry",
            tier: "minor",
            tags: ["port_ceres", " port_ceres ", "unknown_tag", "unknown_tag"],
            profile: {
              persona: "Distinct clerk checking manifests.",
              background: "Freeport.",
              speech_style: "Crisp.",
              interfaces: ["quest"],
              command_refs: ["+quest"],
              fallback: ["Check the board."],
            },
          },
        },
      },
    };
    const report = auditCastPack(extractNpcModels(doc), extractLorePools(doc), cat);
    expect(report.findings.some((f) => f.code === "BROKEN_CAST_ROOM")).toBe(false);
    expect(report.loreCoverage[0]?.subscribers).toEqual(["npc.prefixed"]);
    expect(report.findings.filter((f) => f.code === "DANGLING_LORE_TAG")).toHaveLength(1);
  });

  it("analyzes token budgets, trims >8 command_refs, and heals cast hygiene idempotently", () => {
    const overloadedDoc: JsonValue = {
      manifest: { id: "tacsim.cast.overloaded", version: 1, kind: "campaign_seed" },
      entries: {
        "lore.port_ceres": {
          kind: "lore",
          def: { tag: "port_ceres", entries: [{ tier: "public", subject: "Hub", fact: "Active.", source: "" }] },
        },
        "lore.orphan_whisper": {
          kind: "lore",
          def: { tag: "orphan_whisper", entries: [{ tier: "secret", subject: "Vault", fact: "Hidden.", source: "" }] },
        },
        "npc.overcap": {
          kind: "npc",
          def: {
            name: "Quartermaster",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c05_registry",
            tier: "major",
            tags: ["port_ceres", "bad_tag"],
            profile: {
              enabled: true,
              daily_tokens: 5000,
              persona: "Veteran quartermaster.",
              background: "Freeport docks.",
              speech_style: "Crisp.",
              interfaces: ["quest"],
              command_refs: ["+a", "+b", "+c", "+d", "+e", "+f", "+g", "+h", "+i"],
              fallback: [],
            },
          },
        },
      },
    };

    const before = analyzeCastTokenAndLoreBudget(
      extractNpcModels(overloadedDoc),
      extractLorePools(overloadedDoc),
      null,
      3000,
    );
    expect(before.isOverBudget).toBe(true);
    expect(before.overCapCommandNpcIds).toEqual(["npc.overcap"]);
    expect(before.missingFallbackNpcIds).toEqual(["npc.overcap"]);
    expect(before.orphanPoolTags).toEqual(["orphan_whisper"]);
    expect(before.danglingTagCount).toBe(1);

    const healed = healCastPackHygieneAndBudget(
      overloadedDoc,
      extractNpcModels(overloadedDoc),
      extractLorePools(overloadedDoc),
      null,
      3000,
    );
    expect(healed.healed).toBe(true);
    expect(healed.commandsFixed).toBe(1);
    expect(healed.fallbacksAdded).toBe(1);
    expect(healed.danglingTagsPruned).toBe(1);
    expect(healed.orphanPoolsBound).toBe(1);
    expect(healed.tokenBudgetsScaled).toBe(1);

    const npcsAfter = extractNpcModels(healed.doc);
    expect(npcsAfter[0]?.commandRefs).toHaveLength(8);
    expect(npcsAfter[0]?.dailyTokens).toBe(3000);
    expect(npcsAfter[0]?.tags).toEqual(["port_ceres", "orphan_whisper"]);

    const after = analyzeCastTokenAndLoreBudget(
      npcsAfter,
      extractLorePools(healed.doc),
      null,
      3000,
    );
    expect(after.isOverBudget).toBe(false);
    expect(after.overCapCommandNpcIds).toHaveLength(0);
    expect(after.missingFallbackNpcIds).toHaveLength(0);
    expect(after.orphanPoolTags).toHaveLength(0);
    expect(after.danglingTagCount).toBe(0);
  });

  it("scores all 4 release-gate pillars, heals placement/profiles/lore/hygiene idempotently, and heals all 6 shipped cast packs", () => {
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [
        { id: "room.c04_concourse", name: "Concourse", zone: "public", tags: [], details: [] },
        { id: "room.c05_registry", name: "Registry", zone: "public", tags: [], details: [] },
      ],
    });

    const broken: JsonValue = {
      manifest: { id: "tacsim.cast.unit_test", version: 1, kind: "campaign_seed" },
      entries: {
        "lore.empty": { kind: "lore", def: { tag: "", entries: [] } },
        "npc.unnamed": {
          kind: "npc",
          def: {
            name: "",
            room_pack: "neighborhood.nonexistent",
            room: "room.missing",
            tier: "minor",
            tags: ["dangling_tag"],
            profile: { persona: "Hi", speech_style: "", interfaces: ["quest"], command_refs: [], fallback: [] },
          },
        },
        "npc.clone_a": {
          kind: "npc",
          def: {
            name: "Clone A",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c05_registry",
            tier: "minor",
            tags: [],
            profile: {
              persona: "Same exact corridor dockside dispatcher prose across both records.",
              speech_style: "Crisp.",
              interfaces: [],
              command_refs: [],
              fallback: ["Ready."],
            },
          },
        },
        "npc.clone_b": {
          kind: "npc",
          def: {
            name: "Clone B",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c05_registry",
            tier: "minor",
            tags: [],
            profile: {
              persona: "Same exact corridor dockside dispatcher prose across both records.",
              speech_style: "Crisp.",
              interfaces: [],
              command_refs: [],
              fallback: ["Ready."],
            },
          },
        },
      },
    };

    const before = analyzeCastPackReleaseGate(broken, cat);
    expect(before.readyForRelease).toBe(false);
    expect(before.errorCount).toBeGreaterThanOrEqual(3);
    expect(before.pillars).toHaveLength(4);
    expect(before.autoFixableCount).toBeGreaterThan(0);

    const healed = healCastPackFull(broken, cat);
    expect(healed.changed).toBe(true);
    expect(healed.placementRepaired).toBe(3);
    expect(healed.profilesEnriched).toBe(3);
    expect(healed.lorePoolsSeeded).toBe(1);
    expect(healed.afterReadiness.readyForRelease).toBe(true);
    expect(healed.afterReadiness.grade).toBe("A");
    expect(healed.afterReadiness.errorCount).toBe(0);
    expect(healed.afterReadiness.warningCount).toBe(0);
    expect(healCastPackFull(healed.doc, cat).changed).toBe(false);

    // Real shipped repository cast packs
    const castDir = resolve(process.cwd(), "../crates/tacsim/content/cast");
    const files = readdirSync(castDir).filter((f) => f.endsWith(".json")).sort();
    expect(files.length).toBeGreaterThanOrEqual(6);
    for (const file of files) {
      const doc = JSON.parse(readFileSync(resolve(castDir, file), "utf8")) as JsonValue;
      const res = healCastPackFull(doc, null);
      expect(res.afterReadiness.readyForRelease, file).toBe(true);
      expect(res.afterReadiness.grade, file).toBe("A");
      expect(res.afterReadiness.errorCount, file).toBe(0);
      expect(healCastPackFull(res.doc, null).changed, file).toBe(false);
    }
  });

  it("audits catalog-wide NPC & Hub staffing coverage, unstaffed ports, and role pools (PR 253)", () => {
    const empty = auditCatalogCastCoverage(null);
    expect(empty.readyForRelease).toBe(true);
    expect(empty.coverageScore).toBe(100);
    expect(empty.totalStations).toBe(0);

    const cat = {
      ports: [
        { id: "ceres", venue: "neighborhood.ceres_freeport", location: "ceres", area: "neighborhood.ceres_freeport", rooms: {}, orgs: [], vendors: [] },
        { id: "empty_port", venue: "neighborhood.empty_port", location: "empty", area: "neighborhood.empty_port", rooms: {}, orgs: [], vendors: [] },
      ],
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          name: "Ceres Freeport",
          version: 4,
          latched_version: 4,
          rooms: [{ id: "room.c01", name: "Berth", zone: "docks", tags: [], details: [] }],
        },
        {
          pack_id: "neighborhood.empty_port",
          name: "Empty Port",
          version: 1,
          latched_version: null,
          rooms: [{ id: "room.e01", name: "Dock", zone: "docks", tags: [], details: [] }],
        },
      ],
      npcs: [
        {
          pack_id: "tacsim.cast.ceres",
          entry_id: "npc.a",
          name: "Kessler",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c01",
          tier: "minor",
          role: "station",
          interfaces: [],
          command_refs: [],
          tags: [],
          quest_count: 0,
          code_bound: false,
          code_bindings: [],
          latched: false,
        },
      ],
    } as unknown as CatalogData;

    const rep = auditCatalogCastCoverage(cat);
    expect(rep.unstaffedPortHubCount).toBe(1);
    expect(rep.understaffedStationCount).toBe(1);
    expect(rep.findings.some((f) => f.code === "UNSTAFFED_PORT_HUB")).toBe(true);
    expect(rep.findings.some((f) => f.code === "MISSING_CREW_POOL")).toBe(true);
    expect(rep.markdown).toContain("### Catalog NPC & Hub Staffing Coverage Matrix");
  });
});
