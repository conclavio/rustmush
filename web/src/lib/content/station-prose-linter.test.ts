import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  analyzeRegionBiome,
  auditRegionBiome,
  findBannedTermsInText,
  lintStationProse,
  normalizeRegionBiomeBounds,
  patchRegionBackground,
  patchRegionTheme,
  VALID_REGION_SURFACES,
} from "./station-prose-linter";
import type { StationBlueprint } from "./station-layout-editor";

describe("station-prose-linter & region-biome-studio", () => {
  it("flags banned TacSim 2350 terms, second-person phrasing, and empty room descriptions", () => {
    const bp: StationBlueprint = {
      packId: "neighborhood.test",
      name: "Test Freeport",
      region: "region.test",
      setting: "station",
      siteKind: "site.transit",
      category: "station",
      crossPackExits: [],
      primaryStructureId: "struct.main",
      primarySiteId: "site.main",
      decks: [{ structureId: "struct.main", index: 0, name: "Main", zOffsetM: 0, heightM: 4 }],
      rooms: [
        {
          id: "room.good",
          name: "Concourse",
          kind: "indoor",
          access: "public",
          shortDesc: "Steel bulkhead corridor.",
          desc: "Riveted pressure bulkheads flank the gantry passage under amber sodium strips.",
          floorIndex: 0,
          structureId: "struct.main",
          hasRect: true,
          rect: [0, 0, 20, 15],
          markers: [],
          tags: [],
          details: { signage: "Stenciled yellow berth placards bolt into the frame." },
          site: "",
        },
        {
          id: "room.bad",
          name: "Dock",
          kind: "indoor",
          access: "public",
          shortDesc: "Gravity plating hums.",
          desc: "You see an alien freighter arriving from hyperspace at the dock.",
          floorIndex: 0,
          structureId: "struct.main",
          hasRect: true,
          rect: [25, 0, 45, 15],
          markers: [],
          tags: [],
          details: { plaque: "Warning: warp coils active." },
          site: "",
        },
      ],
      exits: [],
      features: [],
      items: [],
      bounds: { minX: 0, minY: 0, maxX: 50, maxY: 20 },
    };

    const report = lintStationProse(bp);
    expect(report.roomsChecked).toBe(2);
    expect(report.detailsChecked).toBe(2);
    // The server's Check only warns of a banned term (`policy.banned_word`).
    expect(report.findings.filter((f) => f.matchedTerm).every((f) => f.severity === "warning")).toBe(true);
    expect(report.proseScore).toBe(100 - 5 * 6);
    const terms = report.findings.map((f) => f.matchedTerm.toLowerCase());
    expect(terms).toContain("you see");
    expect(terms).toContain("alien");
    expect(terms).toContain("hyperspace");
    expect(terms).toContain("gravity plating");
    expect(terms).toContain("warp");
    expect(findBannedTermsInText("The hull frame warped slightly")).toEqual([]);
  });

  it("parses and patches region biome surface, relief, and theme banned rules", () => {
    const def: Record<string, unknown> = {
      name: "Ceres",
      kind: "surface",
      body: "ceres",
      extent: [[0, 0], [400, 400]],
      datum_m: 0,
      ground_resolution_cm: 1000,
      background: { surface: "regolith", relief_cm: 25, relief_period_cm: 1000, seed: 2350 },
      theme: { name: "TacSim 2350", banned: ["warp", "FTL"], desc_length: "medium", pov_rules: "Present tense" },
    };
    const sum = analyzeRegionBiome(def);
    expect(sum.widthM).toBe(400);
    expect(sum.surface).toBe("regolith");
    expect(sum.bannedTerms).toEqual(["warp", "FTL"]);

    const patchedBg = patchRegionBackground(def, { surface: "rock", relief_cm: 80 });
    const patchedTheme = patchRegionTheme(patchedBg, { banned: ["warp", "FTL", "teleport"] });
    const sum2 = analyzeRegionBiome(patchedTheme);
    expect(sum2.surface).toBe("rock");
    expect(sum2.reliefCm).toBe(80);
    expect(sum2.bannedTerms).toContain("teleport");

    // Canonical mush-atlas TerrainClass palette check: basalt/dust are invalid; rock/sand/ground are valid
    const withBasalt = patchRegionBackground(def, { surface: "basalt" });
    expect(auditRegionBiome(withBasalt).findings.some((f) => f.code === "UNKNOWN_SURFACE")).toBe(true);
    const withSand = patchRegionBackground(def, { surface: "sand" });
    expect(auditRegionBiome(withSand).findings.some((f) => f.code === "UNKNOWN_SURFACE")).toBe(false);

    // Byte-cap checks for mush-atlas short_desc (>256B) and desc (>8192B)
    const oversizedBp: StationBlueprint = {
      packId: "neighborhood.cap",
      name: "Cap",
      region: "region.cap",
      setting: "station",
      siteKind: "site.transit",
      category: "station",
      crossPackExits: [],
      primaryStructureId: "s",
      primarySiteId: "site",
      decks: [{ structureId: "s", index: 0, name: "D0", zOffsetM: 0, heightM: 4 }],
      rooms: [
        {
          id: "room.long",
          name: "Long Room",
          kind: "indoor",
          access: "public",
          shortDesc: "x".repeat(260),
          desc: "y".repeat(8200),
          floorIndex: 0,
          structureId: "s",
          hasRect: true,
          rect: [0, 0, 10, 10],
          markers: [],
          tags: [],
          details: {},
          site: "",
        },
      ],
      exits: [],
      features: [],
      items: [],
      bounds: { minX: 0, minY: 0, maxX: 10, maxY: 10 },
    };
    const capReport = lintStationProse(oversizedBp);
    expect(capReport.findings.some((f) => f.field === "short_desc" && f.severity === "error")).toBe(true);
    expect(capReport.findings.some((f) => f.field === "desc" && f.severity === "error")).toBe(true);

    // Non-aligned grid extent is snapped up cleanly to multiples of ground_resolution_cm
    const unaligned = {
      name: "Unaligned",
      kind: "surface",
      body: "ceres",
      extent: [[0, 0], [123, 255]],
      ground_resolution_cm: 1000,
      background: { surface: "regolith", relief_cm: 20, relief_period_cm: 1000 },
      theme: { name: "TacSim 2350", banned: ["you see"], pov_rules: "Present tense." },
    };
    expect(auditRegionBiome(unaligned).findings.some((f) => f.code === "NON_ALIGNED_GRID")).toBe(true);
    const norm = normalizeRegionBiomeBounds(unaligned);
    expect(norm.fixedCount).toBe(1);
    expect(auditRegionBiome(norm.def).findings).toEqual([]);
  });

  it("B-381: knows every terrain class of the atlas as a region surface", () => {
    const rust = readFileSync(path.resolve(__dirname, "../../../../crates/mush-atlas/src/terrain.rs"), "utf8");
    const classes = [...rust.slice(rust.indexOf("pub enum TerrainClass")).split("\n}")[0]!.matchAll(/^ {4}(\w+) = \d+,/gm)]
      .map((m) => m[1]!.replace(/(?<=.)([A-Z])/g, "_$1").toLowerCase());
    expect(classes).toHaveLength(18);
    expect([...VALID_REGION_SURFACES].sort()).toEqual(classes.sort());
    const codes = (surface: string) =>
      auditRegionBiome({ body: "x", background: { surface } } as never).findings.map((f) => f.code);
    expect(codes("wall")).not.toContain("UNKNOWN_SURFACE");
    expect(codes("basalt")).toContain("UNKNOWN_SURFACE");
  });
});
