// T-7 (Web half): Generates and pins real Content Studio wizard, editor, repair,
// and batch-macro outputs into `crates/tacsim/tests/support/studio_outputs/`.
// The Rust test `t7_studio_outputs_pass_real_rust_loaders` in
// `crates/tacsim/src/content_studio.rs` decodes every fixture here through the
// real engine loaders (`mush_atlas`, `tacsim::definitions`, `mush_npc`,
// `tacsim::quest`, `mush_pixel`, `tacsim::minds`, `mush_propagation`).
//
// Run with `UPDATE_STUDIO_FIXTURES=1 npx vitest run src/lib/content/studio-loader-fixtures.test.ts`
// whenever a studio generator intentionally changes its output schema.
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { mirrorRedToBlueSpawns } from "./arena-studio";
import { previewBatchMacro } from "./batch-rebalance";
import { autoCenterLookFrames } from "./look-silhouette-audit";
import { buildMindStarterTemplate } from "./mind-script-editor";
import { applyNpcModelToDoc, extractNpcModels } from "./npc-editor";
import { applyQuestModelToDoc, extractQuestModels } from "./quest-editor";
import { repairRelayServiceSla } from "./relay-conduct-studio";
import { stampStationWingTemplate } from "./station-autolayout";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import {
  buildNewComponentDraft,
  buildNewLookDraft,
  buildNewStationDraft,
  buildNewUnitDraft,
} from "./studio-wizards";

const REPO_ROOT = path.resolve(__dirname, "../../../..");
const CONTENT_DIR = path.join(REPO_ROOT, "crates/tacsim/content");
const FIXTURE_DIR = path.join(REPO_ROOT, "crates/tacsim/tests/support/studio_outputs");
const UPDATE = process.env.UPDATE_STUDIO_FIXTURES === "1";

function readRepoJson(relPath: string): JsonValue {
  return JSON.parse(readFileSync(path.join(CONTENT_DIR, relPath), "utf8")) as JsonValue;
}

function assertMatchesFixture(name: string, content: string): void {
  const fullPath = path.join(FIXTURE_DIR, name);
  if (UPDATE) {
    mkdirSync(FIXTURE_DIR, { recursive: true });
    writeFileSync(fullPath, content, "utf8");
  }
  const expected = readFileSync(fullPath, "utf8").replace(/\r\n/g, "\n");
  expect(content.replace(/\r\n/g, "\n"), `Fixture drift in ${name}; re-run with UPDATE_STUDIO_FIXTURES=1 and verify Rust T-7`).toBe(expected);
}

function formatJson(doc: JsonValue): string {
  return `${JSON.stringify(doc, null, 2)}\n`;
}

describe("T-7: Studio wizard, editor, repair, and batch fixtures stay in sync with Rust real-loader tests", () => {
  it("pins station wizard, companion cast/region, and Stamp Wing outputs", () => {
    const station = buildNewStationDraft({
      slug: "vesta_depot",
      name: "Vesta Depot",
      archetype: "orbital_hub",
      decks: 2,
      includeStarterCast: true,
      includeRegionPack: true,
    });
    assertMatchesFixture("wizard_station.json", formatJson(station.primary.doc));

    const regionCompanion = station.companions.find((c) => c.repoPath.includes("region."));
    const castCompanion = station.companions.find((c) => c.repoPath.includes("cast/"));
    expect(regionCompanion).toBeDefined();
    expect(castCompanion).toBeDefined();
    assertMatchesFixture("wizard_station_region.json", formatJson(regionCompanion!.doc));
    assertMatchesFixture("wizard_station_cast.json", formatJson(castCompanion!.doc));

    // The wizard's hull has no free 55 by 30 m, so the wing is refused. The fixture on disk is from
    // before that rule (53a, B-153): its wing stands outside the hull, and the gate now says so.
    const stamped = stampStationWingTemplate(station.primary.doc, 0, "market_wing");
    expect(stamped.error).toContain("no free 55 by 30 m");
    expect(stamped.doc).toBe(station.primary.doc);
    const outside = JSON.parse(
      readFileSync(path.join(FIXTURE_DIR, "editor_station_stamped_wing.json"), "utf8"),
    ) as JsonValue;
    const codes = validateStationBlueprint(extractStationBlueprint(outside)!).map((i) => i.code);
    expect(codes.filter((c) => c === "outside_hull")).toHaveLength(3);
  });

  it("pins unit/ship wizards, component wizards, and look sprite-sheet wizard + auto-center", () => {
    const tank = buildNewUnitDraft({
      slug: "test_tank",
      label: "Test Tank Mk1",
      archetype: "line_tank",
    });
    assertMatchesFixture("wizard_unit_tank.json", formatJson(tank.primary.doc));

    const hauler = buildNewUnitDraft({
      slug: "test_hauler",
      label: "Test Bulk Hauler",
      archetype: "bulk_hauler",
    });
    assertMatchesFixture("wizard_unit_hauler.json", formatJson(hauler.primary.doc));

    const weapon = buildNewComponentDraft({
      slug: "test_railgun",
      label: "Test Railgun",
      archetype: "weapon",
    });
    assertMatchesFixture("wizard_component_weapon.json", formatJson(weapon.primary.doc));

    const sensor = buildNewComponentDraft({
      slug: "test_jammer",
      label: "Test ECM Pod",
      archetype: "sensor_ecm",
    });
    assertMatchesFixture("wizard_component_sensor.json", formatJson(sensor.primary.doc));

    const mount = buildNewComponentDraft({
      slug: "test_laser_mount",
      label: "Test Space Laser",
      archetype: "space_mount",
    });
    assertMatchesFixture("wizard_component_space_mount.json", formatJson(mount.primary.doc));

    const recipe = buildNewComponentDraft({
      slug: "test_alloy_recipe",
      label: "Test Alloy Recipe",
      archetype: "recipe",
    });
    assertMatchesFixture("wizard_component_recipe.json", formatJson(recipe.primary.doc));

    const look = buildNewLookDraft({
      slug: "test_tank_look",
      label: "Test Tank Look",
      unitId: "tacsim.unit.test_tank",
      shortCode: "TT",
      spriteKind: "vehicle",
      includeStarterSprites: true,
    });
    const centered = autoCenterLookFrames(look.primary.doc);
    assertMatchesFixture("wizard_look_centered.json", formatJson(centered.doc));
  });

  it("pins NPC crew/passenger editor, quest editor, arena mirror, relay repair, batch macro, and mind templates", () => {
    // NPC editor with crew & passenger terms applied to a real shipped cast pack
    const castDoc = readRepoJson("cast/ceres_freeport.json");
    const npcs = extractNpcModels(castDoc);
    expect(npcs.length).toBeGreaterThan(0);
    const editedNpcDoc = applyNpcModelToDoc(castDoc, {
      ...npcs[0]!,
      interfaces: Array.from(new Set([...npcs[0]!.interfaces, "hire", "passenger"])),
      crewTerms: {
        schema: 1,
        npc: npcs[0]!.entryId,
        port: "ceres_freeport",
        duties: ["combat"],
        fee_minor: 12000,
        daily_wage_minor: 1200,
      },
      passengerTerms: {
        npc: npcs[0]!.entryId,
        origin: "ceres_freeport",
        destination: "stickney_yards",
        fare_minor: 35000,
        deadline_days: 14,
        opening: "Need a clean berth to Stickney Yards before the lock closes.",
        settled: "Passage settled; manifest stamped.",
      },
    });
    assertMatchesFixture("editor_cast_npc_terms.json", formatJson(editedNpcDoc));

    // Quest editor with pack-qualified prerequisite applied to a real shipped quest pack
    const questDoc = readRepoJson("quests/first_steps.json");
    const quests = extractQuestModels(questDoc);
    expect(quests.length).toBeGreaterThan(0);
    const editedQuestDoc = applyQuestModelToDoc(questDoc, {
      ...quests[0]!,
      title: "Verified Studio Quest",
    });
    assertMatchesFixture("editor_quest_updated.json", formatJson(editedQuestDoc));

    // Arena Red->Blue mirror on a real shipped arena
    const arenaDoc = readRepoJson("arenas/proving_ground.json");
    const mirroredArena = mirrorRedToBlueSpawns(arenaDoc);
    assertMatchesFixture("editor_arena_mirrored.json", formatJson(mirroredArena));

    // Relay Service SLA repair from broken bounds on top of real shipped relays/service-v1.json
    const brokenRelay = JSON.parse(
      JSON.stringify(readRepoJson("relays/service-v1.json")),
    ) as Record<string, Record<string, unknown>>;
    brokenRelay.policy!.bytes_per_unit = 64;
    brokenRelay.policy!.short_message_bytes = 512;
    brokenRelay.policy!.burst_units = 4;
    brokenRelay.retail!.priority_minor = brokenRelay.retail!.standard_minor;
    const brokenTariff = (brokenRelay.billing!.tariff as Record<string, unknown>);
    brokenTariff.priority_minor = brokenTariff.standard_minor;
    brokenTariff.sovereign_minor = brokenTariff.standard_minor;
    const repairedRelay = repairRelayServiceSla(brokenRelay as JsonValue);
    expect(repairedRelay.fixedCount).toBeGreaterThanOrEqual(6);
    assertMatchesFixture("repair_relay_service.json", formatJson(repairedRelay.doc));

    // Batch macro scaling armor on real shipped line_tank
    const lineTankDoc = readRepoJson("units/line_tank.json");
    const batch = previewBatchMacro(
      [{ id: "tacsim.pack.line_tank", repoPath: "units/line_tank.json", currentDoc: lineTankDoc }],
      { kind: "scale_unit_armor", deltaPct: 10, filterText: "" },
    );
    expect(batch.affectedFiles).toHaveLength(1);
    assertMatchesFixture("batch_unit_armor_scaled.json", formatJson(batch.affectedFiles[0]!.nextDoc));

    // Batch macro scaling weapon cycle/heat on real shipped cannon_105
    const cannonDoc = readRepoJson("weapons/cannon_105.json");
    const batchWeapon = previewBatchMacro(
      [{ id: "tacsim.pack.cannon_105", repoPath: "weapons/cannon_105.json", currentDoc: cannonDoc }],
      { kind: "scale_weapon_cycle_heat", deltaPct: -10, filterText: "" },
    );
    expect(batchWeapon.affectedFiles).toHaveLength(1);
    assertMatchesFixture("batch_weapon_scaled.json", formatJson(batchWeapon.affectedFiles[0]!.nextDoc));

    // Starter mind scripts
    assertMatchesFixture("mind_starter_picket.rhai", `${buildMindStarterTemplate("picket")}\n`);
    assertMatchesFixture("mind_starter_miner.rhai", `${buildMindStarterTemplate("miner")}\n`);
    assertMatchesFixture("mind_starter_escort.rhai", `${buildMindStarterTemplate("escort")}\n`);
  });
});
