import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeWorkspaceQualityRollup,
  detectWorkspacePackDomain,
  healWorkspaceStagedPacks,
  type WorkspaceQualityFileInput,
} from "./workspace-quality-rollup";

function makeMixedBrokenWorkspace(): WorkspaceQualityFileInput[] {
  return [
    {
      id: "neighborhood.broken_hub",
      repoPath: "atlas/neighborhood.broken_hub.json",
      currentDoc: {
        manifest: { id: "neighborhood.broken_hub", version: 1, kind: "neighborhood" },
        entries: {
          neighborhood: { kind: "neighborhood", def: { name: "Broken Hub", region: "sol", setting: "station" } },
          "structure.hub": {
            kind: "structure",
            def: { name: "Hub", floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4.5 }] },
          },
          "room.dock": {
            kind: "room",
            def: {
              name: "Main Dock",
              short_desc: "",
              desc: "You see warp hulls landing on gravity plating.",
              kind: "indoor",
              surface: { floor: ["structure.hub", 0] },
              footprint: { rect: [[0, 0], [20, 20]] },
              markers: ["port.dock"],
              details: {},
            },
          },
          "room.orphan": {
            kind: "room",
            def: {
              name: "Orphan Vault",
              short_desc: "Vault.",
              desc: "Short.",
              kind: "indoor",
              surface: { floor: ["structure.hub", 0] },
              footprint: { rect: [[40, 0], [60, 20]] },
              details: {},
            },
          },
        },
      },
    },
    {
      id: "tacsim.goods.table",
      repoPath: "market/goods.json",
      currentDoc: {
        version: 10,
        measures: [],
        goods: [
          {
            id: "metals",
            label: "Metals",
            family: "metals",
            class: "trade",
            ledger_unit: "t",
            quote_unit: "t",
            stowage: "stow.bulk",
            measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
            reference_major: 0,
          },
        ],
      },
    },
    {
      id: "tacsim.market.workshop_tariff",
      repoPath: "market/workshop_tariff.json",
      currentDoc: {
        version: 99,
        tariff: {
          cost_per_structural_point_repair: 0,
          duration_ic_per_structural_point_repair: 36,
          base_cost_reconstruct_section: 80000,
          base_duration_ic_reconstruct_section: 28800,
          cost_repair_component: 20000,
          duration_ic_repair_component: 7200,
          labor_cost_replace_component: 40000,
          duration_ic_replace_component: 14400,
          cost_per_ammo_round: 25,
          duration_ic_rearm_component: 1800,
          min_multiplier_permille: 2500,
          max_multiplier_permille: 500,
        },
      },
    },
    {
      id: "tacsim.relays.service",
      repoPath: "relays/service-v1.json",
      currentDoc: {
        policy: {
          version: 1,
          bytes_per_unit: 128,
          short_message_bytes: 64,
          burst_units: 1,
          standard_delay_s: 600,
          deferred_min_s: 300,
          window_period_s: 86400,
          window_start_s: 0,
          window_duration_s: 3600,
          aging_s: 0,
        },
        scandal_title: "",
        scandal_summary: "",
        retail: {
          version: 1,
          standard_minor: 500,
          priority_minor: 100,
          quote_secs: 0,
          reservation_secs: 60,
        },
        billing: {
          tariff: {
            version: 1,
            period_secs: 86400,
            standard_minor: 5000,
            priority_minor: 2000,
            sovereign_minor: 1000,
            quote_secs: 0,
          },
          governments: [],
        },
      },
    },
    {
      id: "minds/patrol.rhai",
      repoPath: "minds/patrol.rhai",
      currentDoc: { kind: "mind_script", source: "fn think() {}\n" },
    },
  ];
}

describe("workspace-quality-rollup (Engine #100)", () => {
  it("classifies all 16 supported Content Studio pack domains and unsupported scripts", () => {
    expect(detectWorkspacePackDomain({ entries: { "room.a": { kind: "room", def: {} } } }, "atlas/neighborhood.x.json")).toBe("station");
    expect(detectWorkspacePackDomain({ entries: { p1: { kind: "port", def: {} } } }, "lane/ceres.json")).toBe("corridor");
    expect(detectWorkspacePackDomain({ version: 10, goods: [] }, "goods/table.json")).toBe("goods");
    expect(detectWorkspacePackDomain({ entries: { r1: { kind: "recipe", def: {} } } }, "industry/recipes.json")).toBe("industry");
    expect(detectWorkspacePackDomain({ entries: { h1: { kind: "hull_layup", def: {} } } }, "industry/hulls.json")).toBe("hull_layup");
    expect(detectWorkspacePackDomain({ entries: { c1: { kind: "crew_contract", def: {} } } }, "charters/crew.json")).toBe("charter");
    expect(detectWorkspacePackDomain({ policy: {}, billing: {} }, "relays/service-v1.json")).toBe("relay_service");
    expect(detectWorkspacePackDomain({ cases: [], escort_cases: [] }, "proving/conduct.json")).toBe("proving_conduct");
    expect(detectWorkspacePackDomain({ entries: { a1: { kind: "arena", def: {} } } }, "arenas/basin.json")).toBe("arena");
    expect(detectWorkspacePackDomain({ bodies: [] }, "space/outer_bodies.json")).toBe("outer_bodies");
    expect(detectWorkspacePackDomain({ entries: { w1: { kind: "weapon", def: {} } } }, "weapons/guns.json")).toBe("ground_weapon");
    expect(detectWorkspacePackDomain({ entries: { m1: { kind: "space_mount", def: {} } } }, "space/mounts.json")).toBe("space_mount");
    expect(detectWorkspacePackDomain({ entries: { s1: { kind: "sensor", def: {} } } }, "sensors/ew.json")).toBe("sensor_ew");
    expect(detectWorkspacePackDomain({ entries: { c1: { kind: "core", def: {} } } }, "cores/pack.json")).toBe("ballistics_power");
    expect(detectWorkspacePackDomain({ tariff: {} }, "market/workshop_tariff.json")).toBe("workshop_tariff");
    expect(detectWorkspacePackDomain({ templates: {} }, "workshop/cab_templates.json")).toBe("cab_templates");
    expect(detectWorkspacePackDomain({ kind: "mind_script", source: "" }, "minds/patrol.rhai")).toBe("unsupported");
  });

  it("aggregates multi-pack blockers and heals all 4 broken packs to 100% Grade A idempotently", () => {
    const files = makeMixedBrokenWorkspace();
    const before = analyzeWorkspaceQualityRollup(files, null);
    expect(before.totalFiles).toBe(5);
    expect(before.auditedFiles).toBe(4);
    expect(before.unsupportedFiles).toBe(1);
    expect(before.blockedFiles).toBe(4);
    expect(before.passingFiles).toBe(0);
    expect(before.healableFiles).toBe(4);
    expect(before.readyForRelease).toBe(false);
    expect(before.markdownSummary).toContain("## Workspace Content Quality Rollup");

    const healed = healWorkspaceStagedPacks(files, null);
    expect(healed.healed).toBe(true);
    expect(healed.healedFilesCount).toBe(4);
    expect(healed.totalActions).toBeGreaterThan(10);
    expect(healed.reportAfter.blockedFiles).toBe(0);
    expect(healed.reportAfter.passingFiles).toBe(4);
    expect(healed.reportAfter.totalErrors).toBe(0);
    expect(healed.reportAfter.readyForRelease).toBe(true);
    expect(healed.reportAfter.overallGrade).toBe("A");
    expect(healed.reportAfter.overallScore).toBeGreaterThanOrEqual(90);

    // Strictly idempotent on second run across all staged packs
    const updatedMap = new Map(healed.healedFiles.map((f) => [f.id, f.nextDoc]));
    const nextFiles = files.map((f) => ({
      ...f,
      currentDoc: updatedMap.get(f.id) ?? f.currentDoc,
    }));
    const second = healWorkspaceStagedPacks(nextFiles, null);
    expect(second.healed).toBe(false);
    expect(second.totalActions).toBe(0);
  });

  it("audits a multi-domain slice of real shipped repository packs cleanly", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const shipped: Array<[string, string]> = [
      ["neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json"],
      ["tacsim.goods.table", "market/goods.json"],
      ["tacsim.relays.service", "relays/service-v1.json"],
      ["tacsim.proving.conduct", "proving/conduct.json"],
      ["tacsim.market.workshop_tariff", "market/workshop_tariff.json"],
      ["tacsim.industry.hulls", "industry/hulls-v2.json"],
    ];
    const inputs: WorkspaceQualityFileInput[] = shipped.map(([id, rel]) => ({
      id,
      repoPath: rel,
      currentDoc: JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue,
    }));
    const rep = analyzeWorkspaceQualityRollup(inputs, null);
    expect(rep.auditedFiles).toBe(6);
    expect(rep.unsupportedFiles).toBe(0);
    expect(rep.rows.map((r) => r.domain).sort()).toEqual([
      "goods",
      "hull_layup",
      "proving_conduct",
      "relay_service",
      "station",
      "workshop_tariff",
    ]);
    const healed = healWorkspaceStagedPacks(inputs, null);
    expect(healed.reportAfter.blockedFiles).toBe(0);
    expect(healed.reportAfter.totalErrors).toBe(0);
    expect(healed.reportAfter.readyForRelease).toBe(true);
  });
});
