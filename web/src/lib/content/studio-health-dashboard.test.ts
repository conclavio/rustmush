import { describe, expect, it } from "vitest";
import { emptyCatalog, type CatalogData } from "./store";
import {
  auditCatalogDomainCoverage,
  buildAuthoringBacklogPlan,
  buildStudioExecutiveDashboard,
} from "./studio-health-dashboard";

describe("buildStudioExecutiveDashboard", () => {
  it("computes 6 domain health pillars, detects uncovered looks & empty room details, and surfaces top priority jump", () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 1,
          latched_version: 1,
          rooms: [
            { id: "c01", name: "Gallery", zone: "dock", tags: [], details: ["glass"] },
            { id: "c02", name: "Airlock", zone: "dock", tags: [], details: [] },
          ],
        },
      ],
      units: [
        {
          pack_id: "tacsim.unit.line_tank",
          repo_path: "units/line_tank.json",
          unit_id: "tacsim.unit.line_tank",
          label: "Line Tank",
          class: "vehicle",
          is_ship: false,
          total_armor: 400,
          total_internals: 200,
          section_count: 4,
          weapon_count: 2,
          interior_room_count: 2,
          dry_mass_t: 45,
        },
        {
          pack_id: "tacsim.unit.scout_mk1",
          repo_path: "units/scout_mk1.json",
          unit_id: "tacsim.unit.scout_mk1",
          label: "Scout",
          class: "vehicle",
          is_ship: false,
          total_armor: 200,
          total_internals: 100,
          section_count: 4,
          weapon_count: 1,
          interior_room_count: 2,
          dry_mass_t: 22,
        },
      ],
      looks: [
        {
          id: "line_tank",
          repo_path: "looks/line_tank.json",
          label: "Line Tank",
          short: "TNK",
          model: "tank_01",
          size_cm: [500, 300],
          units: ["tacsim.unit.line_tank"],
          has_doll: true,
          doll_view: "top",
          doll_size: [10, 6],
          has_sprites: false,
        },
      ],
      goods: [
        {
          id: "broken_good",
          label: "Broken",
          family: "metals",
          class: "trade",
          ledger_unit: "t",
          quote_unit: "t",
          stowage: "stow.bulk",
          measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
          reference_major: 0,
        },
      ],
    };

    const dash = buildStudioExecutiveDashboard(cat, [
      {
        id: "tacsim.crew.ceres",
        repoPath: "crew/ceres.json",
        baselineDoc: {},
        currentDoc: {},
        checked: false,
        digest: null,
        refusals: ["Missing required persona prompt"],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ]);

    expect(dash.pillars).toHaveLength(6);
    expect(dash.emptyDetailRoomCount).toBe(1);
    expect(dash.uncoveredLookUnits).toEqual(["tacsim.unit.scout_mk1"]);
    expect(dash.overallScore).toBeLessThan(100);
    expect(dash.topPriorityPackId).toBe("tacsim.crew.ceres");

    const ws = dash.pillars.find((p) => p.id === "workspace");
    expect(ws?.errorCount).toBe(1);
    const econ = dash.pillars.find((p) => p.id === "economy");
    expect(econ?.errorCount).toBe(1);
    expect(econ?.focusPackId).toBe("market/goods.json");
  });

  it("excludes ships from ground look coverage warnings and exposes ground vs ship counts", () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      units: [
        {
          pack_id: "tacsim.unit.line_tank",
          repo_path: "units/line_tank.json",
          unit_id: "tacsim.unit.line_tank",
          label: "Line Tank",
          class: "armour",
          is_ship: false,
          total_armor: 400,
          total_internals: 200,
          section_count: 4,
          weapon_count: 2,
          interior_room_count: 0,
          dry_mass_t: 45,
        },
        {
          pack_id: "tacsim.pack.dray",
          repo_path: "units/dray.json",
          unit_id: "tacsim.unit.dray",
          label: "Dray",
          class: "hauler",
          is_ship: true,
          total_armor: 340,
          total_internals: 1250,
          section_count: 3,
          weapon_count: 0,
          interior_room_count: 7,
          dry_mass_t: 240,
        },
      ],
      looks: [
        {
          id: "line_tank",
          repo_path: "looks/line_tank.json",
          label: "Line Tank",
          short: "TNK",
          model: "tank_01",
          size_cm: [500, 300],
          units: ["tacsim.unit.line_tank"],
          has_doll: true,
          doll_view: "top",
          doll_size: [10, 6],
          has_sprites: false,
        },
      ],
    };

    const dash = buildStudioExecutiveDashboard(cat);
    expect(dash.groundUnitCount).toBe(1);
    expect(dash.shipCount).toBe(1);
    expect(dash.uncoveredLookUnits).toEqual([]);
    const unitPillar = dash.pillars.find((p) => p.id === "units")!;
    expect(unitPillar.score).toBe(100);
    expect(unitPillar.headlineMetric).toContain("1 ground");
    expect(unitPillar.headlineMetric).toContain("1 ships");
  });

  it("counts singular 'component' catalog packs in Components & Economy pillar and sets focusPackId", () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      packs: [
        {
          id: "tacsim.weapon.cannon_105",
          version: 1,
          latched_version: 1,
          retired: false,
          kind: "rules_definition",
          family: "component",
          repo_path: "weapons/cannon_105.json",
          entry_count: 1,
        },
        {
          id: "tacsim.sensor.ecm_mk1",
          version: 1,
          latched_version: 1,
          retired: false,
          kind: "rules_definition",
          family: "component",
          repo_path: "sensors/ecm_mk1.json",
          entry_count: 1,
        },
      ],
    };

    const dash = buildStudioExecutiveDashboard(cat);
    const econ = dash.pillars.find((p) => p.id === "economy")!;
    expect(econ.headlineMetric).toContain("2 packs");
    expect(econ.focusPackId).toBe("tacsim.weapon.cannon_105");
  });

  it("focuses the station with the most empty-detail rooms rather than the first station with any empty room", () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: "neighborhood.first_one_empty",
          version: 1,
          latched_version: 1,
          rooms: [
            { id: "r1", name: "R1", zone: "", tags: [], details: [] },
            { id: "r2", name: "R2", zone: "", tags: [], details: ["bench"] },
          ],
        },
        {
          pack_id: "neighborhood.second_three_empty",
          version: 1,
          latched_version: 1,
          rooms: [
            { id: "s1", name: "S1", zone: "", tags: [], details: [] },
            { id: "s2", name: "S2", zone: "", tags: [], details: [] },
            { id: "s3", name: "S3", zone: "", tags: [], details: [] },
          ],
        },
      ],
    };
    const dash = buildStudioExecutiveDashboard(cat);
    const stPillar = dash.pillars.find((p) => p.id === "stations")!;
    expect(stPillar.focusPackId).toBe("neighborhood.second_three_empty");
  });

  it("synthesizes prioritized Studio Authoring Backlog with Wizard & Editor routes and scores clear catalog at Grade A 100% (PR 246)", () => {
    const emptyPlan = buildAuthoringBacklogPlan(emptyCatalog(), []);
    expect(emptyPlan.totalItems).toBeGreaterThan(0);
    expect(emptyPlan.wizardLaunchCount).toBeGreaterThan(0);
    expect(emptyPlan.items.some((i) => i.wizardDomain === "station")).toBe(true);
    expect(emptyPlan.items.some((i) => i.wizardDomain === "corridor")).toBe(true);
    expect(emptyPlan.items.some((i) => i.wizardDomain === "quest")).toBe(true);
    expect(emptyPlan.items.some((i) => i.wizardDomain === "arena")).toBe(true);
    expect(emptyPlan.items.some((i) => i.wizardDomain === "encounter")).toBe(true);
    expect(emptyPlan.markdownPlan).toContain("## Studio Authoring Backlog Plan");

    // Null catalog with clean workspace yields clean backlog without false missing-scaffold noise
    const unloaded = buildAuthoringBacklogPlan(null, []);
    expect(unloaded.totalItems).toBe(0);
    expect(unloaded.coverageScore).toBe(100);
    expect(unloaded.coverageGrade).toBe("A");
  });

  it("audits all 12 Content Studio creation wizard domains and tracks newly staged wizard drafts (PR 262)", () => {
    const emptyRep = auditCatalogDomainCoverage(emptyCatalog(), []);
    expect(emptyRep.totalDomains).toBe(12);
    expect(emptyRep.missingDomainCount).toBe(12);
    expect(emptyRep.coverageScore).toBe(0);
    expect(emptyRep.coverageGrade).toBe("F");
    expect(emptyRep.recommendedNextWizardDomain).toBe("station");
    expect(emptyRep.markdownMatrix).toContain("## 12-Domain Content Studio Catalog Coverage Matrix");

    const stagedRep = auditCatalogDomainCoverage(emptyCatalog(), [
      {
        id: "tacsim.mind.iron_picket",
        repoPath: "minds/house/iron_picket.manifest.json",
        baselineDoc: null,
        currentDoc: { name: "Iron Picket" },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "region.vesta_basin",
        repoPath: "atlas/region.vesta_basin.json",
        baselineDoc: null,
        currentDoc: { manifest: { id: "region.vesta_basin" }, entries: {} },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ]);
    expect(stagedRep.rows.find((r) => r.domain === "region")?.status).toBe("covered");
    expect(stagedRep.rows.find((r) => r.domain === "mind")?.status).toBe("thin");
    expect(stagedRep.rows.find((r) => r.domain === "mind")?.stagedCount).toBe(1);
    expect(stagedRep.coveredDomainCount).toBe(1);
    expect(stagedRep.thinDomainCount).toBe(1);
    expect(stagedRep.missingDomainCount).toBe(10);
  });
});
