// Pins what the corridor, sky, encounter and conduct tools of the studio write, in
// `crates/tacsim/tests/support/studio_presets/`, one file per tool. The Rust module
// `studio_presets` in the `domain_world` test group runs the studio's own Check and Publish on each
// file, and `TacSimStudioPresetGoldenTests` holds the Unity twin to the same files.
//
// Run with `UPDATE_STUDIO_FIXTURES=1 npx vitest run src/lib/content/studio-preset-goldens.test.ts`
// after an intended change, then run the Rust test.
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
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
import { buildMindStarterTemplate, type MindStarterKind } from "./mind-script-editor";
import {
  OUTER_BODY_PRESETS,
  addOuterBody,
  duplicateOuterBody,
  stampOuterBodyPreset,
  updateOuterBodyMetadata,
} from "./outer-bodies-studio";
import {
  RELAY_SERVICE_PRESETS,
  applyRelayServicePreset,
  applyStandardConvoy,
  healRelayConductSuite,
} from "./relay-conduct-studio";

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
