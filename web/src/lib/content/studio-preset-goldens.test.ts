// Pins what the corridor, sky, encounter and conduct tools of the studio write, in
// `crates/tacsim/tests/support/studio_presets/`, one file per tool. The Rust module
// `studio_presets` in the `domain_world` test group runs the studio's own Check and Publish on each
// file, and `TacSimStudioPresetGoldenTests` holds the Unity twin to the same files. The people and
// quests of `people.json` go through Check on a booted server, in the `split_boundary` test group.
//
// Run with `UPDATE_STUDIO_FIXTURES=1 npx vitest run src/lib/content/studio-preset-goldens.test.ts`
// after an intended change, then run the Rust test.
import { mkdirSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { upsertCorridorTradeLeg } from "./corridor-voyage-sim";
import {
  PICKET_ENGAGEMENT_PRESETS,
  RAIDER_WAVE_PRESETS,
  addRaiderWaveFromPreset,
  applyPicketEngagementPreset,
  doctrineSourcesOf,
  duplicateRaiderParty,
  healEncounterSuite,
  mutateScenarioSpawn,
  updatePicketActor,
  updateProvingScenarioMode,
  updateRaiderParty,
} from "./encounter-studio";
import { ARENA_SCENARIO_PRESETS, applyArenaScenarioPreset } from "./arena-studio";
import {
  AMMUNITION_PRESETS,
  COMPUTE_CORE_PRESETS,
  POWER_PLANT_PRESETS,
  RESOLUTION_CURVE_PRESETS,
  buildAmmunitionPresetPatch,
  buildComputeCorePresetPatch,
  buildPowerPlantPresetPatch,
  buildResolutionPresetPatch,
} from "./ballistics-power-studio";
import { GOOD_ARCHETYPE_PRESETS, stampGoodPreset } from "./goods-catalog-audit";
import { GOVERNED_HARDWARE_PRESETS, applyGovernedHardwarePreset } from "./hardware-relay-studio";
import { HULL_LAYUP_PRESETS, stampHullLayupPreset } from "./hull-layup-audit";
import { INDUSTRY_RECIPE_PRESETS, stampIndustryRecipePreset } from "./industry-facility-audit";
import { MINING_TOOL_PRESETS, applyMiningToolPreset } from "./resource-tool-audit";
import { SENSOR_EW_PRESETS, applySensorEwPreset } from "./sensor-ew-matrix";
import { SPACE_FIT_PRESETS, applySpaceFitPreset } from "./space-fit-audit";
import { SPACE_MOUNT_PRESETS, applySpaceMountPreset } from "./space-mount-ballistics";
import { WORKSHOP_TARIFF_PRESETS, applyWorkshopTariffPreset } from "./workshop-cab-audit";
import { buildMindStarterTemplate, type MindStarterKind } from "./mind-script-editor";
import { applyNpcModelToDoc, extractNpcModels, relocateNpcToPort, type NpcEditorModel } from "./npc-editor";
import {
  OUTER_BODY_PRESETS,
  addOuterBody,
  duplicateOuterBody,
  stampOuterBodyPreset,
  updateOuterBodyMetadata,
} from "./outer-bodies-studio";
import { applyQuestModelToDoc, extractQuestModels } from "./quest-editor";
import {
  RELAY_SERVICE_PRESETS,
  applyRelayServicePreset,
  applyStandardConvoy,
  healRelayConductSuite,
} from "./relay-conduct-studio";
import { emptyCatalog } from "./store";

const REPO_ROOT = path.resolve(__dirname, "../../../..");
const CONTENT_DIR = path.join(REPO_ROOT, "crates/tacsim/content");
const GOLDEN_DIR = path.join(REPO_ROOT, "crates/tacsim/tests/support/studio_presets");
const UPDATE = process.env.UPDATE_STUDIO_FIXTURES === "1";

interface Change {
  /** A JSON pointer: `-` appends, and a key that is there is replaced. */
  at: string;
  value: JsonValue;
}

const isObj = (v: unknown): v is Record<string, JsonValue> =>
  typeof v === "object" && v !== null && !Array.isArray(v);

/** What turns `base` into `next`. A key or a row that goes away is a fault. */
function changes(base: JsonValue, next: JsonValue, at = ""): Change[] {
  if (JSON.stringify(base) === JSON.stringify(next)) return [];
  // A person who leaves a station takes the last use of its pin with them, so this list is whole.
  if (at === "/manifest/requires") return [{ at, value: next }];
  if (isObj(base) && isObj(next)) {
    expect(Object.keys(base).filter((k) => !(k in next)), at).toEqual([]);
    return Object.keys(next).flatMap((k) =>
      k in base ? changes(base[k]!, next[k]!, `${at}/${k}`) : [{ at: `${at}/${k}`, value: next[k]! }],
    );
  }
  if (Array.isArray(base) && Array.isArray(next) && base.every(isObj)) {
    expect(next.length, at).toBeGreaterThanOrEqual(base.length);
    return next.flatMap((row, i) =>
      i < base.length ? changes(base[i]!, row, `${at}/${i}`) : [{ at: `${at}/-`, value: row }],
    );
  }
  return [{ at, value: next }];
}

function shipped(repoPath: string): JsonValue {
  return JSON.parse(readFileSync(path.join(CONTENT_DIR, repoPath), "utf8")) as JsonValue;
}

function hold(tool: string, golden: unknown): void {
  const full = path.join(GOLDEN_DIR, `${tool}.json`);
  const text = `${JSON.stringify(golden, null, 2)}\n`;
  if (UPDATE) {
    mkdirSync(GOLDEN_DIR, { recursive: true });
    writeFileSync(full, text, "utf8");
  }
  expect(
    text,
    `${tool}.json has drifted; re-run with UPDATE_STUDIO_FIXTURES=1 and run the Rust test`,
  ).toBe(readFileSync(full, "utf8").replace(/\r\n/g, "\n"));
}

/** The parts of the server's catalog that a move to another port reads. */
function shippedCatalog() {
  type Doc = { manifest: { id: string; version: number }; entries: Record<string, { kind: string; def: Record<string, string> }> };
  const catalog = emptyCatalog();
  for (const [id, { kind, def }] of Object.entries((shipped("lane/ceres_phobos.json") as unknown as Doc).entries)) {
    if (kind !== "port") continue;
    catalog.ports.push({ id, venue: def.venue!, area: def.area!, location: def.location!, rooms: {}, orgs: [], vendors: [] });
    const atlas = `atlas/${def.area!}.json`;
    const station = shipped(atlas) as unknown as Doc;
    const rooms = Object.entries(station.entries).filter(([, entry]) => entry.kind === "room");
    catalog.stations.push({
      pack_id: def.area!, name: "", repo_path: atlas, version: 1, latched_version: null, exit_count: 0,
      rooms: rooms.map(([room]) => ({ id: room, name: "", details: [] })),
    } as unknown as (typeof catalog.stations)[number]);
    catalog.packs.push({
      id: def.area!, repo_path: atlas, family: "corridor", kind: "neighborhood", version: station.manifest.version,
      entry_count: rooms.length, latched_version: null, retired: false,
    });
  }
  return catalog;
}

function pin(tool: string, id: string, repoPath: string, cases: Array<[name: string, doc: JsonValue]>): void {
  const base = shipped(repoPath);
  hold(tool, {
    tool,
    cases: cases.map(([name, doc]) => ({
      name,
      files: [{ id, repo_path: repoPath, adds: changes(base, doc) }],
    })),
  });
}

describe("the golden files of the studio's tools, which the server's Check reads", () => {
  it("trade_leg", () => {
    const lane = shipped("lane/ceres_phobos.json");
    const leg = (params: Omit<Parameters<typeof upsertCorridorTradeLeg>[1], "buyPortId" | "sellPortId">) => {
      const res = upsertCorridorTradeLeg(lane, { buyPortId: "ceres_port", sellPortId: "stickney_port", ...params });
      expect(res.reason).toBeUndefined();
      return res.doc;
    };
    pin("trade_leg", "tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", [
      ["first_vendors", leg({ goodId: "carbon_feedstock", askCr: 9.55, bidCr: 14.2 })],
      [
        "named_vendors",
        leg({ goodId: "metals", askCr: 210, bidCr: 285, buyVendorOrg: "coop", sellVendorOrg: "stickney_yards" }),
      ],
      ["lines_that_are_there", leg({ goodId: "metals", askCr: 180.55, bidCr: 243 })],
    ]);
  });

  it("people", () => {
    const catalog = shippedCatalog();
    const people = (doc: JsonValue, edit: (npc: NpcEditorModel) => NpcEditorModel): JsonValue =>
      extractNpcModels(doc).reduce((next, npc) => applyNpcModelToDoc(next, edit(npc), catalog.packs), doc);
    const packs = ["cast", "crew", "passengers", "quests"].flatMap((dir) =>
      readdirSync(path.join(CONTENT_DIR, dir))
        // `_v1` is an old text of a pack that the studio opens at its newer version.
        .filter((file) => file.endsWith(".json") && !file.endsWith("_v1.json"))
        .sort()
        .map((file) => `${dir}/${file}`),
    );
    const files = (edit: (doc: JsonValue) => JsonValue) =>
      packs.flatMap((repo_path) => {
        const base = shipped(repo_path) as { manifest: { id: string } };
        const adds = changes(base, edit(base));
        return adds.length > 0 ? [{ id: base.manifest.id, repo_path, adds }] : [];
      });
    hold("people", {
      tool: "people",
      cases: [
        {
          name: "edited",
          files: files((doc) => {
            const written = people(doc, (npc) => ({ ...npc, persona: `${npc.persona} Keeps a spare seal.` }));
            return extractQuestModels(written).reduce((next, quest) => {
              quest.title += " again";
              quest.checkpoints[0]!.title += " again";
              return applyQuestModelToDoc(next, quest, catalog.packs);
            }, written);
          }),
        },
        {
          name: "moved",
          files: files((doc) =>
            people(doc, (npc) => {
              if (npc.role === "station") return npc;
              const at = npc.crewTerms?.port ?? npc.passengerTerms?.origin;
              return relocateNpcToPort(npc, at === "ceres" ? "stickney_port" : "ceres_port", catalog);
            }),
          ),
        },
      ],
    });
  });

  // The Rust module `studio_scripts` in the `domain_arena` test group flies a hull with each one.
  it("starter_minds", () => {
    const kinds: MindStarterKind[] = ["picket", "miner", "escort", "flanker", "heavy_anchor", "brawler_kiter"];
    hold("starter_minds", { minds: kinds.map((kind) => ({ kind, source: buildMindStarterTemplate(kind) })) });
  });

  it("outer_bodies", () => {
    const sky = shipped("sky/outer_bodies.json");
    pin("outer_bodies", "tacsim.sky.outer_bodies", "sky/outer_bodies.json", [
      ...OUTER_BODY_PRESETS.map((p): [string, JsonValue] => [`preset ${p.id}`, stampOuterBodyPreset(sky, p.id).doc]),
      ...["planet", "moon", "asteroid_cluster"].map((outerKind): [string, JsonValue] => [
        `add ${outerKind}`,
        addOuterBody(sky, { outerKind }).doc,
      ]),
      ...["ceres_halo", "europa"].map((id): [string, JsonValue] => [`duplicate ${id}`, duplicateOuterBody(sky, id).doc]),
      [
        "edit kirkwood_gap_3_1",
        updateOuterBodyMetadata(sky, "kirkwood_gap_3_1", {
          orbitAu: 2.7,
          phaseDegAtEpoch: 50,
          recalcKeplerPeriod: true,
        }),
      ],
    ]);
  });

  it("raiders", () => {
    const table = shipped("field/raiders.json");
    const skulk = { organization: "Skulk Syndicate", rampCell: [60, 20] as [number, number] };
    const broken = updateRaiderParty(table, 1, { ...skulk, director: { threat: 0, cooldown_ic_s: -60 } });
    const every = [...RAIDER_WAVE_PRESETS, RAIDER_WAVE_PRESETS[0]!].reduce(
      (doc, preset) => addRaiderWaveFromPreset(doc, preset.id).doc,
      duplicateRaiderParty(table, 1).doc,
    );
    pin("raiders", "field/raiders.json", "field/raiders.json", [
      ["healed", healEncounterSuite(broken, "raiders_table").doc],
      ["copied_and_stamped", every],
    ]);
  });

  it("component_presets", () => {
    type Pack = { manifest: { id: string }; entries: Record<string, { def: Record<string, JsonValue> }> };
    const cases: Array<{ name: string; files: unknown[] }> = [];
    const add = (name: string, repo_path: string, edit: (doc: JsonValue, entry: string) => JsonValue) => {
      const base = shipped(repo_path);
      const { manifest, entries } = base as unknown as Pack;
      const next = edit(base, Object.keys(entries ?? {})[0] ?? "");
      // A preset writes the whole definition of the entry anew.
      const written = (next as unknown as Pack).entries;
      const adds = entries
        ? Object.keys(written)
            .filter((id) => JSON.stringify(written[id]) !== JSON.stringify(entries[id]))
            .map((id) => ({ at: `/entries/${id}`, value: written[id] }))
        : changes(base, next);
      cases.push({ name, files: [{ id: manifest?.id ?? repo_path, repo_path, adds }] });
    };
    const patch = (values: Record<string, unknown>) => (doc: JsonValue, entry: string) => {
      const next = structuredClone(doc) as unknown as Pack;
      Object.assign(next.entries[entry]!.def, values);
      return next as unknown as JsonValue;
    };
    for (const p of AMMUNITION_PRESETS) add(`ammunition ${p.id}`, "ammunition/ap_30.json", patch(buildAmmunitionPresetPatch(p.id)));
    for (const p of COMPUTE_CORE_PRESETS) add(`core ${p.id}`, "cores/cores.json", patch(buildComputeCorePresetPatch(p.id)));
    for (const p of POWER_PLANT_PRESETS) add(`plant ${p.id}`, "plants/plants.json", patch(buildPowerPlantPresetPatch(p.id)));
    for (const p of RESOLUTION_CURVE_PRESETS)
      add(`curve ${p.id}`, "resolution.json", (doc, entry) =>
        patch(buildResolutionPresetPatch(p.id, (doc as unknown as Pack).entries[entry]!.def.error_terms))(doc, entry),
      );
    for (const p of SENSOR_EW_PRESETS)
      add(`sensor ${p.id}`, "sensors/visual_mk1.json", (doc, entry) => applySensorEwPreset(doc, entry, p.id));
    for (const p of SPACE_MOUNT_PRESETS)
      add(`mount ${p.id}`, "space/mounts.json", (doc) =>
        applySpaceMountPreset(doc, `tacsim.space_mount.${p.id}`, p.id),
      );
    for (const p of SPACE_FIT_PRESETS)
      add(`fit ${p.id}`, "space/fits.json", (doc, entry) => applySpaceFitPreset(doc, entry, p.id));
    for (const p of GOOD_ARCHETYPE_PRESETS) add(`good ${p.id}`, "market/goods.json", (doc) => stampGoodPreset(doc, p.id).doc);
    for (const p of MINING_TOOL_PRESETS)
      add(`tool ${p.id}`, `tools/${p.id.split("_")[0]!.replace("drill", "drill_core")}_mk1.json`, (doc) =>
        applyMiningToolPreset(doc, p.id),
      );
    for (const p of INDUSTRY_RECIPE_PRESETS)
      add(`recipe ${p.id}`, "industry/recipes-v2.json", (doc) => stampIndustryRecipePreset(doc, p.id).doc);
    for (const p of HULL_LAYUP_PRESETS) add(`hull ${p.id}`, "industry/hulls-v2.json", (doc) => stampHullLayupPreset(doc, p.id).doc);
    for (const p of WORKSHOP_TARIFF_PRESETS)
      add(`tariff ${p.id}`, "market/workshop_tariff.json", (doc) => applyWorkshopTariffPreset(doc, p.id));
    for (const p of GOVERNED_HARDWARE_PRESETS)
      add(`cores ${p.id}`, "hardware/governed_hardware.json", (doc) =>
        applyGovernedHardwarePreset(doc, "tacsim.hardware.catalogue", p.id),
      );
    for (const p of ARENA_SCENARIO_PRESETS)
      add(`arena ${p.id}`, "arenas/proving_ground.json", (doc) => applyArenaScenarioPreset(doc, p.id));
    hold("component_presets", { tool: "component_presets", cases });
  });

  it("proving_scenarios", () => {
    const table = shipped("proving/scenarios.json");
    const two = [104, 105].reduce(
      (doc, x) => mutateScenarioSpawn(doc, 1, "red", { type: "add", cell: [x, 97] }),
      table,
    );
    pin("proving_scenarios", "proving/scenarios.json", "proving/scenarios.json", [
      ["mode", updateProvingScenarioMode(table, 1, "hold")],
      ["healed_side", healEncounterSuite(two, "proving_scenarios").doc],
    ]);
  });

  it("picket_cast", () => {
    const cast = shipped("space/picket_cast.json");
    const source = readFileSync(path.join(CONTENT_DIR, "minds/interdictor_patrol.rhai"), "utf8").replace(/\r\n/g, "\n");
    const sources = doctrineSourcesOf([{ kind: "mind_script", repo_path: "minds/interdictor_patrol.rhai", source }]);
    pin("picket_cast", "space/picket_cast.json", "space/picket_cast.json", [
      ...PICKET_ENGAGEMENT_PRESETS.map((p): [string, JsonValue] => [
        `preset ${p.id}`,
        applyPicketEngagementPreset(cast, p.id),
      ]),
      ["doctrine", updatePicketActor(cast, "raider", { doctrine: "interdictor_patrol" }, sources)],
    ]);
  });

  it("proving_conduct", () => {
    const conduct = shipped("proving/conduct.json") as Record<string, JsonValue>;
    const heavy = {
      ...conduct,
      escort: "tacsim.unit.heavy_mk1",
      maximum_ms: 180000,
      seeds: [2350],
      escort_cases: conduct.cases!,
      cargo: { ...(conduct.cargo as Record<string, JsonValue>), commodity: "structural_alloys", quantity: 2 },
    };
    pin("proving_conduct", "proving/conduct.json", "proving/conduct.json", [
      ["standard_convoy", applyStandardConvoy(heavy)],
      ["healed", healRelayConductSuite(heavy, "proving_conduct").doc],
    ]);
  });

  it("relay_service", () => {
    const relay = shipped("relays/service-v1.json") as Record<string, Record<string, JsonValue>>;
    const broken = {
      ...relay,
      policy: { ...relay.policy, burst_units: 4, window_start_s: 86000, deferred_min_s: -1 },
      retail: { ...relay.retail, priority_minor: 100 },
    } as JsonValue;
    pin("relay_service", "relays/service-v1.json", "relays/service-v1.json", [
      ...RELAY_SERVICE_PRESETS.map((p): [string, JsonValue] => [`preset ${p.id}`, applyRelayServicePreset(relay, p.id)]),
      ["healed", healRelayConductSuite(broken, "relay_service").doc],
    ]);
  });
});
