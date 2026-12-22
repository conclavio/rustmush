import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeRegionBiomeReadiness,
  auditCatalogRegionAtlas,
  isRegionBiomePackDoc,
} from "./region-biome-audit";
import { buildNewStationDraft, previewWizardDraftQuality } from "./studio-wizards";
import {
  analyzeWorkspaceQualityRollup,
  detectWorkspacePackDomain,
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

  it("detects broken region and locality entries", () => {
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
            kind: "Unknown Kind",
            region: "region.missing",
            footprint: [[0, 0], [900, 0], [900, 900]],
          },
        },
      },
    };

    const before = analyzeRegionBiomeReadiness(broken);
    expect(before.grade).toBe("F");
    expect(before.readyForRelease).toBe(false);
    expect(before.errorCount).toBe(7);
    expect(before.warningCount).toBe(2);
  });

  it("takes the server's kinds: interstellar and not station, and any lowercase word for a locality (B-157)", () => {
    const pack = (kind: string, locality: string): JsonValue => ({
      entries: {
        "region.deep": {
          kind: "region",
          def: { name: "Deep", kind, extent: [[0, 0], [400, 400]], background: { surface: "void", relief_period_cm: 800, seed: 7 } },
        },
        "locality.lot": {
          kind: "locality",
          def: { name: "Lot", kind: locality, region: "region.deep", footprint: [[0, 0], [9, 0], [9, 9]] },
        },
      },
    });
    const codes = (doc: JsonValue) =>
      analyzeRegionBiomeReadiness(doc).findings.filter((f) => f.severity === "error").map((f) => f.code);
    expect(codes(pack("interstellar", "lot"))).toEqual([]);
    expect(codes(pack("station", "lot"))).toEqual(["INVALID_REGION_KIND"]);
    expect(codes(pack("surface", "A Lot"))).toEqual(["LOCALITY_INVALID_KIND"]);
  });

  it("reports a pack with no region entry", () => {
    const empty: JsonValue = {
      manifest: { id: "region.new_frontier", kind: "atlas_region", version: 1, requires: [] },
      entries: {},
    };
    const before = analyzeRegionBiomeReadiness(empty);
    expect(before.findings.map((f) => f.code)).toContain("MISSING_REGION_ENTRY");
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
