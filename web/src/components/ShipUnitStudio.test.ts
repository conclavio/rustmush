// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, waitFor } from "@testing-library/svelte";
import type { JsonValue } from "$lib/proto";
import { CATALOG_DUEL_TARGET_PREFIX } from "$lib/content/combat-duel-sim";
import type { ContentStudioRpc } from "$lib/content/rpc";
import type { CatalogData } from "$lib/content/store";
import { analyzeUnitReleaseGate } from "$lib/content/unit-release-gate";
import ShipUnitStudio from "./ShipUnitStudio.svelte";

function makeCorvetteDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.corvette", version: 3, kind: "rules_definition", requires: [], digest: "0".repeat(64) },
    entries: {
      "tacsim.unit.corvette": {
        kind: "unit",
        def: {
          label: "Corvette patrol cutter",
          class: "capital",
          sections: [
            {
              id: "hull",
              facets: [{ id: "front", armor: 120 }, { id: "rear", armor: 60 }],
              internals: 600,
              consequences: [{ kind: "destroy_unit" }],
            },
          ],
          components: [],
          facets: [{ band: "front", sections: [{ section: "hull", weight: 100 }] }],
          silhouettes: [
            { band: "front", width_cm: 1800, height_cm: 1600 },
            { band: "left", width_cm: 6000, height_cm: 1600 },
            { band: "top", width_cm: 6000, height_cm: 1800 },
          ],
          logistics: {
            dry_mass_t: 240,
            berths: 2,
            payload_ceiling_kg: 181000,
            stowage: {
              propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
            },
            drive: { class: "patrol_corvette", law: { flip: { accel_mg: 3000, exhaust_kms: 29394, landing_accel_mg: 500 } } },
          },
          interior: {
            space: "airlock",
            store: "stowage",
            rooms: [{ id: "airlock", name: "Cutter Airlock", kind: "walkable", short_desc: "Lock", desc: "Lock", details: {} }],
            exits: [],
          },
        },
      },
    },
  };
}

describe("ShipUnitStudio component", () => {
  it("renders ship telemetry, allows mounting a weapon, and adds interior compartments", async () => {
    const onChange = vi.fn();
    const { getByText, getByPlaceholderText } = render(ShipUnitStudio, {
      props: {
        documentJson: makeCorvetteDoc(),
        onChange,
      },
    });

    expect(getByText("Spacecraft")).toBeTruthy();
    expect(getByText("Section: hull")).toBeTruthy();

    await fireEvent.click(getByText("Hardpoints & Mobility (0)"));
    await fireEvent.click(getByText("Mount Component"));
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByText("Ship Interior (1)"));
    await fireEvent.input(getByPlaceholderText("e.g. Medbay"), { target: { value: "Combat Bridge" } });
    await fireEvent.click(getByText("Add Compartment"));
    expect(onChange).toHaveBeenCalledTimes(2);
  });

  it("scales hull armor, mirrors asymmetric left/right facets and twin sections, and allocates unique component IDs", async () => {
    const tankDoc: JsonValue = {
      manifest: { id: "tacsim.pack.tank", version: 1, kind: "rules_definition", requires: [] },
      entries: {
        "tacsim.unit.tank": {
          kind: "unit",
          def: {
            label: "Line Tank",
            class: "armour",
            sections: [
              {
                id: "hull",
                facets: [
                  { id: "front", armor: 100 },
                  { id: "left", armor: 80 },
                  { id: "right", armor: 60 },
                ],
                internals: 200,
              },
              {
                id: "left_track",
                facets: [{ id: "left", armor: 50 }],
                internals: 90,
              },
              {
                id: "right_track",
                facets: [{ id: "right", armor: 30 }],
                internals: 70,
              },
            ],
            components: [
              { id: "weapon_2", section: "hull", role: { weapon: "tacsim.weapon.cannon_105" } },
            ],
            facets: [{ band: "front", sections: [{ section: "hull", weight: 100 }] }],
            silhouettes: [],
          },
        },
      },
    };

    const onChange = vi.fn();
    const { getByRole, getByText } = render(ShipUnitStudio, {
      props: {
        documentJson: tankDoc,
        onChange,
      },
    });

    // +10% armor scaling
    await fireEvent.click(getByRole("button", { name: "Armor +10%" }));
    const scaled = onChange.mock.calls[0]![0] as {
      entries: { "tacsim.unit.tank": { def: { sections: Array<{ facets: Array<{ armor: number }> }> } } };
    };
    expect(scaled.entries["tacsim.unit.tank"].def.sections[0]!.facets[0]!.armor).toBe(110);

    // Mirror L/R armor balances both hull left/right (80 & 60 -> 70) and twin tracks (50/30 -> 40, 90/70 -> 80)
    await fireEvent.click(getByRole("button", { name: "Mirror L/R Armor" }));
    const mirrored = onChange.mock.calls[1]![0] as {
      entries: {
        "tacsim.unit.tank": {
          def: { sections: Array<{ id: string; internals: number; facets: Array<{ id: string; armor: number }> }> };
        };
      };
    };
    const secs = mirrored.entries["tacsim.unit.tank"].def.sections;
    expect(secs[0]!.facets.find((f) => f.id === "left")!.armor).toBe(70);
    expect(secs[0]!.facets.find((f) => f.id === "right")!.armor).toBe(70);
    expect(secs[1]!.internals).toBe(80);
    expect(secs[2]!.internals).toBe(80);
    expect(secs[1]!.facets[0]!.armor).toBe(40);
    expect(secs[2]!.facets[0]!.armor).toBe(40);

    // Mounting when weapon_2 already exists (count = 1) must allocate weapon_1 without colliding!
    await fireEvent.click(getByText("Hardpoints & Mobility (1)"));
    await fireEvent.click(getByText("Mount Component"));
    const mounted = onChange.mock.calls[2]![0] as {
      entries: { "tacsim.unit.tank": { def: { components: Array<{ id: string }> } } };
    };
    expect(mounted.entries["tacsim.unit.tank"].def.components.map((c) => c.id)).toEqual([
      "weapon_2",
      "weapon_1",
    ]);
  });

  it("hides Drive & Stowage and Ship Interior tabs on shipped ground unit line_tank (B-76)", () => {
    const tankPath = path.resolve(process.cwd(), "../crates/tacsim/content/units/line_tank.json");
    const lineTankDoc = JSON.parse(fs.readFileSync(tankPath, "utf-8")) as JsonValue;
    const { queryByRole } = render(ShipUnitStudio, {
      props: {
        documentJson: lineTankDoc,
        onChange: vi.fn(),
      },
    });
    expect(queryByRole("button", { name: /Drive & Stowage/ })).toBeNull();
    expect(queryByRole("button", { name: /Ship Interior/ })).toBeNull();
  });

  it("supports dueling against live catalog units and upgrades to exact facet armor via RPC", async () => {
    const tankPath = path.resolve(process.cwd(), "../crates/tacsim/content/units/line_tank.json");
    const heavyPath = path.resolve(process.cwd(), "../crates/tacsim/content/units/heavy_mk1.json");
    const lineTankDoc = JSON.parse(fs.readFileSync(tankPath, "utf-8")) as JsonValue;
    const heavyDoc = JSON.parse(fs.readFileSync(heavyPath, "utf-8")) as JsonValue;

    const catalog: CatalogData = {
      ports: [],
      stations: [],
      npcs: [],
      lore_pools: [],
      goods: [],
      looks: [],
      models: [],
      interfaces: [],
      command_refs: [],
      space_clusters: [],
      outer_bodies: [],
      packs: [],
      units: [
        {
          pack_id: "tacsim.unit.heavy_mk1",
          repo_path: "units/heavy_mk1.json",
          unit_id: "tacsim.unit.heavy_mk1",
          label: "Heavy Tank Mk1",
          class: "armour",
          is_ship: false,
          total_armor: 1400,
          total_internals: 320,
          section_count: 4,
          weapon_count: 2,
          interior_room_count: 0,
          dry_mass_t: 70,
        },
      ],
    };

    const rpc = {
      request: vi.fn(async (req: { op: string; id?: string }) => {
        if (req.op === "read" && req.id === "tacsim.unit.heavy_mk1") {
          return {
            status: "document",
            id: req.id,
            repo_path: "units/heavy_mk1.json",
            latched_version: 1,
            retired: false,
            content: heavyDoc,
          };
        }
        return { status: "error", code: "not_found", message: "missing" };
      }),
    };

    const { getByRole, getByLabelText, getByText } = render(ShipUnitStudio, {
      props: {
        documentJson: lineTankDoc,
        catalog,
        rpc: rpc as never,
        onChange: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Duel & TTK/i }));
    const targetSelect = getByLabelText(/Target Archetype/i) as HTMLSelectElement;
    await fireEvent.change(targetSelect, { target: { value: "catalog:tacsim.unit.heavy_mk1" } });

    await waitFor(() => {
      expect(rpc.request).toHaveBeenCalledWith({ op: "read", id: "tacsim.unit.heavy_mk1" });
      expect(getByText(/Exact facets/i)).toBeTruthy();
      expect(getByText(/Armor Breach \(700\)/i)).toBeTruthy();
    });
  });

  it("opens Side-by-Side Compare workbench, upgrades live catalog opponent over RPC, and renders verdict & deltas", async () => {
    const lineTankDoc: JsonValue = {
      manifest: { id: "tacsim.unit.line_tank", kind: "rules", version: 1, requires: [], digest: "0".repeat(64) },
      entries: {
        "unit.line_tank": {
          kind: "unit",
          def: {
            id: "tacsim.unit.line_tank",
            label: "Line Tank",
            class: "armour",
            sensor_height_cm: 220,
            heat_max: 120,
            heat_dissipation_per_s: 18,
            sections: [
              { id: "hull", internals: 200, facets: [{ id: "front", armor: 420 }, { id: "left", armor: 220 }, { id: "right", armor: 220 }, { id: "rear", armor: 120 }], consequences: [] },
            ],
            components: [
              { id: "main_gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
            ],
            silhouettes: [{ band: "front", width_cm: 350, height_cm: 240 }],
          },
        },
      },
    };
    const heavyDoc: JsonValue = {
      manifest: { id: "tacsim.unit.heavy_mk1", kind: "rules", version: 1, requires: [], digest: "0".repeat(64) },
      entries: {
        "unit.heavy_mk1": {
          kind: "unit",
          def: {
            id: "tacsim.unit.heavy_mk1",
            label: "Heavy Tank Mk1",
            class: "armour",
            sensor_height_cm: 250,
            heat_max: 160,
            heat_dissipation_per_s: 22,
            sections: [
              { id: "hull", internals: 340, facets: [{ id: "front", armor: 700 }, { id: "left", armor: 350 }, { id: "right", armor: 350 }, { id: "rear", armor: 180 }], consequences: [] },
            ],
            components: [
              { id: "main_gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
              { id: "coax", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.autocannon_30" } },
            ],
            silhouettes: [{ band: "front", width_cm: 400, height_cm: 280 }],
          },
        },
      },
    };
    const catalog = {
      packs: [],
      npcs: [],
      stations: [],
      ports: [],
      quests: [],
      units: [
        {
          pack_id: "tacsim.unit.heavy_mk1",
          unit_id: "tacsim.unit.heavy_mk1",
          label: "Heavy Tank Mk1",
          class: "armour",
          is_ship: false,
          dry_mass_t: 0,
          interior_room_count: 0,
          total_armor: 1580,
          total_internals: 340,
          section_count: 1,
        },
      ],
    };
    const rpc = {
      request: vi.fn(async (req: { op: string; id?: string }) => {
        if (req.op === "read" && req.id === "tacsim.unit.heavy_mk1") {
          return { status: "document", id: req.id, repo_path: "units/heavy_mk1.json", latched_version: 1, retired: false, content: heavyDoc };
        }
        return { status: "error", code: "not_found", message: "missing" };
      }),
    };
    const onStatus = vi.fn();
    const onChangeSpy = vi.fn();

    const { getByRole, getByLabelText, getByTestId } = render(ShipUnitStudio, {
      props: {
        documentJson: lineTankDoc,
        catalog: catalog as never,
        rpc: rpc as never,
        onChange: onChangeSpy,
        onStatus,
      },
    });

    await fireEvent.click(getByRole("button", { name: "Side-by-Side Compare" }));
    const compareSelect = getByLabelText("Compare against unit") as HTMLSelectElement;
    await fireEvent.change(compareSelect, { target: { value: "catalog:tacsim.unit.heavy_mk1" } });

    await waitFor(() => {
      expect(rpc.request).toHaveBeenCalledWith({ op: "read", id: "tacsim.unit.heavy_mk1" });
      expect(getByTestId("unit-compare-verdict").textContent).toContain("Exact specs");
      expect(getByTestId("unit-compare-verdict").textContent).toContain("Heavy Tank Mk1 wins duel");
    });

    const table = getByTestId("unit-compare-table");
    expect(table.textContent).toContain("Total Armor");
    expect(table.textContent).toContain("Head-to-Head TTK");

    Object.defineProperty(navigator, "clipboard", { value: { writeText: async () => {} }, configurable: true });
    await fireEvent.click(getByRole("button", { name: "Copy Comparison Markdown" }));
    await waitFor(() =>
      expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Copied side-by-side comparison Markdown")),
    );

    // Switch to Hardpoints & Mobility and apply EW Recon Scout tactical loadout preset
    await fireEvent.click(getByRole("button", { name: /Hardpoints & Mobility/i }));
    await fireEvent.change(getByLabelText("Tactical loadout preset"), {
      target: { value: "ew_recon" },
    });
    await fireEvent.click(getByRole("button", { name: "Apply Loadout Preset" }));
    expect(onChangeSpy).toHaveBeenCalledTimes(1);
    const presetDoc = onChangeSpy.mock.calls[0]![0] as {
      manifest: { requires: Array<{ id: string }> };
      entries: { "unit.line_tank": { def: { components: Array<{ role: { kind: string } }> } } };
    };
    const roles = presetDoc.entries["unit.line_tank"].def.components.map((c) => c.role.kind);
    expect(roles).toContain("ecm");
    expect(roles).toContain("eccm");
    expect(roles).toContain("core");
    expect(roles).toContain("power");
    expect(presetDoc.manifest.requires.some((r) => r.id === "tacsim.pack.ecm_mk1")).toBe(true);
    expect(presetDoc.manifest.requires.some((r) => r.id === "tacsim.pack.eccm_mk1")).toBe(true);
  });

  it("redistributes hull armor with exact total conservation and renders multi-range duel engagement curve", async () => {
    const tankDoc: JsonValue = {
      manifest: { id: "tacsim.pack.line_tank", version: 4, kind: "rules_definition" },
      entries: {
        "tacsim.unit.line_tank": {
          kind: "unit",
          def: {
            label: "Line Tank",
            class: "armour",
            sections: [
              {
                id: "hull",
                facets: [
                  { id: "front", armor: 400 },
                  { id: "left", armor: 250 },
                  { id: "right", armor: 250 },
                  { id: "rear", armor: 150 },
                  { id: "top", armor: 100 },
                ],
                internals: 200,
              },
            ],
            components: [
              { id: "cannon", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
              { id: "coax", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.mg_coax" } },
            ],
            silhouettes: [{ band: "front", width_cm: 350, height_cm: 240 }],
          },
        },
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId, rerender } = render(ShipUnitStudio, {
      props: { documentJson: tankDoc, onChange },
    });

    await fireEvent.click(getByRole("button", { name: "Frontal Assault" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      entries: { "tacsim.unit.line_tank": { def: { sections: Array<{ facets: Array<{ id: string; armor: number }> }> } } };
    };
    const facets = updated.entries["tacsim.unit.line_tank"].def.sections[0]!.facets;
    expect(facets.reduce((s, f) => s + f.armor, 0)).toBe(1150);
    expect(facets.find((f) => f.id === "front")?.armor).toBe(519);
    expect(facets.find((f) => f.id === "left")?.armor).toBe(195);
    expect(facets.find((f) => f.id === "right")?.armor).toBe(195);

    await rerender({ documentJson: updated as unknown as JsonValue, onChange });
    await fireEvent.click(getByRole("button", { name: /Combat Duel & TTK/i }));
    const sweepBox = getByTestId("duel-range-sweep");
    expect(sweepBox.textContent).toContain("close brawler");
    expect(sweepBox.textContent).toContain("Favorable 2/5");
    expect(sweepBox.textContent).toContain("+18.3s");

    const benchBox = getByTestId("unit-benchmark-matrix");
    expect(benchBox.textContent).toContain("6-Hull Benchmark Matchup Matrix");
    expect(benchBox.textContent).toContain("Mk1 heavy tank");
    expect(benchBox.textContent).toContain("Mk1 biped");
    expect(benchBox.textContent).toContain("Dray-class bulk hauler");

    const cpBox = getByTestId("unit-counter-pick-matrix");
    expect(cpBox.textContent).toContain("Multi-Range Counter-Pick Matrix");
    await fireEvent.click(getByTestId("counter-pick-band-corvette"));
    expect(cpBox.textContent).toContain("Corvette-class customs patrol cutter @");
  });

  it("audits fleet class tier budget and normalizes an overtuned draft to the class median once the author accepts", async () => {
    const superTankDoc: JsonValue = {
      manifest: { id: "tacsim.pack.super_tank", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.super_tank": {
          kind: "unit",
          def: {
            label: "Super Tank",
            class: "armour",
            sections: [
              {
                id: "hull",
                internals: 400,
                facets: [
                  { id: "front", armor: 1200 },
                  { id: "left", armor: 600 },
                  { id: "right", armor: 600 },
                  { id: "rear", armor: 400 },
                ],
              },
            ],
            components: [
              { id: "main_gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
            ],
          },
        },
      },
    };
    const catalog = {
      ports: [],
      stations: [],
      npcs: [],
      lore_pools: [],
      goods: [],
      looks: [],
      models: [],
      interfaces: [],
      command_refs: [],
      space_clusters: [],
      outer_bodies: [],
      packs: [],
      units: [
        { pack_id: "p1", repo_path: "units/scout.json", unit_id: "tacsim.unit.scout_tank", label: "Scout Tank", class: "armour", is_ship: false, total_armor: 600, total_internals: 150, section_count: 1, weapon_count: 1, interior_room_count: 0, dry_mass_t: 25 },
        { pack_id: "p2", repo_path: "units/line.json", unit_id: "tacsim.unit.line_tank", label: "Line Tank", class: "armour", is_ship: false, total_armor: 1000, total_internals: 200, section_count: 1, weapon_count: 2, interior_room_count: 0, dry_mass_t: 45 },
        { pack_id: "p3", repo_path: "units/heavy.json", unit_id: "tacsim.unit.heavy_mk1", label: "Heavy Tank", class: "armour", is_ship: false, total_armor: 1400, total_internals: 300, section_count: 1, weapon_count: 2, interior_room_count: 0, dry_mass_t: 65 },
      ],
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId, rerender } = render(ShipUnitStudio, {
      props: { documentJson: superTankDoc, catalog: catalog as never, onChange },
    });

    await fireEvent.click(getByRole("button", { name: /Fleet Balance/i }));
    const tierBar = getByTestId("fleet-class-tier-budget");
    expect(tierBar.textContent).toContain("overtuned");
    expect(tierBar.textContent).toContain("+167%");

    await fireEvent.click(getByRole("button", { name: "Normalize to Class Median" }));
    // It shows the new figures first (Q-53-21).
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const normalizedDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: normalizedDoc, catalog: catalog as never, onChange });
    expect(getByTestId("fleet-class-tier-budget").textContent).toContain("within_band");
    expect(getByTestId("fleet-class-tier-budget").textContent).toContain("+0%");
  });

  it("renders ship mission delta-V envelope and auto-sizes propellant tank, provisions, and payload ceiling in one click", async () => {
    const shipDoc: JsonValue = {
      manifest: { id: "tacsim.pack.courier", version: 1 },
      entries: {
        "tacsim.unit.courier": {
          kind: "unit",
          def: {
            label: "Belt Courier",
            class: "hauler",
            sections: [{ id: "hull", facets: [{ id: "front", armor: 40 }], internals: 80 }],
            components: [],
            logistics: {
              dry_mass_t: 240,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 100000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 30000, "si.volume_l": 30000 } },
                provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 60, "si.volume_l": 150 } },
              },
              berths: 4,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 132000,
              drive: { class: "coast_hauler", law: { flip: { accel_mg: 500, exhaust_kms: 15000, landing_accel_mg: 50 } } },
            },
          },
        },
      },
    };
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByTestId, queryByTestId, rerender } = render(ShipUnitStudio, {
      props: { documentJson: shipDoc, onChange, onStatus },
    });

    await fireEvent.click(getByRole("button", { name: /Drive & Stowage/i }));
    const envBox = getByTestId("ship-mission-envelope");
    expect(envBox.textContent).toContain("advice score 46%");
    expect(envBox.textContent).toContain("1268.4 km/s");

    await fireEvent.click(getByTestId("ship-autosize-mission-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Auto-sized ship"));
    const resizedDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: resizedDoc, onChange, onStatus });
    expect(getByTestId("ship-mission-envelope").textContent).toContain("advice score 100%");
    expect(queryByTestId("ship-autosize-mission-btn")).toBeNull();
  });

  it("renders unified ship flight readiness scorecard and mends only the figures that the loader refuses", async () => {
    const brokenShip: JsonValue = {
      manifest: { id: "tacsim.pack.broken_hauler", version: 1 },
      entries: {
        "tacsim.unit.broken_hauler": {
          kind: "unit",
          def: {
            label: "Broken Hauler",
            class: "hauler",
            sections: [{ id: "hull", facets: [{ id: "front", armor: 40 }], internals: 80 }],
            components: [],
            logistics: {
              dry_mass_t: 0,
              berths: 0,
              occupant_allowance_kg: 1500,
              payload_ceiling_kg: 90000,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 120000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 5000 } },
                provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 10, "si.volume_l": 25 } },
              },
              drive: { class: "coast_hauler", law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 20 } } },
            },
          },
        },
      },
    };
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByTestId, queryByTestId, rerender } = render(ShipUnitStudio, {
      props: { documentJson: brokenShip, onChange, onStatus },
    });

    await fireEvent.click(getByRole("button", { name: /Drive & Stowage/i }));
    expect(getByTestId("ship-flight-readiness-bar").textContent).toContain("Flight advice score 14%");

    await fireEvent.click(getByTestId("ship-heal-flight-btn"));
    expect(getByTestId("heal-preview").textContent).toContain("dry_mass_t");
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const healedDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: healedDoc, onChange, onStatus });
    const logistics = (
      healedDoc as { entries: Record<string, { def: { logistics: Record<string, unknown> } }> }
    ).entries["tacsim.unit.broken_hauler"]!.def.logistics;
    expect(logistics).toMatchObject({ berths: 1, drive: { law: { flip: { landing_accel_mg: 20 } } } });
    expect(logistics.dry_mass_t).toBeGreaterThan(0);
    expect(queryByTestId("ship-heal-flight-btn")).toBeNull();
  });

  it("shows the unit gate as advice, mends what it can, and does not call the unit ready", async () => {
    const brokenTank: JsonValue = {
      manifest: { id: "tacsim.pack.broken_tank", version: 1, requires: [] },
      entries: {
        "tacsim.unit.broken_tank": {
          kind: "unit",
          def: {
            label: "Broken Line Tank",
            class: "armour",
            sections: [
              {
                id: "hull",
                internals: 200,
                facets: [
                  { id: "front", armor: 400 },
                  { id: "left", armor: 250 },
                  { id: "right", armor: 250 },
                  { id: "rear", armor: 150 },
                  { id: "top", armor: 100 },
                ],
                consequences: [],
              },
            ],
            components: [
              { id: "gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
              { id: "gun", section: "missing_turret", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
            ],
            silhouettes: [
              { band: "front", width_cm: 350, height_cm: 240, weights: [{ section: "hull", facet: "front", weight: 50 }] },
            ],
          },
        },
      },
    };
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByTestId, queryByTestId, rerender } = render(ShipUnitStudio, {
      props: { documentJson: brokenTank, onChange, onStatus },
    });

    const pill = getByTestId("unit-release-gate-pill");
    expect(pill.textContent).toContain("Unit advice (");
    await fireEvent.click(pill);
    const drawer = getByTestId("unit-release-gate-drawer");
    expect(drawer.textContent).toContain("errors found");
    expect(drawer.textContent).not.toMatch(/Ready for PR|Grade [A-F]/);

    await fireEvent.click(getByTestId("unit-heal-full-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Healed unit"));

    const healedDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: healedDoc, onChange, onStatus });
    expect(getByTestId("unit-release-gate-pill").textContent).toContain("1 err");
    expect(queryByTestId("unit-heal-full-btn")).toBeNull();
  });

  it("says that errors were found only when there are errors", async () => {
    const tank = JSON.parse(
      fs.readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/units/line_tank.json"), "utf8"),
    ) as { entries: Record<string, { def: Record<string, unknown> }> };
    // One aspect, no kill condition, and no sight, core or plant: legal, with a low score.
    const def = Object.values(tank.entries)[0]!.def;
    def.facets = [{ band: "front", sections: [{ section: "hull", weight: 60 }] }];
    def.silhouettes = (def.silhouettes as Array<{ band: string }>).filter((s) => s.band === "front");
    for (const sec of def.sections as Array<Record<string, unknown>>) sec.consequences = [];
    def.components = (def.components as Array<{ role: { weapon?: string } }>).filter((c) => c.role.weapon);
    const gate = analyzeUnitReleaseGate(tank as unknown as JsonValue);
    expect([gate.errorCount, gate.readyForRelease]).toEqual([0, false]);
    const { getByTestId } = render(ShipUnitStudio, { props: { documentJson: tank as unknown as JsonValue, onChange: vi.fn() } });
    await fireEvent.click(getByTestId("unit-release-gate-pill"));
    expect(getByTestId("unit-release-gate-drawer").textContent).toContain("no error found here");
  });

  it("renders matchup parity gate & 3-range envelope in Compare tab and auto-tunes the unit once the author accepts", async () => {
    const protoDoc: JsonValue = {
      manifest: { id: "tacsim.pack.proto_ui", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.proto_ui": {
          kind: "unit",
          def: {
            label: "Proto Tank UI",
            class: "armour",
            sensor_height_cm: 210,
            heat_max: 24,
            heat_dissipation_per_s: 1,
            sections: [
              {
                id: "hull",
                internals: 140,
                facets: [
                  { id: "front", armor: 220 },
                  { id: "left", armor: 150 },
                  { id: "right", armor: 150 },
                  { id: "rear", armor: 90 },
                ],
                consequences: [{ kind: "destroy_unit" }],
              },
            ],
            components: [
              { id: "main_gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
              { id: "coax", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
            ],
            silhouettes: [
              { band: "front", width_cm: 350, height_cm: 230 },
              { band: "left", width_cm: 700, height_cm: 230 },
              { band: "right", width_cm: 700, height_cm: 230 },
              { band: "rear", width_cm: 350, height_cm: 230 },
            ],
          },
        },
      },
    };
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByLabelText, getByTestId, queryByTestId, rerender } = render(ShipUnitStudio, {
      props: { documentJson: protoDoc, onChange, onStatus },
    });

    await fireEvent.click(getByRole("button", { name: "Side-by-Side Compare" }));
    await fireEvent.change(getByLabelText("Compare against unit"), { target: { value: "heavy_mk1" } });

    const parityCard = getByTestId("unit-matchup-parity");
    expect(parityCard.textContent).toContain("Close (500 m)");
    expect(parityCard.textContent).toContain("SEVERE_TTK_DEFICIT");

    await fireEvent.click(getByTestId("unit-matchup-autotune-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Auto-tuned unit"));

    const tunedDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: tunedDoc, onChange, onStatus });
    expect(getByTestId("unit-matchup-parity").textContent).toContain("Matchup advice score 100%");
    expect(queryByTestId("unit-matchup-autotune-btn")).toBeNull();
  });

  it("displays live 6-role Fleet Roster Coverage Advisor and missing wizard archetype presets on Fleet Balance tab (PR 241)", async () => {
    const catalog = {
      ports: [],
      stations: [],
      npcs: [],
      lore_pools: [],
      goods: [],
      looks: [],
      models: [],
      interfaces: [],
      command_refs: [],
      space_clusters: [],
      outer_bodies: [],
      packs: [],
      units: [
        {
          pack_id: "p1",
          repo_path: "units/dray.json",
          unit_id: "tacsim.unit.dray",
          label: "Dray Hauler",
          class: "hauler",
          is_ship: true,
          total_armor: 160,
          total_internals: 480,
          section_count: 3,
          weapon_count: 1,
          interior_room_count: 5,
          dry_mass_t: 240,
        },
      ],
    };
    const { getByRole, getByTestId } = render(ShipUnitStudio, {
      props: {
        documentJson: {
          manifest: { id: "tacsim.pack.line_tank", version: 1 },
          entries: {
            "tacsim.unit.line_tank": {
              kind: "unit",
              def: {
                label: "Line Tank",
                class: "armour",
                sections: [{ id: "hull", internals: 200, facets: [{ id: "front", armor: 400 }] }],
                components: [{ id: "gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } }],
              },
            },
          },
        },
        catalog: catalog as never,
        onChange: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Fleet Balance/i }));
    const covBar = getByTestId("fleet-roster-coverage");
    expect(covBar.textContent).toContain("2/6 roles (33%)");
    expect(covBar.textContent).toContain("Gap Presets:");
    expect(covBar.textContent).toContain("corvette");
    expect(covBar.textContent).toContain("assault_biped");
  });

  it("renders Multi-Leg Convoy Voyage Planner and switches routes on Drive & Stowage tab (PR 259)", async () => {
    const shipDoc: JsonValue = {
      manifest: { id: "tacsim.pack.convoy_dray", version: 1 },
      entries: {
        "tacsim.unit.convoy_dray": {
          kind: "unit",
          def: {
            label: "Convoy Dray",
            class: "hauler",
            sections: [{ id: "hull", facets: [{ id: "front", armor: 40 }], internals: 80 }],
            components: [],
            logistics: {
              dry_mass_t: 240,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 100000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 150000, "si.volume_l": 150000 } },
                provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 600, "si.volume_l": 1500 } },
              },
              berths: 4,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 260000,
              drive: { class: "coast_hauler", law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } } },
            },
          },
        },
      },
    };
    const { getByRole, getByLabelText, getByTestId } = render(ShipUnitStudio, {
      props: { documentJson: shipDoc, onChange: vi.fn(), onStatus: vi.fn() },
    });

    await fireEvent.click(getByRole("button", { name: /Drive & Stowage/i }));
    const planner = getByTestId("ship-multileg-planner");
    expect(planner.textContent).toContain("Inner Belt Milk Run (3 legs)");
    expect(planner.textContent).toContain("advice score 100%");

    await fireEvent.change(getByLabelText("Convoy voyage route"), {
      target: { value: "mars_corridor_express" },
    });
    expect(planner.textContent).toContain("Mars Corridor Express (4 legs)");
    expect(planner.textContent).toContain("ORBITAL_ONLY_DESTINATION");
  });

  it("renders Multi-Pack Fleet Matrix bar across active ship + staged ground unit and copies Markdown report (PR 269)", async () => {
    const shipDoc: JsonValue = {
      manifest: { id: "tacsim.pack.dray_test", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.dray_test": {
          kind: "unit",
          def: {
            label: "Dray Test Hauler",
            class: "hauler",
            sections: [{ id: "hull", facets: [{ id: "front", armor: 40 }], internals: 80 }],
            components: [],
            logistics: {
              dry_mass_t: 240,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 100000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 150000, "si.volume_l": 150000 } },
                provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 600, "si.volume_l": 1500 } },
              },
              berths: 4,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 260000,
              drive: { class: "coast_hauler", law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } } },
            },
          },
        },
      },
    };
    const tankDoc: JsonValue = {
      manifest: { id: "tacsim.pack.tank_test", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.tank_test": {
          kind: "unit",
          def: {
            label: "Line Tank Test",
            class: "armour",
            sections: [{ id: "hull", facets: [{ id: "front", armor: 300 }], internals: 150 }],
            components: [],
          },
        },
      },
    };

    const stagedFiles = [
      {
        id: "tacsim.pack.tank_test",
        repoPath: "units/tank_test.json",
        baselineDoc: tankDoc,
        currentDoc: tankDoc,
        checked: true,
        digest: "t1",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(ShipUnitStudio, {
      props: { documentJson: shipDoc, stagedFiles, onChange: vi.fn(), onStatus: vi.fn() },
    });

    const bar = getByTestId("catalog-unit-fleet-matrix-bar");
    expect(bar.textContent).toContain("Multi-Pack Fleet Matrix:");
    expect(bar.textContent).toContain("1 ship / 1 ground");
    expect(bar.textContent).toContain("Classes 2/6");

    await fireEvent.click(getByTestId("copy-unit-fleet-matrix-md-btn"));
    expect(getByTestId("unit-fleet-matrix-copy-note").textContent).toMatch(/Fleet Matrix \(\.md\)/);
  });

  it("hides the ground loadouts on a ship and offers them on a tank", async () => {
    const onChange = vi.fn();
    const shipped = (name: string) =>
      JSON.parse(
        fs.readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/units", name), "utf8"),
      ) as JsonValue;
    const { getByRole, getByTestId, queryByTestId, rerender } = render(ShipUnitStudio, {
      props: { documentJson: shipped("halcyon.json"), onChange },
    });
    await fireEvent.click(getByRole("button", { name: /Hardpoints/i }));
    expect(queryByTestId("unit-loadout-preset-bar")).toBeNull();
    await rerender({ documentJson: shipped("line_tank.json"), onChange });
    expect(getByTestId("unit-loadout-preset-bar")).toBeTruthy();
  });

  it("asks once for an opponent it cannot read, and shows why", async () => {
    // Offline, the request is answered at once. A repeat would never end, so the sixth is not answered.
    const request = vi.fn(() =>
      request.mock.calls.length > 5
        ? new Promise(() => {})
        : Promise.resolve({ status: "error", code: "offline", message: "Not connected." }),
    );
    const catalog = {
      units: ["a", "b"].map((id) => ({
        pack_id: `tacsim.pack.${id}`,
        repo_path: `units/${id}.json`,
        unit_id: `tacsim.unit.${id}`,
        label: id.toUpperCase(),
        class: "armour",
        is_ship: false,
        total_armor: 500,
        total_internals: 200,
        section_count: 3,
        weapon_count: 1,
        interior_room_count: 0,
        dry_mass_t: 40,
      })),
    } as unknown as CatalogData;
    const { getByRole, getByLabelText, findByTestId } = render(ShipUnitStudio, {
      props: {
        documentJson: makeCorvetteDoc(),
        catalog,
        rpc: { request } as unknown as ContentStudioRpc,
        onChange: vi.fn(),
      },
    });
    await fireEvent.click(getByRole("button", { name: /Combat Duel/i }));
    const pick = async (id: string) =>
      fireEvent.change(getByLabelText("Target Archetype"), {
        target: { value: `${CATALOG_DUEL_TARGET_PREFIX}tacsim.unit.${id}` },
      });
    await pick("a");
    expect((await findByTestId("opponent-load-error")).textContent).toContain("Not connected.");
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(request).toHaveBeenCalledTimes(1);
    await pick("b");
    await pick("a");
    await waitFor(() => expect(request).toHaveBeenCalledTimes(3));
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(request).toHaveBeenCalledTimes(3);
  });
});
