import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeRegionBiomeReadiness,
  auditCatalogRegionAtlas,
  CANONICAL_2350_BANNED_TERMS,
  healRegionBiomePack,
  isRegionBiomePackDoc,
} from "./region-biome-audit";
import { buildNewStationDraft, previewWizardDraftQuality } from "./studio-wizards";
import {
  analyzeWorkspaceQualityRollup,
  detectWorkspacePackDomain,
  healWorkspaceStagedPacks,
} from "./workspace-quality-rollup";

describe("region-biome-audit", () => {
  it("audits all 15 shipped atlas/region.*.json packs cleanly at Grade A 100%", () => {
    const atlasDir = path.resolve(process.cwd(), "../crates/tacsim/content/atlas");
    const files = readdirSync(atlasDir)
      .filter((f) => f.startsWith("region.") && f.endsWith(".json"))
      .sort();
    expect(files.length).toBeGreaterThanOrEqual(15);

    for (const file of files) {
      const doc = JSON.parse(readFileSync(path.join(atlasDir, file), "utf8")) as JsonValue;
      expect(detectWorkspacePackDomain(doc, `atlas/${file}`)).toBe("region");
      const rep = analyzeRegionBiomeReadiness(doc);
      expect(rep.errorCount, `${file} should have 0 errors`).toBe(0);
      expect(rep.warningCount, `${file} should have 0 warnings`).toBe(0);
      expect(rep.grade, `${file} should be Grade A`).toBe("A");
      expect(rep.readinessScore, `${file} should score 100%`).toBe(100);
      expect(rep.readyForRelease, `${file} should be release ready`).toBe(true);
    }
  });

  it("detects broken region/locality invariants and heals strictly idempotently to Grade A 100%", () => {
    const broken: JsonValue = {
      manifest: { id: "region.broken_test", kind: "atlas_region", version: 1, requires: [] },
      entries: {
        "region.broken_test": {
          kind: "region",
          def: {
            name: "",
            kind: "void",
            extent: [[50, 50], [10, 10]],
            ground_resolution_cm: 10,
            background: { surface: "", relief_period_cm: 0, seed: 0 },
            theme: { name: "", banned: ["warp", "  WARP  ", "custom_term"], pov_rules: "" },
          },
        },
        "locality.bad_site": {
          kind: "locality",
          def: {
            name: "  ",
            kind: "unknown_kind",
            region: "region.missing",
            footprint: [[0, 0], [900, 0], [900, 900]],
          },
        },
      },
    };

    const before = analyzeRegionBiomeReadiness(broken);
    expect(before.grade).toBe("F");
    expect(before.readyForRelease).toBe(false);
    expect(before.errorCount).toBe(6);
    expect(before.warningCount).toBe(3);

    const heal1 = healRegionBiomePack(broken);
    expect(heal1.changed).toBe(true);
    expect(heal1.afterReadiness.grade).toBe("A");
    expect(heal1.afterReadiness.readinessScore).toBe(100);
    expect(heal1.afterReadiness.errorCount).toBe(0);
    expect(heal1.afterReadiness.warningCount).toBe(0);
    expect(heal1.afterReadiness.bannedTermCount).toBe(CANONICAL_2350_BANNED_TERMS.length + 1);

    const heal2 = healRegionBiomePack(heal1.doc);
    expect(heal2.changed).toBe(false);
    expect(heal2.totalActions).toBe(0);
  });

  it("synthesizes a valid region entry when pack entries are empty", () => {
    const empty: JsonValue = {
      manifest: { id: "region.new_frontier", kind: "atlas_region", version: 1, requires: [] },
      entries: {},
    };
    const before = analyzeRegionBiomeReadiness(empty);
    expect(before.findings.map((f) => f.code)).toContain("MISSING_REGION_ENTRY");

    const heal = healRegionBiomePack(empty);
    expect(heal.synthesizedRegions).toBe(1);
    expect(heal.afterReadiness.grade).toBe("A");
    expect(heal.afterReadiness.readinessScore).toBe(100);
    expect(healRegionBiomePack(heal.doc).changed).toBe(false);
  });

  it("keeps corridor precedence over region entries and audits 3/3 wizard station+cast+region files", () => {
    const corridorWithRegion: JsonValue = {
      manifest: { id: "tacsim.lane.test", kind: "rules_definition", version: 1, requires: [] },
      entries: {
        sol: { kind: "region", def: { name: "Sol System", kind: "system" } },
        port_a: { kind: "port", def: { name: "Port A", location: "a", venue: "a", area: "neighborhood.a" } },
      },
    };
    expect(detectWorkspacePackDomain(corridorWithRegion, "lane/test.json")).toBe("corridor");

    const wiz = buildNewStationDraft({
      slug: "vesta_outpost",
      name: "Vesta Outpost",
      archetype: "orbital_hub",
      // One deck: the wizard joins two with the `lift` mode, which the atlas refuses (53a, B-016).
      decks: 1,
      includeStarterCast: true,
      includeRegionPack: true,
    });
    const prev = previewWizardDraftQuality(wiz, null);
    expect(prev.fileCount).toBe(3);
    expect(prev.auditedCount).toBe(3);
    expect(prev.rollup.unsupportedFiles).toBe(0);
    expect(prev.rollup.rows.map((r) => r.domain).sort()).toEqual(["cast", "region", "station"]);
    expect(prev.rollup.overallGrade).toBe("A");
    expect(prev.crossPack.grade).toBe("A");
    expect(prev.clientAuditsClean).toBe(true);

    const brokenRegion: JsonValue = {
      manifest: { id: "region.broken_batch", kind: "atlas_region", version: 1, requires: [] },
      entries: {},
    };
    const batch = [
      { id: "region.broken_batch", repoPath: "atlas/region.broken_batch.json", baselineDoc: null, currentDoc: brokenRegion },
    ];
    const roll = analyzeWorkspaceQualityRollup(batch, null);
    expect(roll.rows[0]!.domain).toBe("region");
    expect(roll.totalErrors).toBeGreaterThan(0);

    const healed = healWorkspaceStagedPacks(batch, null);
    expect(healed.healedFilesCount).toBe(1);
    expect(healed.reportAfter.overallGrade).toBe("A");
    expect(healed.reportAfter.overallScore).toBe(100);
  });

  it("audits all 15 shipped atlas/region.*.json packs as a unified Celestial Body & Biome Atlas", () => {
    const atlasDir = path.resolve(process.cwd(), "../crates/tacsim/content/atlas");
    const files = readdirSync(atlasDir)
      .filter((f) => f.startsWith("region.") && f.endsWith(".json"))
      .sort();
    const packs = files.map((file) => ({
      packId: `atlas/${file}`,
      doc: JSON.parse(readFileSync(path.join(atlasDir, file), "utf8")) as JsonValue,
    }));

    const atlas = auditCatalogRegionAtlas(packs);
    expect(atlas.totalPacks).toBe(15);
    expect(atlas.readyPackCount).toBe(15);
    expect(atlas.blockedPackCount).toBe(0);
    expect(atlas.totalRegions).toBe(15);
    expect(atlas.totalLocalities).toBe(13);
    expect(atlas.packsWithoutLocalityCount).toBe(2);
    expect(atlas.themeCompliantPackCount).toBe(15);
    expect(atlas.distinctBodies).toEqual([
      "ceres",
      "deimos",
      "kirkwood",
      "luna",
      "mars",
      "mercury",
      "phobos",
      "titan",
      "vesta",
    ]);
    expect(atlas.distinctSurfaces).toEqual(["regolith"]);
    expect(atlas.bodySummaries[0]?.body).toBe("ceres");
    expect(atlas.bodySummaries[0]?.packCount).toBe(7);
    expect(atlas.errorCount).toBe(0);
    expect(atlas.warningCount).toBe(3);
    expect(atlas.findings.map((f) => f.code)).toEqual([
      "PACK_WITHOUT_LOCALITY",
      "PACK_WITHOUT_LOCALITY",
      "NARROW_SURFACE_BIOME_VARIETY",
    ]);
    expect(atlas.atlasScore).toBe(82);
    expect(atlas.grade).toBe("B");
    expect(atlas.markdownReport).toContain("## Region Biome Atlas & Celestial Body Coverage Matrix");
    expect(atlas.markdownReport).toContain("`ceres`");
    expect(atlas.markdownReport).toContain("atlas/region.kirkwood_depot.json");
  });

  it("reports EMPTY_REGION_ATLAS Grade F (0%) when empty and filters out corridor lane packs", () => {
    const corridorWithRegion: JsonValue = {
      manifest: { id: "tacsim.lane.test", kind: "rules_definition", version: 1, requires: [] },
      entries: {
        sol: { kind: "region", def: { name: "Sol System", kind: "system" } },
        port_a: { kind: "port", def: { name: "Port A", location: "a" } },
      },
    };
    expect(isRegionBiomePackDoc(corridorWithRegion)).toBe(false);
    const empty = auditCatalogRegionAtlas([{ packId: "corridor/test.json", doc: corridorWithRegion }]);
    expect(empty.totalPacks).toBe(0);
    expect(empty.atlasScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.errorCount).toBe(1);
    expect(empty.findings[0]?.code).toBe("EMPTY_REGION_ATLAS");
  });
});
