// The two rules of Q-53-21 that hold for every healer of the Content Studio: a healer leaves the
// shipped content as it is, and Heal All keeps a reference to something new in the same workspace.
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { isDeepStrictEqual } from "node:util";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { healArenaGraphAndSpawns } from "./arena-route-audit";
import { analyzeBallisticsPowerPackReadiness, healBallisticsPowerPack } from "./ballistics-power-studio";
import { syncAllPackCommands } from "./cast-pack-audit";
import { detectEncounterSuiteKind, doctrineSourcesOf, healEncounterSuite } from "./encounter-studio";
import { normalizeGoodsPriceTiers, repairInvalidGoodMeasures } from "./goods-catalog-audit";
import { healGroundWeaponPack } from "./ground-weapon-audit";
import { repairGovernedHardware } from "./hardware-relay-studio";
import { healHullLayupFleetPack } from "./hull-layup-audit";
import { autoCenterLookFrames, syncLookSizeToModel } from "./look-silhouette-audit";
import { healMindSuite, type MindSuiteKind } from "./mind-envelope-studio";
import { extractNpcModels } from "./npc-editor";
import { healOuterBodiesPack } from "./outer-bodies-studio";
import { healQuestPackIntegrity } from "./quest-integrity-audit";
import { healRelayConductSuite, type RelayConductSuiteKind } from "./relay-conduct-studio";
import { syncRelayStationCoverage } from "./relay-coverage-audit";
import { normalizeResourceCodes, normalizeToolSortieParams } from "./resource-tool-audit";
import { computeSemanticDiff } from "./semantic-diff";
import { healSensorEwPack } from "./sensor-ew-matrix";
import { healShipInterior, healShipInteriorFull } from "./ship-interior-audit";
import { healShipFlightLogistics } from "./ship-logistics-rail-audit";
import { healSpaceFitPack } from "./space-fit-audit";
import { healSpaceMountPack } from "./space-mount-ballistics";
import { healStationDetails } from "./station-detail-audit";
import { extractStationBlueprint } from "./station-layout-editor";
import { healStationReleaseGateFull } from "./station-release-gate";
import { healUnitHardpointLoadout } from "./unit-hardpoint-audit";
import { healUnitReleaseGateFull } from "./unit-release-gate";
import { healUnitVulnerabilityIntegrity } from "./unit-vulnerability";
import { clampTariffToBayCeiling, repairCabTemplateConflicts } from "./workshop-cab-audit";
import { buildEffectiveWorkspaceCatalog } from "./staged-catalog-overlay";
import { emptyCatalog, type CatalogData } from "./store";
import { buildNewStationDraft } from "./studio-wizards";
import { detectWorkspacePackDomain, healWorkspaceStagedPacks } from "./workspace-quality-rollup";

const CRATES = path.resolve(__dirname, "../../../../crates");

interface ContentFile {
  id: string;
  repoPath: string;
  baselineDoc: JsonValue | null;
  currentDoc: JsonValue;
}

function readContent(dir: string): ContentFile[] {
  return (readdirSync(dir, { recursive: true }) as string[])
    .filter((name) => name.endsWith(".json"))
    .sort()
    .map((name) => {
      const doc = JSON.parse(readFileSync(path.join(dir, name), "utf8")) as JsonValue;
      const repoPath = name.replaceAll("\\", "/");
      const id = (doc as { manifest?: { id?: string } }).manifest?.id ?? repoPath;
      return { id, repoPath, baselineDoc: doc, currentDoc: doc };
    });
}

const SHIPPED = readContent(path.join(CRATES, "tacsim/content"));
const LOOKS = readContent(path.join(CRATES, "mush-pixel/looks"));
const MINDS = path.join(CRATES, "tacsim/content/minds");
const SCRIPTS: ContentFile[] = (readdirSync(MINDS, { recursive: true }) as string[])
  .filter((name) => name.endsWith(".rhai"))
  .map((name) => {
    const repoPath = `minds/${name.replaceAll("\\", "/")}`;
    const doc = { kind: "mind_script", repo_path: repoPath, source: readFileSync(path.join(MINDS, name), "utf8") };
    return { id: repoPath, repoPath, baselineDoc: doc, currentDoc: doc };
  });
const DOCTRINES = doctrineSourcesOf(SCRIPTS.map((f) => f.currentDoc));
/** What the server's catalog holds when it runs the shipped content. */
const LIVE: CatalogData = buildEffectiveWorkspaceCatalog(SHIPPED, emptyCatalog()).catalog;

function shipped(repoPath: string): ContentFile {
  const file = SHIPPED.find((f) => f.repoPath === repoPath)!;
  return { ...file, currentDoc: structuredClone(file.currentDoc) };
}

type Repair = (doc: JsonValue, file: ContentFile) => JsonValue;

function domainOf(file: ContentFile): string {
  return SCRIPTS.includes(file) ? "mind_script" : detectWorkspacePackDomain(file.currentDoc, file.repoPath);
}
function entryIds(doc: JsonValue, kind: string): string[] {
  const entries = (doc as { entries?: Record<string, { kind?: string }> }).entries ?? {};
  return Object.keys(entries).filter((id) => entries[id]?.kind === kind);
}

/**
 * Each healer that a button of the studio calls on one pack, with the packs that its panel opens.
 */
const HEALERS: Record<string, { domains: string[]; run: Repair }> = {
  healQuestPackIntegrity: { domains: ["quest"], run: (doc, f) => healQuestPackIntegrity(doc, LIVE, f.id).doc },
  healStationReleaseGateFull: { domains: ["station"], run: (doc) => healStationReleaseGateFull(doc, LIVE).doc },
  healStationDetails: {
    domains: ["station"],
    run: (doc) => healStationDetails(doc, extractStationBlueprint(doc)!).doc,
  },
  healUnitReleaseGateFull: { domains: ["unit"], run: (doc) => healUnitReleaseGateFull(doc).doc },
  healUnitHardpointLoadout: { domains: ["unit"], run: (doc) => healUnitHardpointLoadout(doc).doc },
  healUnitVulnerabilityIntegrity: { domains: ["unit"], run: (doc) => healUnitVulnerabilityIntegrity(doc).doc },
  healShipFlightLogistics: { domains: ["unit"], run: (doc) => healShipFlightLogistics(doc).doc },
  healShipInterior: { domains: ["unit"], run: (doc) => healShipInterior(doc).doc },
  healShipInteriorFull: { domains: ["unit"], run: (doc) => healShipInteriorFull(doc).doc },
  healGroundWeaponPack: { domains: ["ground_weapon"], run: (doc) => healGroundWeaponPack(doc).doc },
  healBallisticsPowerPack: { domains: ["ballistics_power"], run: (doc) => healBallisticsPowerPack(doc).doc },
  healSensorEwPack: { domains: ["sensor_ew"], run: (doc) => healSensorEwPack(doc).doc },
  healSpaceMountPack: { domains: ["space_mount"], run: (doc) => healSpaceMountPack(doc).doc },
  healSpaceFitPack: { domains: ["space_fit"], run: (doc) => healSpaceFitPack(doc, LIVE.units).doc },
  healHullLayupFleetPack: {
    domains: ["hull_layup"],
    run: (doc) => healHullLayupFleetPack(doc, LIVE.units, LIVE.goods).doc,
  },
  healOuterBodiesPack: { domains: ["outer_bodies"], run: (doc) => healOuterBodiesPack(doc).doc },
  healArenaGraphAndSpawns: { domains: ["arena"], run: (doc) => healArenaGraphAndSpawns(doc).doc },
  healEncounterSuite: {
    domains: ["raiders_table", "proving_scenarios", "picket_cast"],
    run: (doc) => healEncounterSuite(doc, detectEncounterSuiteKind(doc), LIVE, DOCTRINES).doc,
  },
  healMindSuite: {
    domains: ["mind_envelope", "mind_manifest", "mind_script"],
    run: (doc, f) => healMindSuite(doc, domainOf(f) as MindSuiteKind).doc,
  },
  repairInvalidGoodMeasures: { domains: ["goods"], run: (doc) => repairInvalidGoodMeasures(doc).updated },
  normalizeGoodsPriceTiers: { domains: ["goods"], run: (doc) => normalizeGoodsPriceTiers(doc).doc },
  repairGovernedHardware: {
    domains: ["governed_hardware"],
    run: (doc) =>
      [...entryIds(doc, "hardware_catalogue"), ...entryIds(doc, "hardware_recipe")].reduce(
        (now, id) => repairGovernedHardware(now, id, LIVE.goods).doc,
        doc,
      ),
  },
  clampTariffToBayCeiling: { domains: ["workshop_tariff"], run: (doc) => clampTariffToBayCeiling(doc).doc },
  repairCabTemplateConflicts: { domains: ["cab_templates"], run: (doc) => repairCabTemplateConflicts(doc).doc },
  normalizeResourceCodes: { domains: ["resource_table"], run: (doc) => normalizeResourceCodes(doc).doc },
  normalizeToolSortieParams: { domains: ["mining_tool"], run: (doc) => normalizeToolSortieParams(doc).doc },
  healRelayConductSuite: {
    domains: ["relay_service", "proving_conduct"],
    run: (doc, f) => healRelayConductSuite(doc, domainOf(f) as RelayConductSuiteKind, LIVE).doc,
  },
  syncRelayStationCoverage: {
    domains: ["relay_network"],
    run: (doc) => {
      const next = structuredClone(doc) as { entries: Record<string, { def: Record<string, unknown> }> };
      for (const id of entryIds(doc, "relay_network")) {
        next.entries[id]!.def = syncRelayStationCoverage(next.entries[id]!.def, LIVE.stations).def as Record<string, unknown>;
      }
      return next as unknown as JsonValue;
    },
  },
  syncAllPackCommands: {
    domains: ["cast", "charter", "station"],
    run: (doc) => syncAllPackCommands(doc, extractNpcModels(doc)).updated,
  },
  autoCenterLookFrames: { domains: ["look"], run: (doc) => autoCenterLookFrames(doc).doc },
  syncLookSizeToModel: { domains: ["look"], run: (doc) => syncLookSizeToModel(doc, LIVE.models).doc },
};

const STATIONS_IN_HOUSE_STYLE = [
  "atlas/neighborhood.kirkwood_depot.json",
  "atlas/neighborhood.malapert_exchange.json",
  "atlas/neighborhood.mercury_relay.json",
  "atlas/neighborhood.phobos_exchange.json",
];
/**
 * The healer that still changes shipped files: it writes prose. Take it out of this list when it is
 * mended or withdrawn.
 */
const STILL_CHANGED: Record<string, string[]> = { healStationDetails: STATIONS_IN_HOUSE_STYLE };

describe("the healers of the Content Studio (Q-53-21)", () => {
  it("find nothing to change in any shipped file, pressed one by one or as Heal All", () => {
    const files = [...SHIPPED, ...LOOKS, ...SCRIPTS];
    expect(files.length).toBeGreaterThan(130);
    const changed: Record<string, string[]> = {};
    for (const [name, healer] of Object.entries(HEALERS)) {
      const own = files.filter((f) => healer.domains.includes(domainOf(f)));
      expect(own.length, name).toBeGreaterThan(0);
      const hit = own.filter((f) => !isDeepStrictEqual(healer.run(f.currentDoc, f), f.currentDoc));
      if (hit.length > 0) changed[name] = hit.map((f) => f.repoPath);
    }
    expect(changed).toEqual(STILL_CHANGED);
    for (const catalog of [null, LIVE]) {
      expect(healWorkspaceStagedPacks(files, catalog).healedFiles.map((f) => f.repoPath)).toEqual([]);
      for (const f of files) expect(healWorkspaceStagedPacks([f], catalog).healed, f.repoPath).toBe(false);
    }
  });

  it("names every healer of the studio in the test above", () => {
    const modules = import.meta.glob("./*.ts", { query: "?raw", import: "default", eager: true }) as Record<string, string>;
    const names = Object.entries(modules)
      .filter(([file]) => !file.endsWith(".test.ts"))
      .flatMap(([, source]) => [...source.matchAll(/^export function (heal\w+)\(/gm)].map((m) => m[1]!));
    const elsewhere = ["healWorkspaceStagedPacks", "healPackReleaseGraph"];
    expect(names.filter((n) => !(n in HEALERS) && !elsewhere.includes(n))).toEqual([]);
  });

  it("Heal All mends a quest and keeps each reference to something new in the workspace", () => {
    // A new station with its starter cast, a new good and a new tank.
    const station = buildNewStationDraft({
      slug: "vesta_outpost",
      name: "Vesta Outpost",
      archetype: "orbital_hub",
      decks: 2,
      includeStarterCast: true,
    });
    const staged: ContentFile[] = [station.primary, ...(station.companions ?? [])].map((d) => ({
      id: d.id,
      repoPath: d.repoPath,
      baselineDoc: null,
      currentDoc: d.doc,
    }));
    const cast = staged.find((f) => f.repoPath.startsWith("cast/"))!;
    const newNpc = Object.keys((cast.currentDoc as { entries: object }).entries).find((k) => k.startsWith("npc."))!;

    /* eslint-disable @typescript-eslint/no-explicit-any */
    const goods = shipped("market/goods.json") as any;
    goods.currentDoc.goods.push({ ...goods.currentDoc.goods[0], id: "belt_silk", label: "Belt Silk" });
    const unit = shipped("units/line_tank.json") as any;
    unit.id = "tacsim.pack.silk_tank";
    unit.repoPath = "units/silk_tank.json";
    unit.currentDoc.manifest.id = unit.id;
    unit.currentDoc.entries = { "tacsim.unit.silk_tank": Object.values(unit.currentDoc.entries)[0] };

    // Each of these names something new.
    const raiders = shipped("field/raiders.json") as any;
    raiders.currentDoc.raiders[0].units[0].unit = "tacsim.unit.silk_tank";
    const hardware = shipped("hardware/governed_hardware.json") as any;
    hardware.currentDoc.entries["tacsim.hardware.catalogue"].def.die_chain[0][0].good = "belt_silk";
    const rounds = shipped("ammunition/ap_30.json") as any;
    rounds.currentDoc.entries["tacsim.ammunition.ap_35"] = rounds.currentDoc.entries["tacsim.ammunition.ap_30"];
    const gun = shipped("weapons/autocannon_30.json") as any;
    gun.currentDoc.entries["tacsim.weapon.autocannon_30"].def.ammunition = "tacsim.ammunition.ap_35";
    const mounts = shipped("space/mounts.json") as any;
    mounts.currentDoc.entries["tacsim.space_mount.new_laser"] = mounts.currentDoc.entries["tacsim.space_mount.turret_laser"];
    const fits = shipped("space/fits.json") as any;
    fits.currentDoc.entries["tacsim.space_fit.dray"].def.mounts[0].mount = "tacsim.space_mount.new_laser";

    const quest = shipped("quests/first_steps.json") as any;
    const questId = Object.keys(quest.currentDoc.entries)[0]!;
    const questDef = quest.currentDoc.entries[questId].def;
    questDef.npc = newNpc;
    questDef.npc_pack = cast.id;
    quest.currentDoc.entries["quest.after"] = structuredClone(quest.currentDoc.entries[questId]);
    const after = quest.currentDoc.entries["quest.after"].def;
    after.prerequisite = { completed: { quest: `${quest.id}/${questId}` } };
    const questMended = structuredClone(quest.currentDoc);
    after.prerequisite = { completed: { quest: questId } };
    /* eslint-enable @typescript-eslint/no-explicit-any */

    staged.push(goods, unit, raiders, hardware, rounds, gun, mounts, fits, quest);
    const healed = healWorkspaceStagedPacks(staged, LIVE);
    const byPath = Object.fromEntries(healed.healedFiles.map((f) => [f.repoPath, f.nextDoc]));
    expect(byPath).toEqual({
      "quests/first_steps.json": questMended,
    });
  });

  /* eslint-disable @typescript-eslint/no-explicit-any */
  it("Heal All leaves a legal but unusual value and an unknown name as the author wrote them", () => {
    const edits: Array<[string, (doc: any) => void]> = [
      ["market/goods.json", (d) => { d.goods.find((g: any) => g.id === "metals").reference_major = 60; }],
      ["field/raiders.json", (d) => { d.raiders[0].units[0].ore_kg = 900; }],
      ["field/raiders.json", (d) => { d.raiders[0].units[0].unit = "tacsim.unit.line_tnak"; }],
      ["field/raiders.json", (d) => { d.raiders[1].director = null; }],
      ["proving/conduct.json", (d) => { d.escort = "tacsim.unit.line_tnak"; }],
      ["industry/hulls-v2.json", (d) => { d.entries.dray.def.outputs[0].commodity = "tacsim.hull_kit.drya"; }],
      ["industry/hulls-v2.json", (d) => { d.entries.dray.def.inputs[0].commodity = "structural_aloys"; }],
      ["industry/hulls-v2.json", (d) => { d.entries.dray.def.requires = ["tacsim.yrad"]; }],
      ["industry/hulls-v2.json", (d) => { d.entries.dray.def.work_units += 7; }],
      ["space/picket_cast.json", (d) => { d.raider.doctrine = "belt_radier"; }],
      ["space/picket_cast.json", (d) => { d.raider.unit = "tacsim.unit.raider_hevy"; }],
      ["proving/scenarios.json", (d) => { d.chassis.I = "tacsim.unit.line_tnak"; }],
      ["relays/service-v1.json", (d) => { d.billing.governments[0].port = "cers_port"; }],
      ["relays/service-v1.json", (d) => { d.policy.burst_units = 9; }],
      ["sky/outer_bodies.json", (d) => { d.entries.triton.def.parent = "neptuen"; }],
      ["market/workshop_tariff.json", (d) => { d.tariff.max_multiplier_permille = 2500; }],
      ["relays/service-v1.json", (d) => { d.billing.governments.pop(); }],
      ["sensors/thermal_mk1.json", (d) => { d.entries["tacsim.sensor.thermal_mk1"].def.max_attenuation = 0; }],
      ["sensors/visual_mk1.json", (d) => { d.entries["tacsim.sensor.visual_mk1"].def.share_range_cells = 200; }],
      ["sensors/visual_mk1.json", (d) => {
        Object.assign(d.entries["tacsim.sensor.visual_mk1"].def.signature[0], { class: "gruond", moving_permille: 10 });
      }],
      ["sensors/ecm_mk1.json", (d) => { d.entries["tacsim.sensor.ecm_mk1"].def.jamming.signature_permille = 990; }],
      ["sensors/eccm_mk1.json", (d) => {
        d.entries["tacsim.sensor.eccm_mk1"].def.emission.signature_recovery_permille = 1000;
      }],
      ["plants/plants.json", (d) => { d.entries["tacsim.plant.light_mk1"].def.mass_kg = 900; }],
      ["plants/plants.json", (d) => { d.entries["tacsim.plant.light_mk1"].def.states = ["off", "online"]; }],
      ["cores/cores.json", (d) => { d.entries["tacsim.core.line"].def.governed = false; }],
      ["ammunition/ap_30.json", (d) => { d.entries["tacsim.ammunition.ap_30"].def.penetration_class = "frangible"; }],
      ["resolution.json", (d) => { Object.assign(d.entries["tacsim.resolution.stock"].def, { p_min: 500, p_max: 500 }); }],
      // The heals of guns, fits and mounts put stock content here, so Heal All leaves these kinds out.
      ["weapons/cannon_105.json", (d) => { d.entries["tacsim.weapon.cannon_105"].def.ammunition = "tacsim.ammunition.he_501"; }],
      ["space/fits.json", (d) => { d.entries["tacsim.space_fit.dray"].def.mounts[0].mount = "tacsim.space_mount.turret_lazer"; }],
      ["space/mounts.json", (d) => {
        const { laser } = d.entries["tacsim.space_mount.turret_laser"].def.family;
        d.entries["tacsim.space_mount.turret_laser"].def.family = { lazer: { ...laser, base_damage: 41 } };
      }],
      // No such section. The escort also has no drive, which is legal.
      ["units/tv_escort.json", (d) => { d.entries["tacsim.unit.tv_escort"].def.components[0].section = "nose"; }],
    ];
    for (const [repoPath, change] of edits) {
      const file = shipped(repoPath) as any;
      change(file.currentDoc);
      expect(file.currentDoc, repoPath).not.toEqual(file.baselineDoc);
      expect(healWorkspaceStagedPacks([file], LIVE).healedFiles, repoPath).toEqual([]);
    }
  });

  it("Heal All adds no stock entry to a new pack that holds one", () => {
    const packs: Array<[string, string]> = [
      ["space/mounts.json", "tacsim.space_mount.twin_tubes"],
      ["plants/plants.json", "tacsim.plant.light_mk1"],
      ["cores/cores.json", "tacsim.core.line"],
      ["industry/hulls-v2.json", "dray"],
      ["sky/outer_bodies.json", "ceres_halo"],
    ];
    for (const [repoPath, only] of packs) {
      const file = shipped(repoPath) as any;
      expect(file.currentDoc.entries[only], `${repoPath} ${only}`).toBeDefined();
      file.currentDoc.entries = { [only]: file.currentDoc.entries[only] };
      expect(healWorkspaceStagedPacks([file], LIVE).healedFiles, repoPath).toEqual([]);
    }
  });

  it("Heal All writes only the field that the server refuses", () => {
    const breaks: Array<[string, string, (doc: any) => void]> = [
      // The givers of these two are in the quest's own pack, so `npc_pack` is not written.
      ["quests/guided_onboarding.json", "entries.quest.guide_01_coop_enroll.def.checkpoints[0].id", (d) => {
        d.entries["quest.guide_01_coop_enroll"].def.checkpoints[0].id = "";
      }],
      ["passengers/stickney.json", "entries.quest.leila_second_reading.def.checkpoints[0].id", (d) => {
        d.entries["quest.leila_second_reading"].def.checkpoints[0].id = "";
      }],
      ["ammunition/ap_30.json", "entries.tacsim.ammunition.ap_30.def.damage", (d) => {
        Object.assign(d.entries["tacsim.ammunition.ap_30"].def, { damage: 0, penetration_class: "frangible" });
      }],
      ["cores/cores.json", "entries.tacsim.core.line.def.class", (d) => {
        d.entries["tacsim.core.line"].def.class = "IV";
      }],
      ["plants/plants.json", "entries.tacsim.plant.light_mk1.def.mass_kg", (d) => {
        Object.assign(d.entries["tacsim.plant.light_mk1"].def, { mass_kg: 0, states: ["off", "online"] });
      }],
      ["industry/hulls-v2.json", "entries.dray.def.work_units", (d) => {
        Object.assign(d.entries.dray.def, { work_units: 0 });
      }],
      ["sensors/visual_mk1.json", "entries.tacsim.sensor.visual_mk1.def.max_attenuation", (d) => {
        Object.assign(d.entries["tacsim.sensor.visual_mk1"].def, { max_attenuation: 101, share_range_cells: 200 });
      }],
      ["relays/service-v1.json", "policy.burst_units", (d) => { d.policy.burst_units = 1; }],
      ["proving/scenarios.json", "format", (d) => { d.format = 2; }],
      ["resolution.json", "entries.tacsim.resolution.stock.def.p_max", (d) => {
        d.entries["tacsim.resolution.stock"].def.p_max = 1200;
      }],
      ["resolution.json", "entries.tacsim.resolution.stock.def.p_min", (d) => {
        d.entries["tacsim.resolution.stock"].def.p_min = 1200;
      }],
      ["resolution.json", "entries.tacsim.resolution.stock.def.hit_curve[0][1]", (d) => {
        d.entries["tacsim.resolution.stock"].def.hit_curve[0][1] = -5;
      }],
    ];
    for (const [repoPath, where, change] of breaks) {
      const file = shipped(repoPath) as any;
      change(file.currentDoc);
      const [healed] = healWorkspaceStagedPacks([file], LIVE).healedFiles;
      const paths = computeSemanticDiff(file.currentDoc, healed?.nextDoc ?? null, Infinity).changes.map((c) => c.path);
      expect(paths, repoPath).toEqual([where]);
    }
  });

  it("Heal All leaves a hit curve that is out of order or too short to the author", () => {
    const edits: Array<(curve: any[]) => void> = [
      (curve) => { curve[1][1] = 500; },
      (curve) => { curve[2][0] = 50; },
      (curve) => { curve[1][1] = 1500; },
      (curve) => { curve.length = 1; },
    ];
    for (const change of edits) {
      const file = shipped("resolution.json") as any;
      const { def } = file.currentDoc.entries["tacsim.resolution.stock"];
      change(def.hit_curve);
      const report = analyzeBallisticsPowerPackReadiness(file.currentDoc);
      expect([report.totalErrors, report.autoFixableCount]).toEqual([1, 0]);
      expect(healWorkspaceStagedPacks([file], LIVE).healedFiles).toEqual([]);

      // A second fault that has a mend does not take the curve along.
      const curve = structuredClone(def.hit_curve);
      def.p_max = 1200;
      const [healed] = healWorkspaceStagedPacks([file], LIVE).healedFiles as any[];
      const after = healed.nextDoc.entries["tacsim.resolution.stock"].def;
      expect([after.p_max, after.hit_curve]).toEqual([1000, curve]);
    }
  });
  /* eslint-enable @typescript-eslint/no-explicit-any */
});
