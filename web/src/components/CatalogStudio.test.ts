// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import { emptyCatalog } from "$lib/content/store";

describe("CatalogStudio.svelte", () => {
  it("renders weapon dispersion cone SVG and adds a range band", async () => {
    const onChange = vi.fn();
    const weaponDoc = {
      manifest: { id: "tacsim.pack.cannon_105" },
      entries: {
        "tacsim.weapon.cannon_105": {
          kind: "weapon",
          def: {
            label: "105 mm cannon",
            delivery: "direct",
            cycle_ms: 15000,
            burst_rounds: 1,
            muzzle_speed_cms: 100000,
            heat_per_shot: 0,
            bands: [
              { max_range_cm: 150000, dispersion_mrad: 3 },
              { max_range_cm: 300000, dispersion_mrad: 6 },
            ],
          },
        },
      },
    };

    render(CatalogStudio, { documentJson: weaponDoc, onChange });
    expect(screen.getByLabelText("Weapon 1-sigma dispersion cone chart")).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Add Band" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      entries?: Record<string, { def?: { bands?: unknown[] } }>;
    };
    expect(updated.entries?.["tacsim.weapon.cannon_105"]?.def?.bands).toHaveLength(3);
  });

  it("renders industry recipe BOM margin calculator using catalog goods", async () => {
    const onChange = vi.fn();
    const catalog = emptyCatalog();
    catalog.goods = [
      {
        id: "structural_alloys",
        label: "Structural alloys",
        family: "metals",
        class: "commodity",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
        reference_major: 200,
      },
      {
        id: "industrial_parts",
        label: "Industrial parts",
        family: "manufactured",
        class: "commodity",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 1800 },
        reference_major: 450,
      },
    ];
    const recipeDoc = {
      manifest: { id: "tacsim.pack.recipes" },
      entries: {
        fittings: {
          kind: "recipe",
          def: {
            label: "Fittings batch",
            inputs: [{ commodity: "structural_alloys", units: 4 }],
            outputs: [{ commodity: "industrial_parts", units: 3 }],
            work_units: 5,
            output_lots: "pooled",
          },
        },
      },
    };

    render(CatalogStudio, { documentJson: recipeDoc, catalog, onChange });
    expect(screen.getByText(/Bill of Materials Economics/i)).toBeTruthy();
    expect(screen.getByText(/\+550 cr/i)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Add Input" }));
    expect(onChange).toHaveBeenCalledTimes(1);
  });

  it("renders workshop tariff schedule with bay ceiling status", () => {
    const onChange = vi.fn();
    const tariffDoc = {
      version: 1,
      tariff: {
        cost_per_structural_point_repair: 100,
        duration_ic_per_structural_point_repair: 36,
        base_cost_reconstruct_section: 80000,
        base_duration_ic_reconstruct_section: 28800,
        cost_repair_component: 20000,
        duration_ic_repair_component: 7200,
        labor_cost_replace_component: 40000,
        duration_ic_replace_component: 14400,
        cost_per_ammo_round: 25,
        duration_ic_rearm_component: 1800,
        min_multiplier_permille: 500,
        max_multiplier_permille: 2000,
      },
    };
    render(CatalogStudio, { documentJson: tariffDoc, onChange });
    expect(screen.getByText("Within 1,000 cr Bay Ceiling")).toBeTruthy();
  });
});
