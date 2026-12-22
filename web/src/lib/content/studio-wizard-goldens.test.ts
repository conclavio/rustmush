// Pins what every offered wizard writes in `crates/tacsim/tests/support/studio_wizards/`, one file
// per wizard. The Rust module `studio_wizards` in the `domain_world` test group runs the studio's
// own Check and Publish on each file, and `TacSimContentWizardGoldenTests` holds the Unity twin to
// the same files.
//
// The first case of each wizard is what the dialog makes when nothing is changed in it. Run with
// `UPDATE_STUDIO_FIXTURES=1 npx vitest run src/lib/content/studio-wizard-goldens.test.ts` after an
// intended change, then run the Rust test.
import { mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { buildStorefrontBundleDraft } from "./storefront-bundle";
import {
  buildNewArenaDraft,
  buildNewCastPackDraft,
  buildNewComponentDraft,
  buildNewLookDraft,
  buildNewMindDoctrineDraft,
  buildNewQuestPackDraft,
  buildNewRegionBiomeDraft,
  buildNewStationDraft,
  buildNewUnitDraft,
  UNOFFERED_WIZARDS,
  type WizardResult,
} from "./studio-wizards";

const REPO_ROOT = path.resolve(__dirname, "../../../..");
const CONTENT_DIR = path.join(REPO_ROOT, "crates/tacsim/content");
const GOLDEN_DIR = path.join(REPO_ROOT, "crates/tacsim/tests/support/studio_wizards");
const UPDATE = process.env.UPDATE_STUDIO_FIXTURES === "1";

interface GoldenFile {
  id: string;
  repo_path: string;
  /** The whole file. */
  doc?: JsonValue;
  /** The text of a script. */
  source?: string;
  /** For a file that patches a shipped pack: what it adds, by JSON pointer (`-` appends). */
  adds?: Array<{ at: string; value: JsonValue }>;
}

interface GoldenCase {
  name: string;
  /** In the order that they are published. */
  files: GoldenFile[];
}

/** What `next` adds to `base`; anything other than an addition is a fault. */
function additions(base: JsonValue, next: JsonValue, at = ""): Array<{ at: string; value: JsonValue }> {
  if (Array.isArray(base) && Array.isArray(next)) {
    expect(next.slice(0, base.length), at).toEqual(base);
    return next.slice(base.length).map((value) => ({ at: `${at}/-`, value }));
  }
  if (base && next && typeof base === "object" && typeof next === "object") {
    const b = base as Record<string, JsonValue>;
    const n = next as Record<string, JsonValue>;
    expect(Object.keys(b).filter((k) => !(k in n)), at).toEqual([]);
    return Object.keys(n).flatMap((k) =>
      k in b ? additions(b[k]!, n[k]!, `${at}/${k}`) : [{ at: `${at}/${k}`, value: n[k]! }],
    );
  }
  expect(next, at).toEqual(base);
  return [];
}

function files(result: WizardResult): GoldenFile[] {
  return [result.primary, ...result.companions].map((f) =>
    f.repoPath.endsWith(".rhai")
      ? { id: f.id, repo_path: f.repoPath, source: (f.doc as { source: string }).source }
      : { id: f.id, repo_path: f.repoPath, doc: f.doc },
  );
}

function pin(wizard: string, cases: GoldenCase[]): void {
  const full = path.join(GOLDEN_DIR, `${wizard}.json`);
  const text = `${JSON.stringify({ wizard, cases }, null, 2)}\n`;
  if (UPDATE) {
    mkdirSync(GOLDEN_DIR, { recursive: true });
    writeFileSync(full, text, "utf8");
  }
  const golden = readFileSync(full, "utf8").replace(/\r\n/g, "\n");
  expect(
    text,
    `${wizard}.json has drifted; re-run with UPDATE_STUDIO_FIXTURES=1 and run the Rust test`,
  ).toBe(golden);
}

describe("the wizards' golden files, which the server's Check reads", () => {
  it("station", () => {
    const [station, cast, region] = files(
      buildNewStationDraft({
        slug: "vesta_outpost",
        name: "Vesta Outpost",
        archetype: "orbital_hub",
        decks: 2,
        includeStarterCast: true,
      }),
    );
    pin("station", [{ name: "orbital_hub", files: [region!, station!, cast!] }]);
  });

  it("unit", () => {
    pin("unit", [
      {
        name: "corvette",
        files: files(
          buildNewUnitDraft({ slug: "clipper_mk1", label: "Clipper Fast Hauler", archetype: "corvette" }),
        ),
      },
    ]);
  });

  it("look", () => {
    pin("look", [
      {
        name: "vehicle",
        files: files(
          buildNewLookDraft({
            slug: "vanguard_tank",
            label: "Vanguard Tank",
            unitId: "tacsim.unit.vanguard_tank",
            shortCode: "VGD",
            sections: ["hull", "turret"],
            weaponSlots: ["cannon_105", "coax_mg"],
            spriteKind: "vehicle",
            includeStarterSprites: true,
          }),
        ),
      },
    ]);
  });

  it("component", () => {
    pin("component", [
      {
        name: "weapon",
        files: files(
          buildNewComponentDraft({ slug: "rail_75", label: "75 mm railgun", archetype: "weapon" }),
        ),
      },
    ]);
  });

  it("storefront", () => {
    const read = (rel: string): JsonValue =>
      JSON.parse(readFileSync(path.join(CONTENT_DIR, rel), "utf8")) as JsonValue;
    const bases = [
      read("atlas/neighborhood.ceres_freeport.json"),
      read("cast/ceres_freeport.json"),
      read("lane/ceres_phobos.json"),
    ] as const;
    const spec = {
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "room.c10_slack_line",
      clerkName: "Tamsin Sato",
      capitalMajor: 60000,
      faction: "company",
    };
    const patch = (extra: Parameters<typeof buildStorefrontBundleDraft>[0]): GoldenFile[] => {
      const result = buildStorefrontBundleDraft(extra, ...bases);
      return [result.primary, ...result.companions].map((f, i) => ({
        id: f.id,
        repo_path: f.repoPath,
        adds: additions(bases[i]!, f.doc),
      }));
    };
    pin("storefront", [
      {
        name: "sells",
        files: patch({
          ...spec,
          vendorSlug: "belt_alloys_factor",
          orgName: "Belt Alloys Factor",
          goods: [{ good: "structural_alloys", askPriceMajor: 720, stockQty: 240 }],
        }),
      },
      {
        name: "sells_and_buys",
        files: patch({
          ...spec,
          vendorSlug: "slack_line_chandler",
          orgName: "Slack Line Chandler",
          clerkName: "Ines Okoro",
          goods: [
            { good: "provisions", askPriceMajor: 12, stockQty: 40 },
            { good: "carbon_ore", askPriceMajor: 0, stockQty: 0, bidPriceMajor: 50, intakeQty: 60 },
          ],
        }),
      },
      {
        // What Unity's `New Wizard` button sends on the corridor tab.
        name: "unity_new_wizard",
        files: patch({
          ...spec,
          roomId: "room.c01_berth_gallery",
          vendorSlug: "custom_factor_4",
          orgName: "Custom Factor 4",
          clerkName: "Factor Clerk 4",
          goods: [{ good: "structural_alloys", askPriceMajor: 720, stockQty: 240 }],
        }),
      },
    ]);
  });

  it("quest", () => {
    pin(
      "quest",
      (["station_onboarding", "trade_delivery", "branching_choice_arc"] as const).map((archetype, i) => ({
        name: archetype,
        files: files(
          buildNewQuestPackDraft({
            slug: i === 0 ? "freeport_dispatch" : `freeport_dispatch_${i + 1}`,
            label: "Freeport Dispatch",
            archetype,
            // An NPC gives at most eight quests, and all of these go onto one world.
            giverNpc: i === 2 ? "npc.qureshi" : "npc.petrossian",
          }),
        ),
      })),
    );
  });

  it("arena", () => {
    pin(
      "arena",
      (["crossroads_skirmish", "twin_ridge_assault", "proving_duel_ground"] as const).map((archetype, i) => ({
        name: archetype,
        files: files(
          buildNewArenaDraft({
            slug: i === 0 ? "dust_basin" : `dust_basin_${i + 1}`,
            label: "Dust Basin",
            archetype,
            unitId: "tacsim.unit.line_tank",
            holdSeconds: 120,
          }),
        ),
      })),
    );
  });

  it("cast", () => {
    pin(
      "cast",
      (["station_operations", "trade_consortium", "frontier_garrison"] as const).map((archetype, i) => ({
        name: archetype,
        files: files(
          buildNewCastPackDraft({
            slug: i === 0 ? "vesta_hub" : `vesta_hub_${i + 1}`,
            label: "Vesta Hub",
            archetype,
            primaryRoom: "room.c04_concourse",
            secondaryRoom: "room.c07_exchange",
          }),
        ),
      })),
    );
  });

  it("region", () => {
    pin(
      "region",
      (["regolith_crater_basin", "orbital_belt_cluster", "canyon_ice_shelf"] as const).map((archetype, i) => ({
        name: archetype,
        files: files(
          buildNewRegionBiomeDraft({
            slug: i === 0 ? "vesta_basin" : `vesta_basin_${i + 1}`,
            label: "Vesta Basin",
            archetype,
            body: "vesta",
            groundResolutionCm: 1000,
          }),
        ),
      })),
    );
  });

  it("mind", () => {
    pin(
      "mind",
      (["skirmish_picket", "armored_vanguard", "command_overwatch"] as const).map((archetype, i) => {
        const [manifest, envelope, script] = files(
          buildNewMindDoctrineDraft({
            slug: i === 0 ? "iron_picket" : `iron_picket_${i + 1}`,
            label: "Iron Picket",
            archetype,
            publisher: "house",
          }),
        );
        return { name: archetype, files: [script!, envelope!, manifest!] };
      }),
    );
  });

  it("has a file for each of the twelve wizards but the unoffered ones", () => {
    const all = [
      "arena", "cast", "component", "corridor", "encounter", "look",
      "mind", "quest", "region", "station", "storefront", "unit",
    ];
    expect(readdirSync(GOLDEN_DIR).sort()).toEqual(
      all.filter((w) => !(w in UNOFFERED_WIZARDS)).map((w) => `${w}.json`),
    );
  });
});
