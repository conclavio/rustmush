import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  auditWorkspaceCrossPackRefs,
  buildEffectiveWorkspaceCatalog,
  crossPackFindingKey,
  syncWorkspaceCrossPackRefs,
  type CrossPackOverlayFileInput,
} from "./staged-catalog-overlay";

describe("staged-catalog-overlay", () => {
  it("validates brand-new staged station + cast + unit + space_fit with zero false positives", () => {
    const staged: CrossPackOverlayFileInput[] = [
      {
        id: "neighborhood.new_outpost",
        repoPath: "atlas/neighborhood.new_outpost.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "neighborhood.new_outpost", version: 1, kind: "neighborhood" },
          entries: {
            "room.o01_dock": { kind: "room", def: { name: "Dock", zone: "public" } },
            "room.o02_concourse": { kind: "room", def: { name: "Outpost Concourse", zone: "public" } },
          },
        },
      },
      {
        id: "tacsim.cast.new_outpost",
        repoPath: "cast/new_outpost.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.cast.new_outpost", version: 1, kind: "campaign_seed" },
          entries: {
            "npc.warden": {
              kind: "npc",
              def: { name: "Warden", room_pack: "neighborhood.new_outpost", room: "room.o02_concourse", tier: "minor", profile: {} },
            },
          },
        },
      },
      {
        id: "tacsim.unit.new_frigate",
        repoPath: "units/new_frigate.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.unit.new_frigate", version: 1, kind: "rules_definition" },
          entries: {
            "tacsim.unit.new_frigate": { kind: "unit", def: { label: "New Frigate", class: "ship" } },
          },
        },
      },
      {
        id: "tacsim.space.fits",
        repoPath: "space/fits.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.space.fits", version: 1, kind: "rules_definition" },
          entries: {
            "fit.new_frigate": { kind: "space_fit", def: { hull: "tacsim.unit.new_frigate" } },
          },
        },
      },
    ];

    const eff = buildEffectiveWorkspaceCatalog(staged, null);
    expect(eff.summary.overlaidStationCount).toBe(1);
    expect(eff.summary.overlaidNpcCount).toBe(1);
    expect(eff.summary.overlaidUnitCount).toBe(1);

    const audit = auditWorkspaceCrossPackRefs(staged, null);
    expect(audit.clean).toBe(true);
    expect(audit.brokenLinksCount).toBe(0);
    expect(audit.totalLinksChecked).toBe(2);
    expect(audit.consistencyScore).toBe(100);
  });

  it("audits real shipped Ceres station, cast, goods, and industry packs cleanly together", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const load = (rel: string): JsonValue =>
      JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue;

    const staged: CrossPackOverlayFileInput[] = [
      {
        id: "neighborhood.ceres_freeport",
        repoPath: "atlas/neighborhood.ceres_freeport.json",
        baselineDoc: load("atlas/neighborhood.ceres_freeport.json"),
        currentDoc: load("atlas/neighborhood.ceres_freeport.json"),
      },
      {
        id: "tacsim.cast.ceres_freeport",
        repoPath: "cast/ceres_freeport.json",
        baselineDoc: load("cast/ceres_freeport.json"),
        currentDoc: load("cast/ceres_freeport.json"),
      },
      {
        id: "tacsim.market.goods",
        repoPath: "market/goods.json",
        baselineDoc: load("market/goods.json"),
        currentDoc: load("market/goods.json"),
      },
      {
        id: "tacsim.industry.recipes",
        repoPath: "industry/recipes-v2.json",
        baselineDoc: load("industry/recipes-v2.json"),
        currentDoc: load("industry/recipes-v2.json"),
      },
    ];

    const audit = auditWorkspaceCrossPackRefs(staged, null);
    expect(audit.totalLinksChecked).toBeGreaterThanOrEqual(20);
    expect(audit.brokenLinksCount).toBe(0);
    expect(audit.clean).toBe(true);
    expect(syncWorkspaceCrossPackRefs(staged, null).synced).toBe(false);
  });

  it("takes the relay pair of the shipped manufacture pack for the foundry's own product (B-385)", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const load = (rel: string): JsonValue =>
      JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue;
    const findings = (id: string, change: (def: Record<string, Array<{ commodity: string }>>) => void) => {
      const doc = load("relays/manufacture-v1.json") as unknown as {
        manifest: { id: string };
        entries: Record<string, { def: Record<string, Array<{ commodity: string }>> }>;
      };
      doc.manifest.id = id;
      change(doc.entries.private_pair!.def);
      const goods = load("market/goods.json");
      return auditWorkspaceCrossPackRefs(
        [
          { id: "tacsim.market.goods", repoPath: "market/goods.json", baselineDoc: goods, currentDoc: goods },
          { id, repoPath: "relays/manufacture-v1.json", baselineDoc: null, currentDoc: doc as unknown as JsonValue },
        ],
        null,
      ).findings.map((f) => `${f.code} ${f.targetRef}`);
    };
    const same = () => {};
    expect(findings("tacsim.relay.manufacture", same)).toEqual([]);
    expect(findings("tacsim.relay.manufacture", (def) => { def.inputs![0]!.commodity = "relay_blanc"; })).toEqual([
      "INDUSTRY_UNKNOWN_GOOD relay_blanc",
    ]);
    expect(findings("tacsim.industry.other", same)).toEqual(["INDUSTRY_UNKNOWN_GOOD relay_pair"]);
  });

  describe("B-160: the sync follows a known rename and never guesses", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const load = (rel: string): JsonValue =>
      JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue;
    type Entries = { entries: Record<string, { def: Record<string, unknown> }> };
    const staged = (change: (cast: Entries, station: Entries) => void): CrossPackOverlayFileInput[] => {
      const paths = {
        "neighborhood.ceres_freeport": "atlas/neighborhood.ceres_freeport.json",
        "tacsim.cast.ceres_freeport": "cast/ceres_freeport.json",
        "tacsim.quests.first_steps": "quests/first_steps.json",
      };
      const files = Object.entries(paths).map(([id, repoPath]) => ({
        id, repoPath, baselineDoc: load(repoPath), currentDoc: load(repoPath),
      }));
      change(files[1]!.currentDoc as unknown as Entries, files[0]!.currentDoc as unknown as Entries);
      return files;
    };
    const renameKey = (doc: Entries, from: string, to: string) => {
      doc.entries[to] = doc.entries[from]!;
      delete doc.entries[from];
    };
    const giverOf = (docs: Array<{ id: string; nextDoc: JsonValue }>) =>
      Object.values((docs.find((d) => d.id === "tacsim.quests.first_steps")!.nextDoc as unknown as Entries).entries)
        .map((e) => e.def.npc);

    it("rewires a quest to the giver's new id when the name stayed", () => {
      const files = staged((cast) => renameKey(cast, "npc.oduya", "npc.harbormaster"));
      const res = syncWorkspaceCrossPackRefs(files, null);
      expect(res.synced).toBe(true);
      expect(giverOf(res.updatedDocs)).toContain("npc.harbormaster");
      expect(res.reportAfter.findings.filter((x) => x.targetRef === "npc.oduya")).toEqual([]);
    });

    it("keeps the finding open for a removed giver, and takes the author's choice", () => {
      const files = staged((cast) => delete cast.entries["npc.oduya"]);
      const open = auditWorkspaceCrossPackRefs(files, null).findings.filter((x) => x.targetRef === "npc.oduya");
      expect(open).toHaveLength(1);
      expect(open[0]).toMatchObject({ autoSyncable: false, suggestedTarget: "", causedByStagedEdit: true });
      expect(open[0]!.candidates).toContain("npc.akintola");

      const guess = syncWorkspaceCrossPackRefs(files, null);
      expect(guess.updatedDocs.map((d) => d.id)).not.toContain("tacsim.quests.first_steps");
      expect(guess.reportAfter.brokenLinksCount).toBeGreaterThan(0);

      const key = crossPackFindingKey(open[0]!);
      expect(syncWorkspaceCrossPackRefs(files, null, { [key]: "npc.nobody" }).questRefsSynced).toBe(0);
      const res = syncWorkspaceCrossPackRefs(files, null, { [key]: "npc.akintola" });
      expect(res.questRefsSynced).toBe(1);
      expect(giverOf(res.updatedDocs)).not.toContain("npc.oduya");
    });

    it("does not move an NPC out of a removed room to some other room", () => {
      const files = staged((cast, station) => {
        const room = cast.entries["npc.oduya"]!.def.room as string;
        delete station.entries[room];
      });
      const res = syncWorkspaceCrossPackRefs(files, null);
      expect(res.npcRoomsSynced).toBe(0);
      const open = res.reportAfter.findings.find((x) => x.sourceEntryId === "npc.oduya")!;
      expect(open.autoSyncable).toBe(false);
      const target = open.candidates[0]!;
      const chosen = syncWorkspaceCrossPackRefs(files, null, { [crossPackFindingKey(open)]: target });
      expect(chosen.npcRoomsSynced).toBe(1);
      expect(chosen.reportAfter.findings.some((x) => x.sourceEntryId === "npc.oduya")).toBe(false);
    });
  });
});
