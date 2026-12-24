import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { evaluateBatchSafetyGuard, previewBatchMacro } from "./batch-rebalance";
import { cloneVariantFamilyBatch, cloneWithFreshEntryIds } from "./pack-cloner";
import { computeSemanticDiff } from "./semantic-diff";
import { emptyCatalog, type CatalogData, type UnitCatalogEntry } from "./store";
import {
  analyzeWorkspaceQualityDelta,
  analyzeWorkspaceQualityRollup,
  auditWorkspaceCatalogExecutiveMatrix,
  auditWorkspaceExecutiveMatrixDelta,
  buildPrQualitySectionMarkdown,
  detectWorkspacePackDomain,
  healWorkspaceStagedPacks,
  runWorkspaceReleasePipeline,
  type WorkspaceExecutiveDeltaFileInput,
  type WorkspaceQualityFileInput,
} from "./workspace-quality-rollup";
import type { StagedWorkspaceFile } from "./workspace-pr";

/** A 300 m square hull: the ground the station here stands on. */
const HULL = [[0, 0], [300, 0], [300, 300], [0, 300]];

function makeMixedBrokenWorkspace(): WorkspaceQualityFileInput[] {
  return [
    {
      id: "neighborhood.broken_hub",
      repoPath: "atlas/neighborhood.broken_hub.json",
      currentDoc: {
        manifest: {
          id: "neighborhood.broken_hub",
          version: 1,
          kind: "neighborhood",
          requires: [{ id: "region.broken_hub", version: 1 }],
        },
        entries: {
          neighborhood: {
            kind: "neighborhood",
            def: {
              name: "Broken Hub",
              region: "region.broken_hub",
              locality: "locality.broken_hub",
              setting: "station",
              footprint: HULL,
              room_budget: { target: 4, maximum: 8 },
            },
          },
          "site.hub": {
            kind: "site",
            def: { name: "Hub", site_kind: "site.transit", footprint: HULL },
          },
          "structure.hub": {
            kind: "structure",
            def: { site: "site.hub", footprint: HULL, floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4.5 }] },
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
        scandal_title: "Delays",
        scandal_summary: "Traffic waits.",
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
          governments: [{ port: "ceres_port", institution: "registry", government: "Freeport" }],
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

/** A new gun and a new fit, and the new ammunition, mount and hull that they name. */
function makeCrossReferencedWorkspace(): Array<{ id: string; repoPath: string; currentDoc: JsonValue }> {
  type JsonObject = Record<string, JsonValue>;
  const shipped = (file: string): { manifest: JsonObject; entries: Record<string, { def: JsonObject }> } =>
    JSON.parse(readFileSync(resolve(__dirname, "../../../../crates/tacsim/content", file), "utf8"));
  // A shipped entry under a new id, in a pack of its own.
  const renamed = (
    file: string,
    entry: string,
    packId: string,
    id: string,
    change: JsonObject = {},
    requires: JsonValue[] = [],
  ): JsonValue => {
    const doc = shipped(file);
    const was = doc.entries[entry]!;
    return {
      manifest: { ...doc.manifest, id: packId, requires },
      entries: { [id]: { ...was, def: { ...was.def, ...change } } },
    } as unknown as JsonValue;
  };
  const corvette = shipped("space/fits.json").entries["tacsim.space_fit.corvette"]!.def;
  const slots = (corvette.mounts as JsonObject[]).map((m, i) =>
    i === 0 ? { id: "beam", mount: "tacsim.space_mount.heavy_beam", modes: ["defence"], mode: "defence" } : m,
  );
  return [
    {
      id: "gun",
      repoPath: "weapons/cannon_120.json",
      currentDoc: renamed(
        "weapons/cannon_105.json", "tacsim.weapon.cannon_105",
        "tacsim.pack.cannon_120", "tacsim.weapon.cannon_120", { ammunition: "tacsim.ammunition.he_120" },
      ),
    },
    {
      id: "fit",
      repoPath: "space/gunboat_fit.json",
      currentDoc: renamed(
        "space/fits.json", "tacsim.space_fit.corvette",
        "tacsim.pack.gunboat_fit", "tacsim.space_fit.gunboat",
        { unit: "tacsim.unit.gunboat", mounts: slots },
        [{ id: "tacsim.pack.space_mounts", version: 1 }],
      ),
    },
    {
      id: "ammunition",
      repoPath: "ammunition/he_120.json",
      currentDoc: renamed(
        "ammunition/he_105.json", "tacsim.ammunition.he_105", "tacsim.pack.he_120", "tacsim.ammunition.he_120",
      ),
    },
    {
      id: "mount",
      repoPath: "space/heavy_beam.json",
      currentDoc: renamed(
        "space/mounts.json", "tacsim.space_mount.turret_laser",
        "tacsim.pack.heavy_beam", "tacsim.space_mount.heavy_beam",
      ),
    },
    {
      id: "hull",
      repoPath: "units/gunboat.json",
      currentDoc: renamed(
        "units/corvette.json", "tacsim.unit.corvette", "tacsim.pack.gunboat", "tacsim.unit.gunboat",
        {}, [{ id: "tacsim.pack.plants", version: 1 }],
      ),
    },
  ];
}

describe("workspace-quality-rollup (Engine #100)", () => {
  it("classifies all 28 supported Content Studio pack domains and unsupported scripts", () => {
    expect(detectWorkspacePackDomain({ entries: { "room.a": { kind: "room", def: {} } } }, "atlas/neighborhood.x.json")).toBe("station");
    expect(detectWorkspacePackDomain({ entries: { u1: { kind: "unit", def: {} } } }, "units/tank.json")).toBe("unit");
    expect(detectWorkspacePackDomain({ entries: { q1: { kind: "quest", def: {} } } }, "quests/arc.json")).toBe("quest");
    expect(detectWorkspacePackDomain({ doll: {}, sprites: {} }, "looks/tank.json")).toBe("look");
    expect(detectWorkspacePackDomain({ entries: { f1: { kind: "space_fit", def: {} } } }, "space/fits.json")).toBe("space_fit");
    expect(detectWorkspacePackDomain({ entries: { h1: { kind: "hardware_catalogue", def: {} } } }, "hardware/governed_hardware.json")).toBe("governed_hardware");
    expect(detectWorkspacePackDomain({ entries: { p1: { kind: "port", def: {} } } }, "lane/ceres.json")).toBe("corridor");
    expect(detectWorkspacePackDomain({ version: 10, goods: [] }, "market/goods.json")).toBe("goods");
    expect(detectWorkspacePackDomain({ entries: { r1: { kind: "recipe", def: {} } } }, "industry/recipes.json")).toBe("industry");
    expect(detectWorkspacePackDomain({ entries: { h1: { kind: "hull_layup", def: {} } } }, "industry/hulls.json")).toBe("hull_layup");
    expect(detectWorkspacePackDomain({ entries: { c1: { kind: "crew_contract", def: {} } } }, "charters/crew.json")).toBe("charter");
    expect(detectWorkspacePackDomain({ policy: {}, billing: {} }, "relays/service-v1.json")).toBe("relay_service");
    expect(detectWorkspacePackDomain({ cases: [], escort_cases: [] }, "proving/conduct.json")).toBe("proving_conduct");
    expect(detectWorkspacePackDomain({ entries: { a1: { kind: "arena", def: {} } } }, "arenas/basin.json")).toBe("arena");
    expect(detectWorkspacePackDomain({ entries: { b1: { kind: "body", def: {} } } }, "sky/outer_bodies.json")).toBe("outer_bodies");
    expect(detectWorkspacePackDomain({ entries: { w1: { kind: "weapon", def: {} } } }, "weapons/guns.json")).toBe("ground_weapon");
    expect(detectWorkspacePackDomain({ entries: { m1: { kind: "space_mount", def: {} } } }, "space/mounts.json")).toBe("space_mount");
    expect(detectWorkspacePackDomain({ entries: { s1: { kind: "sensor", def: {} } } }, "sensors/ew.json")).toBe("sensor_ew");
    expect(detectWorkspacePackDomain({ entries: { c1: { kind: "core", def: {} } } }, "cores/pack.json")).toBe("ballistics_power");
    expect(detectWorkspacePackDomain({ tariff: {} }, "market/workshop_tariff.json")).toBe("workshop_tariff");
    expect(detectWorkspacePackDomain({ templates: {} }, "industry/cab_templates.json")).toBe("cab_templates");
    expect(detectWorkspacePackDomain({ version: 1, resources: [] }, "resources.json")).toBe("resource_table");
    expect(detectWorkspacePackDomain({ version: 1, id: "drill", role: {} }, "tools/drill_core_mk1.json")).toBe("mining_tool");
    expect(detectWorkspacePackDomain({ raiders: [] }, "field/raiders.json")).toBe("raiders_table");
    expect(detectWorkspacePackDomain({ scenarios: [] }, "proving/scenarios.json")).toBe("proving_scenarios");
    expect(detectWorkspacePackDomain({ corvette: {}, raider: {} }, "space/picket_cast.json")).toBe("picket_cast");
    expect(detectWorkspacePackDomain({ schema: { sections: [] } }, "minds/acceptance/field_pilot.envelope.json")).toBe("mind_envelope");
    expect(detectWorkspacePackDomain({ rated_class: "I", ops_ceiling: 1500 }, "minds/kirkwood_picket.json")).toBe("mind_manifest");
    expect(detectWorkspacePackDomain({ kind: "mind_script", source: "" }, "minds/patrol.rhai")).toBe("unsupported");
  });

  it("aggregates multi-pack blockers, heals only what the server refuses, and names the first error of the others", () => {
    const quest = (prerequisite: JsonValue): JsonValue => ({
      kind: "quest",
      def: { npc: "npc.a", title: "A", introduction: "B", completion: "C", destination: "ceres", prerequisite, checkpoints: [] },
    });
    const files = [
      ...makeMixedBrokenWorkspace(),
      {
        id: "tacsim.quests.pair",
        repoPath: "quests/pair.json",
        currentDoc: {
          manifest: { id: "tacsim.quests.pair", version: 1, kind: "campaign_seed", requires: [] },
          entries: { "quest.one": quest("open"), "quest.two": quest({ completed: { quest: "quest.one" } }) },
        } as JsonValue,
      },
    ];
    const before = analyzeWorkspaceQualityRollup(files, null);
    expect(before.totalFiles).toBe(6);
    expect(before.auditedFiles).toBe(5);
    expect(before.unsupportedFiles).toBe(1);
    expect(before.blockedFiles).toBe(5);
    expect(before.passingFiles).toBe(0);
    // The healers of the other packs wrote prose, stock figures and stock names, so Heal All leaves them alone.
    expect(before.healableFiles).toBe(2);
    expect(before.readyForRelease).toBe(false);
    expect(before.markdownSummary).toContain("## Workspace Content Quality Rollup");

    const healed = healWorkspaceStagedPacks(files, null);
    expect(healed.healed).toBe(true);
    expect(healed.healedFiles.map((f) => f.id)).toEqual(["tacsim.quests.pair", "tacsim.relays.service"]);
    expect(healed.totalActions).toBe(6);
    const relay = files.find((f) => f.id === "tacsim.relays.service")!.currentDoc;
    expect(computeSemanticDiff(relay, healed.healedFiles[1]!.nextDoc, Infinity).changes.map((c) => c.path)).toEqual([
      "billing.tariff.priority_minor", "billing.tariff.sovereign_minor", "policy.burst_units",
      "policy.short_message_bytes", "retail.priority_minor",
    ]);
    const questRow = healed.reportAfter.rows.find((r) => r.id === "tacsim.quests.pair")!;
    expect(questRow.errorCount).toBeGreaterThan(0);
    expect(questRow.nextAction).toBe("Quest 'A' has 0 checkpoints.");
    expect(healed.reportAfter.worstFileId).toBe("tacsim.goods.table");
    expect(`${healed.summary}\n${healed.reportAfter.markdownSummary}`).not.toMatch(/Grade|[Rr]eady|Blocked/);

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

  it("names the first error of a corridor pack", () => {
    const lane = JSON.parse(
      readFileSync(resolve(process.cwd(), "../crates/tacsim/content/lane/ceres_phobos.json"), "utf8"),
    );
    const row = (doc: JsonValue) =>
      analyzeWorkspaceQualityRollup([{ id: "tacsim.lane", repoPath: "lane/ceres_phobos.json", currentDoc: doc }], null)
        .rows[0]!;
    expect(row(lane)).toMatchObject({ domain: "corridor", errorCount: 0 });
    lane.entries.ceres_aitken.def.to = "nowhere";
    expect(row(lane).errorCount).toBeGreaterThan(0);
    expect(row(lane).nextAction).toBe('Route "ceres_aitken" destination "nowhere" does not match any location or port.');
  });

  it("changes no reference to an entry that another staged pack or the server holds", () => {
    const files = makeCrossReferencedWorkspace();
    const catalog = {
      ...emptyCatalog(),
      units: [{ unit_id: "tacsim.unit.dray", is_ship: true } as UnitCatalogEntry],
    };
    const gunAndFit = files.filter((f) => f.id === "gun" || f.id === "fit");
    const others = files.filter((f) => f.id !== "gun" && f.id !== "fit").map((f) => f.currentDoc);
    const onServer = { ...catalog, server_packs: { docs: others, unread: false } };
    const cases: Array<[typeof files, CatalogData]> = [[files, catalog], [gunAndFit, onServer]];
    for (const [staged, cat] of cases) {
      // The gun lacks only the pin of its ammunition's pack. The rest is as the author wrote it.
      const gun = staged[0]!.currentDoc as { manifest: Record<string, JsonValue> };
      const pinned = {
        ...gun,
        manifest: { ...gun.manifest, requires: [{ id: "tacsim.pack.he_120", version: 1 }] },
      };
      expect(healWorkspaceStagedPacks(staged, cat).healed).toBe(false);
      const next = staged.map((f) => (f.id === "gun" ? { ...f, currentDoc: pinned } : f));
      const delta = analyzeWorkspaceQualityDelta(
        next.map((f) => ({ ...f, baselineDoc: f.currentDoc })),
        cat,
      );
      for (const id of ["gun", "fit"]) {
        expect(delta.rows.find((r) => r.id === id)).toMatchObject({ baselineErrors: 0, currentErrors: 0, currentReady: true });
      }
      const domains = auditWorkspaceCatalogExecutiveMatrix(next, cat).domains;
      expect(domains.find((d) => d.domainId === "ground_weapons")).toMatchObject({ errorCount: 0 });
    }

    // While a server pack is unread, nobody can say that a reference leads nowhere.
    const notRead = { ...catalog, server_packs: { docs: [], unread: true } };
    const faulted = (cat: CatalogData) =>
      analyzeWorkspaceQualityRollup(gunAndFit, cat).rows.filter((r) => !r.readyForRelease).map((r) => r.id).sort();
    expect(faulted(notRead)).toEqual([]);
    expect(faulted(catalog)).toEqual(["fit", "gun"]);
  });

  it("finds the unit of a hull recipe among the staged packs", () => {
    const unit = makeCrossReferencedWorkspace().find((f) => f.id === "hull")!;
    const hulls = (work: number): JsonValue => ({
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        gunboat: {
          kind: "recipe",
          def: {
            label: "Gunboat hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 163 },
              { commodity: "industrial_parts", units: 55 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.gunboat", units: 1 }],
            requires: ["tacsim.yard"],
            work_units: work,
          },
        },
      },
    });
    const file = (work: number) => ({ id: "hulls", repoPath: "industry/hulls-v2.json", currentDoc: hulls(work) });
    const units = [{ unit_id: "tacsim.unit.space_station", class: "station", is_ship: true } as UnitCatalogEntry];
    const catalog = { ...emptyCatalog(), units };
    const row = (files: WorkspaceQualityFileInput[], cat: CatalogData | null, beside: WorkspaceQualityFileInput[] = []) =>
      analyzeWorkspaceQualityRollup(files, cat, beside).rows.find((r) => r.id === "hulls")!;
    const clean = { errorCount: 0, warningCount: 0, nextAction: "No fault found in the hull recipes" };

    expect(row([file(288)], catalog).nextAction).toContain("neither on the server nor staged: gunboat");
    expect(row([file(288), unit], catalog)).toMatchObject(clean);
    expect(row([file(288)], catalog, [unit])).toMatchObject(clean);
    // Before the server's list is here, nobody can say that a hull has no unit.
    const cutter = JSON.parse(JSON.stringify(unit.currentDoc).replaceAll("gunboat", "cutter")) as JsonValue;
    expect(row([file(288), { ...unit, currentDoc: cutter }], null).nextAction).toBe(clean.nextAction);
    expect(row([file(288), { ...unit, currentDoc: cutter }], catalog).nextAction).toContain("nor staged: gunboat");
    const delta = analyzeWorkspaceQualityDelta(
      [{ ...file(288), baselineDoc: null }, { ...unit, baselineDoc: null }],
      catalog,
    );
    expect(delta.rows.find((r) => r.id === "hulls")).toMatchObject({ currentErrors: 0, currentWarnings: 0 });
    // A unit that its staged file no longer holds is gone.
    const gone = { ...unit, baselineDoc: unit.currentDoc, currentDoc: { manifest: {}, entries: {} } };
    const served = { ...catalog, units: [...units, { unit_id: "tacsim.unit.gunboat", class: "station" } as UnitCatalogEntry] };
    expect(row([file(288), gone], served).nextAction).toContain("neither on the server nor staged: gunboat");

    // The mend of a recipe of no work reads the staged unit's dry mass.
    const healed = healWorkspaceStagedPacks([file(0), unit], catalog).healedFiles.find((f) => f.id === "hulls")!;
    const work = (healed.nextDoc as { entries: { gunboat: { def: { work_units: number } } } }).entries.gunboat.def.work_units;
    const alone = healWorkspaceStagedPacks([file(0)], catalog).healedFiles[0]!;
    expect(work).toBeGreaterThan(
      (alone.nextDoc as { entries: { gunboat: { def: { work_units: number } } } }).entries.gunboat.def.work_units,
    );
  });

  it("a clone and a batch keep the references that lead to other staged packs", () => {
    const files = makeCrossReferencedWorkspace();
    const catalog = {
      ...emptyCatalog(),
      units: [{ unit_id: "tacsim.unit.dray", is_ship: true } as UnitCatalogEntry],
      server_packs: { docs: [], unread: false },
    };
    type Defs = { entries: Record<string, { def: Record<string, JsonValue> }> };
    const defOf = (doc: JsonValue) => Object.values((doc as unknown as Defs).entries)[0]!.def;

    const fit = files.find((f) => f.id === "fit")!;
    const clone = cloneWithFreshEntryIds(
      fit.currentDoc, "tacsim.pack.gunboat_fit", fit.repoPath, "patrol_fit", "", catalog, files,
    );
    const family = cloneVariantFamilyBatch(
      fit.currentDoc, "tacsim.pack.gunboat_fit", fit.repoPath, [{ slug: "patrol_fit" }, { slug: "raider_fit" }], catalog, files,
    );
    expect(clone.verification.qualityErrorCount).toBe(0);
    expect(family.readyCount).toBe(2);
    const variants = family.combinedWizardResult!;
    for (const made of [clone.result.primary, variants.primary, ...variants.companions]) {
      expect(defOf(made.doc)).toMatchObject({ unit: "tacsim.unit.gunboat", mounts: defOf(fit.currentDoc).mounts });
    }

    // The guard judges the gun as the audit of the whole workspace does.
    const { affectedFiles } = previewBatchMacro(files, { kind: "scale_weapon_cycle_heat", deltaPct: 10, filterText: "" });
    expect(affectedFiles.map((f) => f.id)).toEqual(["gun"]);
    const guard = evaluateBatchSafetyGuard(files, affectedFiles, catalog);
    const row = analyzeWorkspaceQualityRollup(files, catalog).rows.find((r) => r.id === "gun")!;
    expect(guard.rows[0]).toMatchObject({ errorsBefore: row.errorCount, scoreBefore: row.readinessScore });
  });

  it("judges the arsenal of a workspace by its staged units", () => {
    // A new laser on a new tank that cools it well.
    const read = (file: string) =>
      JSON.parse(
        readFileSync(resolve(__dirname, "../../../../crates/tacsim/content", file), "utf8")
          .replaceAll("laser_mk1", "laser_mk9")
          .replace('"heat_dissipation_per_s": 3', '"heat_dissipation_per_s": 1000'),
      );
    const gun = { id: "gun", repoPath: "weapons/laser_mk9.json", currentDoc: read("weapons/laser_mk1.json") };
    const unit = { id: "unit", repoPath: "units/tank.json", currentDoc: read("units/line_tank_laser.json") };
    const codes = (files: Array<typeof gun>) =>
      auditWorkspaceCatalogExecutiveMatrix(files).topBlockers.map((b) => b.code);
    expect(codes([gun])).toContain("NO_THERMALLY_SUSTAINABLE_WEAPON");
    expect(codes([gun, unit])).not.toContain("NO_THERMALLY_SUSTAINABLE_WEAPON");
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

  it("classifies and audits 13 additional real shipped packs spanning units, tools, minds, encounters, hardware, and quests", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const extraShipped: Array<[string, string, string]> = [
      ["tacsim.unit.dray", "units/dray.json", "unit"],
      ["tacsim.unit.line_tank", "units/line_tank.json", "unit"],
      ["tacsim.tool.drill_core_mk1", "tools/drill_core_mk1.json", "mining_tool"],
      ["tacsim.resources", "resources.json", "resource_table"],
      ["tacsim.hardware.governed", "hardware/governed_hardware.json", "governed_hardware"],
      ["tacsim.space.fits", "space/fits.json", "space_fit"],
      ["tacsim.space.picket_cast", "space/picket_cast.json", "picket_cast"],
      ["tacsim.field.raiders", "field/raiders.json", "raiders_table"],
      ["tacsim.proving.scenarios", "proving/scenarios.json", "proving_scenarios"],
      ["tacsim.mind.kirkwood_picket", "minds/kirkwood_picket.json", "mind_manifest"],
      ["tacsim.mind.field_pilot_env", "minds/acceptance/field_pilot.envelope.json", "mind_envelope"],
      ["tacsim.quests.first_steps", "quests/first_steps.json", "quest"],
      ["tacsim.sky.outer_bodies", "sky/outer_bodies.json", "outer_bodies"],
    ];
    const inputs: WorkspaceQualityFileInput[] = extraShipped.map(([id, rel, expectedDomain]) => {
      const doc = JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue;
      expect(detectWorkspacePackDomain(doc, rel), rel).toBe(expectedDomain);
      return { id, repoPath: rel, currentDoc: doc };
    });
    const rep = analyzeWorkspaceQualityRollup(inputs, null);
    expect(rep.auditedFiles).toBe(13);
    expect(rep.unsupportedFiles).toBe(0);
  });

  it("classifies and audits cast packs and relay networks across all 30 workspace domains", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const castAndRelay: Array<[string, string, string]> = [
      ["tacsim.cast.aitken_highport", "cast/aitken_highport.json", "cast"],
      ["tacsim.cast.ceres_freeport", "cast/ceres_freeport.json", "cast"],
      ["tacsim.relay.luna_ceres", "relays/luna_ceres.json", "relay_network"],
      ["tacsim.crew.ceres", "crew/ceres.json", "charter"],
      ["tacsim.passengers.ceres", "passengers/ceres.json", "charter"],
    ];
    const inputs: WorkspaceQualityFileInput[] = castAndRelay.map(([id, rel, expectedDomain]) => {
      const doc = JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue;
      expect(detectWorkspacePackDomain(doc, rel), rel).toBe(expectedDomain);
      return { id, repoPath: rel, currentDoc: doc };
    });
    const before = analyzeWorkspaceQualityRollup(inputs, null);
    expect(before.auditedFiles).toBe(5);
    expect(before.unsupportedFiles).toBe(0);

    expect(before.totalErrors).toBe(0);
  });

  it("detects baseline-vs-staged quality regressions, which the release pipeline reports and does not heal", () => {
    const cleanDrill: JsonValue = {
      version: 1,
      id: "tacsim.tool.drill_core_mk1",
      label: "Mk1 core drill",
      role: {
        drill: {
          cycle_s: 1800,
          rock_factor: 2,
          energy_cu: 2000,
          yield_t: { lean: 1, fair: 2, rich: 3 },
        },
      },
      note: "Standard Mk1 drill.",
    };
    const regressedDrill = {
      version: 1,
      id: "tacsim.tool.drill_core_mk1",
      label: "",
      role: { drill: { cycle_s: 0, rock_factor: 0, energy_cu: 0, yield_t: { lean: 0, fair: 0, rich: 0 } } },
    };
    const staged: StagedWorkspaceFile[] = [
      {
        id: "tacsim.tool.drill_core_mk1",
        repoPath: "tools/drill_core_mk1.json",
        baselineDoc: cleanDrill,
        currentDoc: regressedDrill,
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
      {
        id: "tacsim.tool.unchanged",
        repoPath: "tools/unchanged.json",
        baselineDoc: cleanDrill,
        currentDoc: cleanDrill,
        checked: true,
        digest: "sig",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    const deltaBefore = analyzeWorkspaceQualityDelta(staged, null);
    expect(deltaBefore.hasRegressions).toBe(true);
    expect(deltaBefore.regressedFileIds).toEqual(["tacsim.tool.drill_core_mk1"]);
    expect(deltaBefore.netScoreDelta).toBeLessThan(0);

    const pipe = runWorkspaceReleasePipeline(staged, null, []);
    expect(pipe.changed).toBe(true);
    expect(pipe.prunedIds).toEqual(["tacsim.tool.unchanged"]);
    // Only the version moves: the drill ships at version 1.
    const raised = { ...regressedDrill, version: 2 };
    expect(pipe.files.map((f) => f.currentDoc)).toEqual([raised]);
    expect(pipe.updatedDocs).toEqual([{ id: "tacsim.tool.drill_core_mk1", nextDoc: raised }]);
    expect(pipe.regressionsBefore).toBe(1);
    expect(pipe.regressionsAfter).toBe(1);
    expect(pipe.composedPrBody).toContain("### Content Studio advice (30 domains)");
    expect(buildPrQualitySectionMarkdown(pipe.rollupAfter, pipe.deltaAfter)).toContain("Change since the baseline:");
    expect(runWorkspaceReleasePipeline(pipe.files, null, []).changed).toBe(false);
  });

  it("aggregates all 15 shipped cross-pack matrices into a unified Executive Catalog Dossier & Remediation Plan (Engines #160/#161)", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const shippedPaths: Array<[string, string]> = [
      ["tacsim.weapon.mg_coax", "weapons/mg_coax.json"],
      ["tacsim.weapon.autocannon_30", "weapons/autocannon_30.json"],
      ["tacsim.weapon.cannon_105", "weapons/cannon_105.json"],
      ["tacsim.weapon.laser_mk1", "weapons/laser_mk1.json"],
      ["tacsim.weapon.missile_lr", "weapons/missile_lr.json"],
      ["tacsim.sensor.visual_mk1", "sensors/visual_mk1.json"],
      ["tacsim.sensor.thermal_mk1", "sensors/thermal_mk1.json"],
      ["tacsim.ecm.ecm_mk1", "sensors/ecm_mk1.json"],
      ["tacsim.ecm.eccm_mk1", "sensors/eccm_mk1.json"],
      ["tacsim.unit.line_tank", "units/line_tank.json"],
      ["tacsim.unit.corvette", "units/corvette.json"],
      ["tacsim.space.fits", "space/fits.json"],
      ["tacsim.space.mounts", "space/mounts.json"],
      ["tacsim.market.goods", "market/goods.json"],
      ["tacsim.industry.recipes", "industry/recipes-v2.json"],
      ["tacsim.industry.hulls", "industry/hulls-v2.json"],
      ["neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json"],
      ["neighborhood.stickney_yards", "atlas/neighborhood.stickney_yards.json"],
      ["cast.ceres_freeport", "cast/ceres_freeport.json"],
      ["cast.stickney_yards", "cast/stickney_yards.json"],
      ["tacsim.resolution", "resolution.json"],
      ["tacsim.ammo.ap_30", "ammunition/ap_30.json"],
      ["tacsim.ammo.ball_762", "ammunition/ball_762.json"],
      ["tacsim.ammo.he_105", "ammunition/he_105.json"],
      ["tacsim.ammo.laser_charge", "ammunition/laser_charge.json"],
      ["tacsim.ammo.missile_round", "ammunition/missile_round.json"],
      ["tacsim.cores", "cores/cores.json"],
      ["tacsim.plants", "plants/plants.json"],
      ["tacsim.relay.service", "relays/service-v1.json"],
      ["tacsim.relay.manufacture", "relays/manufacture-v1.json"],
      ["tacsim.hardware.governed", "hardware/governed_hardware.json"],
      ["tacsim.passengers.ceres", "passengers/ceres.json"],
      ["tacsim.passengers.stickney", "passengers/stickney.json"],
      ["tacsim.crew.ceres", "crew/ceres.json"],
      ["tacsim.lane.ceres_phobos", "lane/ceres_phobos.json"],
      ["tacsim.tool.battery_mk1", "tools/battery_mk1.json"],
      ["tacsim.tool.drill_core_mk1", "tools/drill_core_mk1.json"],
      ["tacsim.tool.scanner_mk1", "tools/scanner_mk1.json"],
      ["tacsim.resources", "resources.json"],
      ["tacsim.workshop.tariff", "market/workshop_tariff.json"],
      ["tacsim.industry.cab_templates", "industry/cab_templates.json"],
      ["tacsim.quests.first_steps", "quests/first_steps.json"],
      ["tacsim.quests.guided_onboarding", "quests/guided_onboarding.json"],
      ["region.ceres_freeport", "atlas/region.ceres_freeport.json"],
      ["region.stickney_yards", "atlas/region.stickney_yards.json"],
      ["coprates_drill.manifest", "minds/house/coprates_drill.manifest.json"],
      ["coprates_drill.envelope", "minds/house/coprates_drill.envelope.json"],
      ["tacsim.field.raiders", "field/raiders.json"],
      ["tacsim.proving.scenarios", "proving/scenarios.json"],
      ["tacsim.space.picket_cast", "space/picket_cast.json"],
      ["tacsim.arena.mars_canyon", "arenas/mars_canyon.json"],
      ["tacsim.arena.proving_ground", "arenas/proving_ground.json"],
      ["tacsim.arena.winter_valley", "arenas/winter_valley.json"],
    ];

    const files: WorkspaceQualityFileInput[] = shippedPaths.map(([id, rel]) => ({
      id,
      repoPath: rel,
      currentDoc: JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue,
    }));

    const rep = auditWorkspaceCatalogExecutiveMatrix(files, null);
    expect(rep.totalSupportedDomains).toBe(15);
    expect(rep.evaluatedDomainCount).toBe(15);
    expect(rep.totalStagedFiles).toBe(shippedPaths.length);
    expect(rep.markdownDossier).toContain("## Content Studio Executive Catalog Matrix Dossier");
    expect(rep.markdownDossier).toContain("### Domain Matrix Scorecard");
    expect(rep.domains.map((d) => d.domainId).sort()).toEqual([
      "arena_playlist",
      "charter_corridor",
      "economy_supply",
      "encounters_proving",
      "field_ops",
      "ground_support",
      "ground_weapons",
      "mind_doctrines",
      "quest_campaign",
      "region_atlas",
      "relay_hardware",
      "sensor_ew",
      "space_ordnance",
      "stations_casts",
      "unit_fleet",
    ]);
    expect(rep.remediationPlan.length).toBeGreaterThan(0);
    expect(rep.autoHealableActionCount + rep.manualActionCount).toBe(rep.remediationPlan.length);
    expect(rep.markdownDossier).toContain("### Prioritized Remediation Plan");

    const emptyRep = auditWorkspaceCatalogExecutiveMatrix([], null);
    expect(emptyRep.totalSupportedDomains).toBe(15);
    expect(emptyRep.evaluatedDomainCount).toBe(0);
    expect(emptyRep.remediationPlan).toEqual([]);
    expect(emptyRep.verdict).toBe("NO_MATRIX_DOMAINS");
    expect(emptyRep.executiveScore).toBe(0);
  });

  it("catches cross-pack ripple regressions in economy_supply and relay_hardware when removing goods from market/goods.json (Engine #162)", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const goodsDoc = JSON.parse(readFileSync(resolve(root, "market/goods.json"), "utf8")) as {
      goods: Array<{ id: string }>;
    };
    const prunedGoodsDoc: JsonValue = {
      ...goodsDoc,
      goods: goodsDoc.goods.filter(
        (g) => g.id !== "metals" && g.id !== "instrument_boards",
      ),
    } as unknown as JsonValue;

    const load = (rel: string): JsonValue =>
      JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue;

    const staged: WorkspaceExecutiveDeltaFileInput[] = [
      {
        id: "tacsim.market.goods",
        repoPath: "market/goods.json",
        baselineDoc: goodsDoc as unknown as JsonValue,
        currentDoc: prunedGoodsDoc,
      },
      {
        id: "tacsim.industry.recipes",
        repoPath: "industry/recipes-v2.json",
        baselineDoc: load("industry/recipes-v2.json"),
        currentDoc: load("industry/recipes-v2.json"),
      },
      {
        id: "tacsim.hardware.governed",
        repoPath: "hardware/governed_hardware.json",
        baselineDoc: load("hardware/governed_hardware.json"),
        currentDoc: load("hardware/governed_hardware.json"),
      },
      {
        id: "tacsim.relay.service",
        repoPath: "relays/service-v1.json",
        baselineDoc: load("relays/service-v1.json"),
        currentDoc: load("relays/service-v1.json"),
      },
    ];

    const delta = auditWorkspaceExecutiveMatrixDelta(staged, null);
    expect(delta.gateVerdict).toBe("FAIL_REGRESSION");
    expect(delta.hasRegressions).toBe(true);
    expect(delta.regressedDomainIds).toContain("economy_supply");
    expect(delta.regressedDomainIds).toContain("relay_hardware");
    expect(delta.markdownDeltaReport).toContain("## Cross-Domain Executive Matrix Regression Gate");
    const econRow = delta.rows.find((r) => r.domainId === "economy_supply");
    expect(econRow?.trend).toBe("regressed");
    expect(econRow?.newlyIntroducedCodes.length).toBeGreaterThan(0);
  });

  // B-196: the rollup checks a picket's pin against the doctrine that the workspace holds.
  it("reports and heals a picket pin that a staged doctrine has left behind", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const cast = JSON.parse(readFileSync(resolve(root, "space/picket_cast.json"), "utf8")) as JsonValue;
    const source = readFileSync(resolve(root, "minds/belt_raider.rhai"), "utf8");
    const script = (text: string): JsonValue => ({ kind: "mind_script", repo_path: "minds/belt_raider.rhai", source: text });
    const castFile = { id: "cast", repoPath: "space/picket_cast.json", baselineDoc: cast, currentDoc: cast };
    const staged = [
      castFile,
      {
        id: "mind",
        repoPath: "minds/belt_raider.rhai",
        baselineDoc: script(source),
        currentDoc: script(`${source}\n// later\n`),
      },
    ];
    const castRow = (files: WorkspaceQualityFileInput[]) =>
      analyzeWorkspaceQualityRollup(files, null).rows.find((r) => r.id === "cast")!;

    expect(castRow([castFile])).toMatchObject({
      errorCount: 0,
      nextAction: "Doctrine digest not checked: its script is not staged",
    });
    expect(castRow(staged)).toMatchObject({ errorCount: 1, autoFixableCount: 1, readyForRelease: false });
    expect(analyzeWorkspaceQualityDelta(staged, null).regressedFileIds).toEqual(["cast"]);
    expect(
      auditWorkspaceExecutiveMatrixDelta(staged, null).rows.find((r) => r.domainId === "encounters_proving"),
    ).toMatchObject({ trend: "regressed", newlyIntroducedCodes: ["ENCOUNTER_PACK_NOT_READY"] });

    const healed = healWorkspaceStagedPacks(staged, null);
    expect(healed.healedFiles.map((f) => [f.id, f.actionsCount])).toEqual([["cast", 1]]);
    expect(healed.reportAfter.totalErrors).toBe(0);

    // A clone or a batch hands over one file and names the rest: the doctrine among them counts too.
    const beside = healWorkspaceStagedPacks([castFile], null, [staged[1]!]);
    expect(beside.healedFiles.map((f) => [f.id, f.actionsCount])).toEqual([["cast", 1]]);
    expect(beside.reportAfter.totalErrors).toBe(0);
  });
});
