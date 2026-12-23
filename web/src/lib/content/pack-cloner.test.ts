import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  cloneDocumentWithNewSlug,
  cloneVariantFamilyBatch,
  cloneWithFreshEntryIds,
  parseVariantFamilySpecs,
  previewCloneTarget,
  verifyClonedPack,
} from "./pack-cloner";

describe("pack-cloner", () => {
  it("clones a unit pack with remapped manifest id, unit entry key, label, and reset version/digest", () => {
    const unitDoc = {
      manifest: { id: "tacsim.pack.corvette", version: 5, kind: "rules_definition", digest: "deadbeef" },
      entries: {
        "tacsim.unit.corvette": {
          kind: "unit",
          def: { label: "Republic Corvette", class: "capital" },
        },
      },
    };
    const res = cloneDocumentWithNewSlug(
      unitDoc,
      "tacsim.pack.corvette",
      "units/corvette.json",
      "corvette_escort",
      "Belt Escort Corvette",
    );
    expect(res.primary.id).toBe("tacsim.pack.corvette_escort");
    expect(res.primary.repoPath).toBe("units/corvette_escort.json");
    expect(res.primary.tab).toBe("units");

    const cloned = res.primary.doc as {
      manifest: { id: string; version: number; digest: string };
      entries: Record<string, { def: { label: string } }>;
    };
    expect(cloned.manifest.id).toBe("tacsim.pack.corvette_escort");
    expect(cloned.manifest.version).toBe(1);
    expect(cloned.manifest.digest).toBe("0".repeat(64));
    expect(cloned.entries["tacsim.unit.corvette_escort"]?.def.label).toBe("Belt Escort Corvette");
    expect(cloned.entries["tacsim.unit.corvette"]).toBeUndefined();
  });

  it("clones a station neighborhood pack, rewrites internal neighborhood refs, and updates station display name", () => {
    const stDoc = {
      manifest: { id: "neighborhood.ceres_freeport", version: 12, kind: "neighborhood", digest: "abc" },
      entries: {
        neighborhood: { kind: "neighborhood", def: { name: "Ceres Freeport" } },
        "site.main": { kind: "site", def: { name: "Ceres Freeport" } },
        "room.c01": {
          kind: "room",
          def: { name: "Dock", link: "neighborhood.ceres_freeport.room.c02" },
        },
      },
    };
    const res = cloneDocumentWithNewSlug(
      stDoc,
      "neighborhood.ceres_freeport",
      "atlas/neighborhood.ceres_freeport.json",
      "pallas_hub",
      "Pallas Transit Hub",
    );
    expect(res.primary.id).toBe("neighborhood.pallas_hub");
    expect(res.primary.repoPath).toBe("atlas/neighborhood.pallas_hub.json");
    const cloned = res.primary.doc as {
      entries: {
        neighborhood: { def: { name: string } };
        "site.main": { def: { name: string } };
        "room.c01": { def: { link: string } };
      };
    };
    expect(cloned.entries["room.c01"].def.link).toBe("neighborhood.pallas_hub.room.c02");
    expect(cloned.entries.neighborhood.def.name).toBe("Pallas Transit Hub");
    expect(cloned.entries["site.main"].def.name).toBe("Pallas Transit Hub");
  });

  it("clones atlas/region.* biome packs with corridor tab, region.* id, and locality.* remap", () => {
    const preview = previewCloneTarget(
      "region.ceres_freeport",
      "atlas/region.ceres_freeport.json",
      "vesta_port",
    );
    expect(preview.newId).toBe("region.vesta_port");
    expect(preview.newRepoPath).toBe("atlas/region.vesta_port.json");
    expect(preview.tab).toBe("corridor");

    const regDoc = {
      manifest: { id: "region.ceres_freeport", version: 2, kind: "region", digest: "abc" },
      entries: {
        "region.ceres_freeport": { kind: "region", def: { name: "Ceres" } },
        "locality.ceres_freeport": {
          kind: "locality",
          def: { region: "region.ceres_freeport", name: "Ceres Freeport" },
        },
      },
    };
    const res = cloneDocumentWithNewSlug(
      regDoc,
      "region.ceres_freeport",
      "atlas/region.ceres_freeport.json",
      "vesta_port",
      "Vesta Port",
    );
    const cloned = res.primary.doc as {
      manifest: { id: string; version: number };
      entries: Record<string, { def: { name: string; region?: string } }>;
    };
    expect(res.primary.tab).toBe("corridor");
    expect(cloned.manifest.id).toBe("region.vesta_port");
    expect(cloned.entries["region.vesta_port"]?.def.name).toBe("Vesta Port");
    expect(cloned.entries["locality.vesta_port"]?.def.region).toBe("region.vesta_port");
    expect(cloned.entries["locality.vesta_port"]?.def.name).toBe("Vesta Port");
    expect(cloned.entries["region.ceres_freeport"]).toBeUndefined();
  });

  it("remaps entry IDs cleanly without collisions for weapon, sensor, arena, recipe, and prefixed cast packs", () => {
    const wpnDoc = {
      manifest: { id: "tacsim.pack.cannon_105", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.weapon.cannon_105": { kind: "weapon", def: { label: "105 mm cannon" } },
      },
    };
    const wpnRes = cloneDocumentWithNewSlug(
      wpnDoc,
      "tacsim.pack.cannon_105",
      "weapons/cannon_105.json",
      "rail_120",
      "120 mm railgun",
    );
    const wpnEntries = (wpnRes.primary.doc as { entries: Record<string, { def: { label: string } }> }).entries;
    expect(wpnEntries["tacsim.weapon.rail_120"]?.def.label).toBe("120 mm railgun");
    expect(wpnEntries["tacsim.weapon.cannon_105"]).toBeUndefined();

    const arenaDoc = {
      manifest: { id: "tacsim.pack.proving_ground", version: 5, kind: "campaign_seed" },
      entries: {
        "tacsim.arena.proving_ground": { kind: "arena", def: { label: "The Proving Ground" } },
      },
    };
    const arenaRes = cloneDocumentWithNewSlug(
      arenaDoc,
      "tacsim.pack.proving_ground",
      "arenas/proving_ground.json",
      "mare_crater",
      "Mare Crater Basin",
    );
    const arenaEntries = (arenaRes.primary.doc as { entries: Record<string, { def: { label: string } }> }).entries;
    expect(arenaEntries["tacsim.arena.mare_crater"]?.def.label).toBe("Mare Crater Basin");
    expect(arenaEntries["tacsim.arena.proving_ground"]).toBeUndefined();

    const castDoc = {
      manifest: { id: "tacsim.cast.vesta_outpost", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.vesta_outpost_dockmaster": { kind: "npc", def: { name: "Dockmaster" } },
        "npc.vesta_outpost_factor": { kind: "npc", def: { name: "Factor" } },
      },
    };
    const castRes = cloneDocumentWithNewSlug(
      castDoc,
      "tacsim.cast.vesta_outpost",
      "cast/vesta_outpost.json",
      "pallas_hub",
    );
    const castEntries = (castRes.primary.doc as { entries: Record<string, unknown> }).entries;
    expect(castRes.primary.id).toBe("tacsim.cast.pallas_hub");
    expect(castEntries["npc.pallas_hub_dockmaster"]).toBeDefined();
    expect(castEntries["npc.pallas_hub_factor"]).toBeDefined();
    expect(castEntries["npc.vesta_outpost_dockmaster"]).toBeUndefined();
  });

  it("handles full repo paths, flat tools, plants, and compound .envelope.json / .manifest.json mind suffixes", () => {
    const toolDoc = { version: 1, id: "tacsim.tool.drill_core_mk1", label: "Mk1 core drill" };
    const toolRes = cloneDocumentWithNewSlug(
      toolDoc,
      "tacsim.tool.drill_core_mk1",
      "crates/tacsim/content/tools/drill_core_mk1.json",
      "drill_core_mk2",
      "Mk2 Core Drill",
    );
    expect(toolRes.primary.id).toBe("tacsim.tool.drill_core_mk2");
    expect(toolRes.primary.repoPath).toBe("tools/drill_core_mk2.json");
    const clonedTool = toolRes.primary.doc as { id: string; label: string };
    expect(clonedTool.id).toBe("tacsim.tool.drill_core_mk2");
    expect(clonedTool.label).toBe("Mk2 Core Drill");

    const envDoc = { id: "line_tank", name: "Line Tank", rated_class: "I" };
    const envRes = cloneDocumentWithNewSlug(
      envDoc,
      "minds/line_tank.envelope.json",
      "minds/line_tank.envelope.json",
      "heavy_escort",
      "Heavy Escort Doctrine",
    );
    expect(envRes.primary.id).toBe("minds/heavy_escort.envelope.json");
    expect(envRes.primary.repoPath).toBe("minds/heavy_escort.envelope.json");
    const clonedEnv = envRes.primary.doc as { id: string; name: string };
    expect(clonedEnv.id).toBe("heavy_escort");
    expect(clonedEnv.name).toBe("Heavy Escort Doctrine");
  });

  it("renames single-entry industry recipe keys without mangling commodity IDs and matches suffixes case-insensitively", () => {
    const recipeDoc = {
      manifest: { id: "tacsim.pack.iron", version: 3, kind: "rules_definition", digest: "abc" },
      entries: {
        iron: {
          kind: "recipe",
          def: {
            label: "Iron smelting",
            inputs: [{ commodity: "iron_ore", units: 4 }],
            outputs: [
              { commodity: "refined_iron", units: 2 },
              { commodity: "tacsim.hull_kit.iron", units: 1 },
            ],
            work_units: 3,
          },
        },
      },
    };
    const res = cloneDocumentWithNewSlug(
      recipeDoc,
      "tacsim.pack.iron",
      "industry/iron.json",
      "alloy_plates",
      "Alloy Plates",
    );
    const cloned = res.primary.doc as {
      entries: Record<
        string,
        { def: { label: string; inputs: Array<{ commodity: string }>; outputs: Array<{ commodity: string }> } }
      >;
    };
    expect(cloned.entries.alloy_plates).toBeDefined();
    expect(cloned.entries.iron).toBeUndefined();
    expect(cloned.entries.alloy_plates!.def.inputs[0]!.commodity).toBe("iron_ore");
    expect(cloned.entries.alloy_plates!.def.outputs[0]!.commodity).toBe("refined_iron");
    expect(cloned.entries.alloy_plates!.def.outputs[1]!.commodity).toBe("tacsim.hull_kit.alloy_plates");

    const upperRhai = previewCloneTarget("minds/SCOUT.RHAI", "minds/SCOUT.RHAI", "escort_v2");
    expect(upperRhai.newRepoPath).toBe("minds/escort_v2.rhai");
    expect(upperRhai.newId).toBe("minds/escort_v2.rhai");
  });

  const shipped = (rel: string) =>
    JSON.parse(readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content", rel), "utf8"));

  /** Each string value of a document, with the field it stands in. */
  function strings(value: unknown, field = "", out: Array<[string, string]> = []): Array<[string, string]> {
    if (typeof value === "string") out.push([field, value]);
    else if (Array.isArray(value)) for (const item of value) strings(item, field, out);
    else if (value && typeof value === "object") {
      for (const [k, v] of Object.entries(value)) strings(v, k, out);
    }
    return out;
  }

  it("renames only entry ids and references to them when it clones the shipped lane (B-182)", () => {
    const lane = shipped("lane/ceres_phobos.json");
    const clone = cloneWithFreshEntryIds(lane, lane.manifest.id, "lane/ceres_phobos.json", "outpost");
    const doc = clone.result.primary.doc as typeof lane;
    expect(clone.verification.collidingEntryIds).toEqual([]);
    expect(Object.keys(doc.entries)).toHaveLength(Object.keys(lane.entries).length);
    expect(doc.entries.outpost_ceres_port.def.location).toBe("outpost_ceres_freeport");
    expect(doc.entries.outpost_ceres_port.def.routes.luna).toEqual(["outpost_ceres_aitken"]);

    const before = strings(lane.entries);
    const after = strings(doc.entries);
    const changed = after.filter(([, value], i) => value !== before[i]![1]);
    expect(changed.length).toBeGreaterThan(50);
    for (const [field, value] of changed) {
      expect(doc.entries, `${field}: ${value}`).toHaveProperty([value]);
    }
    // Outside ids and organizations keep their names.
    expect(doc.entries.outpost_ceres_port.def.area).toBe(lane.entries.ceres_port.def.area);
    expect(doc.entries.outpost_ceres_port.def.venue).toBe("ceres");
    expect(doc.entries.outpost_ceres_port.def.orgs).toEqual(lane.entries.ceres_port.def.orgs);
  });

  it("leaves the goods of a cloned recipe pack alone (B-182)", () => {
    const recipes = shipped("industry/recipes-v2.json");
    const clone = cloneWithFreshEntryIds(recipes, recipes.manifest.id, "industry/recipes-v2.json", "outpost");
    const doc = clone.result.primary.doc as typeof recipes;
    expect(Object.keys(doc.entries).every((key) => key.startsWith("outpost_"))).toBe(true);
    expect(Object.values(doc.entries)).toEqual(Object.values(recipes.entries));
  });

  it("makes the quests of a cloned chain follow each other, not the source pack", () => {
    const chain = shipped("quests/guided_onboarding.json");
    const rel = "quests/guided_onboarding.json";
    const id = chain.manifest.id as string;
    const linksOf = (doc: unknown) =>
      strings(doc).filter(([field, value]) => field === "quest" && value.includes("/")).map(([, value]) => value);
    expect(linksOf(chain)).toHaveLength(6);
    const batch = cloneVariantFamilyBatch(chain, id, rel, parseVariantFamilySpecs("east, west")).combinedWizardResult!;
    const clones = [
      cloneWithFreshEntryIds(chain, id, rel, "outpost").result.primary,
      batch.primary,
      ...(batch.companions ?? []),
    ];
    expect(clones).toHaveLength(3);
    for (const clone of clones) {
      const entries = Object.keys((clone.doc as typeof chain).entries);
      expect(linksOf(clone.doc)).toHaveLength(6);
      for (const link of linksOf(clone.doc)) {
        const [pack, entry] = link.split("/");
        expect(pack).toBe(clone.id);
        expect(entries).toContain(entry);
      }
    }
  });

  it("gives each room of a cloned station a fresh id and leaves its prose alone", () => {
    const ceresDoc = shipped("atlas/neighborhood.ceres_freeport.json");
    const verified = cloneWithFreshEntryIds(
      ceresDoc,
      "neighborhood.ceres_freeport",
      "atlas/neighborhood.ceres_freeport.json",
      "vesta_freeport",
    );
    expect(verified.renamedEntryCount).toBeGreaterThan(20);
    expect(verified.verification.collidingEntryIds).toEqual([]);
    expect(verified.verification.leakedSlugPaths).toEqual([]);
    expect(verified.verification.readyToStage).toBe(true);
    const prose = (doc: unknown) => strings(doc).filter(([, value]) => value.includes(" "));
    expect(prose(verified.result.primary.doc)).toEqual(prose(ceresDoc));

    // Pack-ID collision guard catches duplicate staged pack
    const dupCheck = verifyClonedPack(
      ceresDoc,
      "neighborhood.ceres_freeport",
      "atlas/neighborhood.ceres_freeport.json",
      verified.result,
      null,
      [{ id: "neighborhood.vesta_freeport", repoPath: "atlas/neighborhood.vesta_freeport.json", currentDoc: null }],
    );
    expect(dupCheck.packIdCollision).toBe(true);
    expect(dupCheck.readyToStage).toBe(false);
  });

  it("batch-clones a multi-tier variant family while guarding intra-batch and workspace collisions (PR 250)", () => {
    const specs = parseVariantFamilySpecs("vesta_mk2:Vesta Mk II, vesta_mk3:Vesta Mk III, vesta_mk2:Dup");
    expect(specs).toHaveLength(3);
    const srcDoc = {
      manifest: { id: "tacsim.pack.vesta_mk1", version: 2, kind: "rules_definition", requires: [] },
      entries: {
        "tacsim.weapon.vesta_mk1": {
          kind: "weapon",
          def: {
            label: "Vesta Mk I",
            family: "direct",
            ammunition: "tacsim.ammunition.he_105",
            cycle_ms: 4000,
            heat_per_shot: 8,
            accuracy: { base_permille: 700, range_band_m: [600, 1200, 1800] },
          },
        },
      },
    };
    const batch = cloneVariantFamilyBatch(
      srcDoc,
      "tacsim.pack.vesta_mk1",
      "weapons/vesta_mk1.json",
      specs,
      null,
      [],
    );
    expect(batch.requestedCount).toBe(3);
    expect(batch.readyCount).toBe(2);
    expect(batch.duplicateTargetCount).toBe(1);
    expect(batch.combinedWizardResult?.primary.id).toBe("tacsim.pack.vesta_mk2");
    expect(batch.combinedWizardResult?.companions).toHaveLength(1);
    expect(batch.combinedWizardResult?.companions[0]?.id).toBe("tacsim.pack.vesta_mk3");
    expect(batch.markdownSummary).toContain("### Variant Family Clone Batch");
  });
});
