// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../lib/proto";
import {
  auditPicketCast,
  auditProvingScenarios,
  auditRaidersEncounter,
} from "../lib/content/encounter-studio";
import { emptyCatalog, type CatalogData } from "../lib/content/store";
import EncounterStudio from "./EncounterStudio.svelte";

function loadShipped(relPath: string): JsonValue {
  const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", relPath);
  return JSON.parse(fs.readFileSync(full, "utf-8")) as JsonValue;
}

function makeCatalog(): CatalogData {
  return {
    ...emptyCatalog(),
    ports: ["ahuna_port", "urvara_port"].map((id) => ({
      id,
      venue: id,
      location: id,
      area: "",
      rooms: {},
      orgs: [],
      vendors: [],
    })),
    units: [
      "tacsim.unit.dray",
      "tacsim.unit.line_tank",
      "tacsim.unit.heavy_mk1",
      "tacsim.unit.corvette",
      "tacsim.unit.raider_heavy",
    ].map((unit_id) => ({
      pack_id: unit_id,
      repo_path: `units/${unit_id}.json`,
      unit_id,
      label: unit_id,
      class: "vehicle",
      is_ship: unit_id.includes("dray") || unit_id.includes("corvette") || unit_id.includes("raider"),
      total_armor: 400,
      total_internals: 200,
      section_count: 4,
      weapon_count: 1,
      interior_room_count: 1,
      dry_mass_t: 40,
    })),
  };
}

describe("Encounter Studio Cross-Pack Auditors & 1-Click Repairs (PR 65)", () => {
  it("audits shipped field/raiders.json, proving/scenarios.json, and space/picket_cast.json at 100% health", () => {
    const cat = makeCatalog();
    expect(auditRaidersEncounter(loadShipped("field/raiders.json"), cat).encounterScore).toBe(100);
    expect(auditProvingScenarios(loadShipped("proving/scenarios.json"), cat).encounterScore).toBe(100);
    expect(auditPicketCast(loadShipped("space/picket_cast.json"), cat).encounterScore).toBe(100);
  });

  it("repairs out-of-reach raider ramp, resolve overflow, and threat cap in one click", async () => {
    const broken: JsonValue = {
      schema: 5,
      raiders: [
        {
          id: "tacsim.raider.test",
          label: "Broken Raiders",
          leader: "Test",
          organization: "Syndicate",
          resolve_permille: 1500,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Barge", cell: [10, 10], ramp: [30, 10] },
          units: [{ unit: "tacsim.unit.line_tank", name: "One", heading_mdeg: -90000 }],
          director: { presence_flights: 3, ore_kg: 1000, cooldown_ic_s: 0, threat: 5 },
        },
      ],
    };
    const cat = makeCatalog();
    let updated: JsonValue | null = null;
    const { getByTestId, getByRole } = render(EncounterStudio, {
      props: {
        documentJson: broken,
        shape: "raiders_table",
        catalog: cat,
        onChange: (next) => {
          updated = next;
        },
      },
    });
    expect(getByTestId("raiders-audit").textContent).toContain("RAMP_OUT_OF_REACH");
    await fireEvent.click(getByRole("button", { name: /Normalize Raider Party Bounds/i }));
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(updated).not.toBeNull();
    expect(auditRaidersEncounter(updated!, cat).encounterScore).toBe(100);
  });

  it("mirrors asymmetric proving ground spawns and clamps out-of-bounds cells in one click", async () => {
    const broken: JsonValue = {
      format: 1,
      ground: "tacsim.arena.proving_ground",
      chassis: { I: "tacsim.unit.line_tank", II: "tacsim.unit.line_tank", III: "tacsim.unit.heavy_mk1" },
      scenarios: [
        { name: "duel", mode: "skirmish", red: [[100, 97], [100, 97], [300, 98]], blue: [[150, 97]] },
      ],
    };
    const cat = makeCatalog();
    let updated: JsonValue | null = null;
    const { getByTestId, getByRole } = render(EncounterStudio, {
      props: {
        documentJson: broken,
        shape: "proving_scenarios",
        catalog: cat,
        onChange: (next) => {
          updated = next;
        },
      },
    });
    expect(getByTestId("scenarios-audit").textContent).toContain("OUT_OF_BOUNDS_SPAWN");
    await fireEvent.click(getByRole("button", { name: /Mirror & Clamp Scenario Spawns/i }));
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(updated).not.toBeNull();
    expect(auditProvingScenarios(updated!, cat).encounterScore).toBe(100);
  });

  it("aligns diverging space picket raider intercept vector in one click", async () => {
    const validSha = "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e";
    const diverging: JsonValue = {
      corvette: {
        commander: "C",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        doctrine: "picket",
        doctrine_sha256: validSha,
        pos_m: [-6000, 0, 0],
        vel_mmps: [10000, 0, 0],
      },
      raider: {
        commander: "R",
        hull_name: "Raider",
        unit: "tacsim.unit.raider_heavy",
        doctrine: "raider",
        doctrine_sha256: validSha,
        pos_m: [120000, 0, 0],
        vel_mmps: [25000, 0, 0],
      },
      drone: { doctrine: "drone", doctrine_sha256: validSha },
    };
    const cat = makeCatalog();
    let updated: JsonValue | null = null;
    const { getByTestId, getByRole } = render(EncounterStudio, {
      props: {
        documentJson: diverging,
        shape: "picket_cast",
        catalog: cat,
        onChange: (next) => {
          updated = next;
        },
      },
    });
    expect(getByTestId("picket-audit").textContent).toContain("DIVERGING_INTERCEPT_VECTOR");
    await fireEvent.click(getByRole("button", { name: /Align Raider Intercept Vector/i }));
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(updated).not.toBeNull();
    expect(auditPicketCast(updated!, cat).encounterScore).toBe(100);
  });
});
