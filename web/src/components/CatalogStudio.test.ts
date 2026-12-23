// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";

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

  it("duplicates and removes rules-pack entries, goods rows, and cab templates with unique IDs and single-item guards", async () => {
    const onChange = vi.fn();
    const multiRulesDoc: JsonValue = {
      manifest: { id: "tacsim.pack.space_fits" },
      entries: {
        "tacsim.space_fit.corvette": {
          kind: "space_fit",
          def: {
            label: "Corvette Fit",
            unit: "tacsim.unit.corvette",
            decoys: 4,
            mounts: [
              { id: "mount_1", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
              { id: "mount_3", mount: "tacsim.space_mount.turret_laser" },
            ],
          },
        },
        "tacsim.space_fit.corvette_copy": {
          kind: "space_fit",
          def: {
            label: "Existing Copy",
            unit: "tacsim.unit.corvette",
            decoys: 2,
            mounts: [],
          },
        },
      },
    };

    const { rerender } = render(CatalogStudio, { documentJson: multiRulesDoc, onChange });

    // Adding a mount uses collision-free nextUniqueMountId ("mount_2", not "mount_3")
    await fireEvent.click(screen.getByRole("button", { name: "Add Mount" }));
    const withMount = onChange.mock.calls[0]![0] as {
      entries: Record<string, { def: { mounts: Array<{ id: string }> } }>;
    };
    expect(withMount.entries["tacsim.space_fit.corvette"]!.def.mounts.map((m) => m.id)).toEqual([
      "mount_1",
      "mount_3",
      "mount_2",
    ]);

    // Duplicating a rules-pack entry skips existing "_copy" -> "_copy_2"
    await fireEvent.click(screen.getByRole("button", { name: "Duplicate Entry" }));
    const withDupEntry = onChange.mock.calls[1]![0] as {
      entries: Record<string, { def: { label: string } }>;
    };
    expect(Object.keys(withDupEntry.entries)).toContain("tacsim.space_fit.corvette_copy_2");
    expect(withDupEntry.entries["tacsim.space_fit.corvette_copy_2"]!.def.label).toBe("Corvette Fit (Copy)");

    // Rerender with the duplicated doc and remove the active duplicated entry
    await rerender({ documentJson: withDupEntry as unknown as JsonValue, onChange });
    await fireEvent.click(screen.getByRole("button", { name: "Remove Entry" }));
    const afterRemoveEntry = onChange.mock.calls[2]![0] as {
      entries: Record<string, unknown>;
    };
    expect(Object.keys(afterRemoveEntry.entries)).not.toContain("tacsim.space_fit.corvette_copy_2");
    expect(Object.keys(afterRemoveEntry.entries)).toHaveLength(2);

    // Goods table duplicate & single-good removal guard
    const singleGoodDoc = {
      goods: [
        {
          id: "iron_ore",
          label: "Iron ore",
          family: "metals",
          class: "commodity",
          ledger_unit: "t",
          quote_unit: "t",
          stowage: "stow.ore",
          measures: { "si.mass_kg": 1000, "si.volume_l": 450 },
          reference_major: 95,
        },
      ],
      measures: ["si.mass_kg", "si.volume_l"],
    };
    await rerender({ documentJson: singleGoodDoc, onChange });
    const removeGoodBtn = screen.getByRole("button", { name: "Remove Good" }) as HTMLButtonElement;
    expect(removeGoodBtn.disabled).toBe(true);

    await fireEvent.click(screen.getByRole("button", { name: "Duplicate Good" }));
    const withDupGood = onChange.mock.calls[3]![0] as {
      goods: Array<{ id: string; label: string }>;
    };
    expect(withDupGood.goods.map((g) => g.id)).toEqual(["iron_ore", "iron_ore_copy"]);
    expect(withDupGood.goods[1]!.label).toBe("Iron ore (Copy)");

    await rerender({ documentJson: withDupGood as unknown as JsonValue, onChange });
    await fireEvent.click(screen.getByRole("button", { name: "Remove Good" }));
    const afterRemoveGood = onChange.mock.calls[4]![0] as {
      goods: Array<{ id: string }>;
    };
    expect(afterRemoveGood.goods.map((g) => g.id)).toEqual(["iron_ore"]);

    // Cab templates duplicate clears applies[] to avoid conflicts & allows safe removal
    const cabDoc = {
      version: 1,
      templates: {
        armour_cab: {
          applies: ["tacsim.unit.line_tank"],
          logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
        },
      },
    };
    await rerender({ documentJson: cabDoc, onChange });
    expect((screen.getByRole("button", { name: "Remove Template" }) as HTMLButtonElement).disabled).toBe(true);

    await fireEvent.click(screen.getByRole("button", { name: "Duplicate Template" }));
    const withDupCab = onChange.mock.calls[5]![0] as {
      templates: Record<string, { applies: string[]; logistics: { berths: number } }>;
    };
    expect(withDupCab.templates["armour_cab_copy"]).toBeTruthy();
    expect(withDupCab.templates["armour_cab_copy"]!.applies).toEqual([]);
    expect(withDupCab.templates["armour_cab_copy"]!.logistics.berths).toBe(1);

    await rerender({ documentJson: withDupCab as unknown as JsonValue, onChange });
    await fireEvent.click(screen.getByRole("button", { name: "Remove Template" }));
    const afterRemoveCab = onChange.mock.calls[6]![0] as {
      templates: Record<string, unknown>;
    };
    expect(Object.keys(afterRemoveCab.templates)).toEqual(["armour_cab"]);
  });

  it("applies weapon role presets and renders hit-probability comparison overlay chart", async () => {
    const weaponPack: JsonValue = {
      manifest: { id: "tacsim.weapon.proto", kind: "rules", version: 1, requires: [], digest: "0".repeat(64) },
      entries: {
        "tacsim.weapon.proto": {
          kind: "weapon",
          def: {
            label: "Proto Cannon",
            ammunition: "tacsim.ammo.slug",
            delivery: "direct",
            cycle_ms: 10000,
            burst_rounds: 1,
            muzzle_speed_cms: 120000,
            heat_per_shot: 12,
            bands: [{ max_range_cm: 120000, dispersion_mrad: 4 }],
          },
        },
      },
    };
    const onChange = vi.fn();
    render(CatalogStudio, { documentJson: weaponPack, onChange });

    expect(screen.getByTestId("weapon-preset-bar")).toBeTruthy();
    expect(screen.getByTestId("weapon-compare-panel")).toBeTruthy();
    expect(screen.getByRole("img", { name: "Weapon hit probability comparison chart" })).toBeTruthy();

    await fireEvent.change(screen.getByLabelText("Weapon role preset"), {
      target: { value: "beam_laser" },
    });
    await fireEvent.click(screen.getByRole("button", { name: "Apply Weapon Preset" }));
    const updated = onChange.mock.calls[0]![0] as {
      entries: Record<string, { def: { delivery: string; muzzle_speed_cms: number; heat_per_shot: number; label: string } }>;
    };
    expect(updated.entries["tacsim.weapon.proto"]!.def.delivery).toBe("beam");
    expect(updated.entries["tacsim.weapon.proto"]!.def.muzzle_speed_cms).toBe(0);
    expect(updated.entries["tacsim.weapon.proto"]!.def.heat_per_shot).toBe(22);
    expect(updated.entries["tacsim.weapon.proto"]!.def.label).toBe("Proto Cannon");

    await fireEvent.change(screen.getByLabelText("Compare weapon against"), {
      target: { value: "tacsim.weapon.laser_mk1" },
    });
    await fireEvent.change(screen.getByLabelText("Comparison target width"), {
      target: { value: "18" },
    });
    expect(screen.getByTestId("weapon-compare-metrics").textContent).toContain("2400m");
  });

  it("stamps industry recipe presets, detects supply-chain bottlenecks, and balances pack work units", async () => {
    const onChange = vi.fn();
    const catalog = emptyCatalog();
    catalog.goods = [
      { id: "metal_ore", label: "Metal ore", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 70 },
      { id: "metals", label: "Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
      { id: "carbon_ore", label: "Carbon ore", family: "carbon_feedstock", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 50 },
      { id: "structural_alloys", label: "Structural alloys", family: "structural_alloys", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
    ];
    const bnDoc: JsonValue = {
      manifest: { id: "tacsim.pack.recipes", version: 1, kind: "rules_definition" },
      entries: {
        ore_milling: {
          kind: "recipe",
          def: {
            label: "Slow Milling",
            requires: ["tacsim.works"],
            work_units: 10,
            output_lots: "pooled",
            inputs: [{ commodity: "metal_ore", units: 10 }],
            outputs: [{ commodity: "metals", units: 4 }],
          },
        },
        alloy_smelting: {
          kind: "recipe",
          def: {
            label: "Fast Smelting",
            requires: ["tacsim.works"],
            work_units: 1,
            output_lots: "pooled",
            inputs: [
              { commodity: "metals", units: 5 },
              { commodity: "carbon_ore", units: 2 },
            ],
            outputs: [{ commodity: "structural_alloys", units: 4 }],
          },
        },
      },
    };
    render(CatalogStudio, { documentJson: bnDoc, catalog, onChange });
    expect(screen.getByLabelText("Supply-chain intermediate bottlenecks")).toBeTruthy();
    expect(screen.getByText(/Chain Flow 80%/i)).toBeTruthy();
    expect(screen.getByText(/8% bottleneck/i)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "+ Cannon Assembly" }));
    expect(onChange).toHaveBeenCalledTimes(1);
  });

  it("applies workshop tariff presets, renders fleet refit lance estimate, and auto-assigns uncovered cab units", async () => {
    const onTariffChange = vi.fn();
    const tariffDoc: JsonValue = {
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
    const r1 = render(CatalogStudio, { documentJson: tariffDoc, onChange: onTariffChange });
    expect(screen.getByTestId("fleet-refit-bill-summary").textContent).toContain("7,488 cr total");
    await fireEvent.click(screen.getByRole("button", { name: "Co-op 75 cr/h" }));
    expect(onTariffChange).toHaveBeenCalledTimes(1);
    r1.unmount();

    const onCabChange = vi.fn();
    const catalog = emptyCatalog();
    catalog.units = [
      { unit_id: "tacsim.unit.line_tank", label: "Line tank", is_ship: false },
      { unit_id: "tacsim.unit.heavy_mk1", label: "Heavy tank", is_ship: false },
      { unit_id: "tacsim.unit.biped_mk2", label: "Biped Mk2", is_ship: false },
    ] as unknown as typeof catalog.units;
    const cabDoc: JsonValue = {
      version: 1,
      templates: {
        armour_cab: { applies: ["tacsim.unit.line_tank"], logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 } },
        walker_cab: { applies: [], logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 } },
      },
    };
    render(CatalogStudio, { documentJson: cabDoc, catalog, onChange: onCabChange });
    await fireEvent.click(screen.getByRole("button", { name: "Assign 2 Uncovered Unit(s)" }));
    // It shows its changes first (Q-53-21).
    expect(onCabChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onCabChange).toHaveBeenCalledTimes(1);
    const updatedCab = onCabChange.mock.calls[0]?.[0] as {
      templates: { armour_cab: { applies: string[] }; walker_cab: { applies: string[] } };
    };
    expect(updatedCab.templates.armour_cab.applies).toContain("tacsim.unit.heavy_mk1");
    expect(updatedCab.templates.walker_cab.applies).toContain("tacsim.unit.biped_mk2");
  });

  it("applies sensor/EW presets and updates terrain jamming envelope when toggling filter", async () => {
    const onChange = vi.fn();
    const sensorDoc: JsonValue = {
      manifest: { id: "tacsim.pack.visual_mk1", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.sensor.visual_mk1": {
          kind: "sensor",
          def: {
            label: "Mk1 visual sight",
            max_range_cells: 60,
            max_attenuation: 40,
            classify_after_ms: 3000,
            share_range_cells: 30,
            signature: [
              { class: "ground", moving_permille: 1000, stopped_permille: 900 },
              { class: "woods_light", moving_permille: 900, stopped_permille: 650 },
            ],
          },
        },
      },
    };
    render(CatalogStudio, { documentJson: sensorDoc, onChange });
    expect(screen.getByTestId("sensor-envelope-summary").textContent).toContain("Budget 15");
    await fireEvent.click(screen.getByRole("button", { name: "Filter: Off" }));
    expect(screen.getByTestId("sensor-envelope-summary").textContent).toContain("Budget 40");
    expect(screen.getByTestId("sensor-envelope-summary").textContent).toContain("5/6 cover");

    await fireEvent.click(screen.getByRole("button", { name: "Mk1 Thermal" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as {
      entries: { "tacsim.sensor.visual_mk1": { def: { max_range_cells: number; max_attenuation: number } } };
    };
    expect(updated.entries["tacsim.sensor.visual_mk1"].def.max_range_cells).toBe(45);
    expect(updated.entries["tacsim.sensor.visual_mk1"].def.max_attenuation).toBe(30);
  });

  it("applies space mount/fit presets and simulates decoy-assisted torpedo salvo interception", async () => {
    const onMountChange = vi.fn();
    const mountDoc: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.space_mount.custom": {
          kind: "space_mount",
          def: {
            label: "Custom tubes",
            family: { tubes: { salvo: 2, reload_ms: 8000, accel_mps2: 250, dv_mps: 12000, warhead_damage: 180 } },
          },
        },
      },
    };
    const r1 = render(CatalogStudio, { documentJson: mountDoc, onChange: onMountChange });
    await fireEvent.click(screen.getByRole("button", { name: "Spinal Gun" }));
    expect(onMountChange).toHaveBeenCalledTimes(1);
    r1.unmount();

    const onFitChange = vi.fn();
    const fitDoc: JsonValue = {
      manifest: { id: "tacsim.pack.space_fits", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.space_fit.dray": {
          kind: "space_fit",
          def: {
            label: "Dray bulk hauler",
            unit: "tacsim.unit.dray",
            decoys: 4,
            rcs: { trans_dv_mmps_per_frame: 30, attitude_rate_mdeg_s_per_frame: 180, roll_rate_mdeg_s_per_frame: 240, damp_trans_mmps_per_frame: 15, damp_attitude_mdeg_s_per_frame: 90, damp_roll_mdeg_s_per_frame: 120 },
            mounts: [
              { id: "pdc_dorsal", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
              { id: "pdc_ventral", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
            ],
          },
        },
      },
    };
    render(CatalogStudio, { documentJson: fitDoc, onChange: onFitChange });
    expect(screen.getByTestId("salvo-intercept-summary").textContent).toContain("1 leaker(s) (180 dmg)");
    await fireEvent.click(screen.getByRole("button", { name: "Decoy: Off" }));
    expect(screen.getByTestId("salvo-intercept-summary").textContent).toContain("100% stopped");
    expect(screen.getByTestId("salvo-intercept-summary").textContent).toContain("0 leaker(s)");

    await fireEvent.click(screen.getByRole("button", { name: "Halcyon Cruiser" }));
    expect(onFitChange).toHaveBeenCalledTimes(1);
  });

  it("applies mining tool presets, simulates Doc 20 shift ore yield, and stamps resource rows", async () => {
    const onToolChange = vi.fn();
    const drillDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.drill_core_mk1",
      label: "Mk1 core drill",
      role: {
        drill: { cycle_s: 1800, rock_factor: 2, energy_cu: 2000, yield_t: { lean: 1, fair: 2, rich: 3 } },
      },
    };
    const r1 = render(CatalogStudio, { documentJson: drillDoc, onChange: onToolChange });
    expect(screen.getByTestId("mining-shift-summary").textContent).toContain("12 t / 8h (1.5 t/hr)");
    await fireEvent.click(screen.getByRole("button", { name: "rich" }));
    expect(screen.getByTestId("mining-shift-summary").textContent).toContain("24 t / 8h");
    await fireEvent.click(screen.getByRole("button", { name: "Fast Regolith Auger" }));
    expect(onToolChange).toHaveBeenCalledTimes(1);
    const updatedTool = onToolChange.mock.calls[0]?.[0] as { role: { drill: { cycle_s: number } } };
    expect(updatedTool.role.drill.cycle_s).toBe(1200);
    r1.unmount();

    const onResChange = vi.fn();
    const resDoc: JsonValue = {
      version: 1,
      resources: [{ id: "tacsim.metals", family: "metals", code: "MET", label: "Metals", scale: 0 }],
    };
    render(CatalogStudio, { documentJson: resDoc, onChange: onResChange });
    await fireEvent.click(screen.getByRole("button", { name: "+ Raw Ore" }));
    expect(onResChange).toHaveBeenCalledTimes(1);
    const updatedRes = onResChange.mock.calls[0]?.[0] as { resources: Array<{ id: string; code: string }> };
    expect(updatedRes.resources).toHaveLength(2);
    expect(updatedRes.resources[1]?.code).toBe("ORE");
  });

  it("plans optimal dense+bulky mixed hold cargo across Dray/Dray-P and stamps good archetypes", async () => {
    const onChange = vi.fn();
    const goodsDoc: JsonValue = {
      version: 10,
      measures: [
        { id: "si.mass_kg", unit: "kg", word: "mass" },
        { id: "si.volume_l", unit: "L", word: "packed volume" },
      ],
      goods: [
        { id: "structural_alloys", label: "Structural alloys", family: "structural_alloys", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 300 }, reference_major: 400 },
        { id: "instrument_boards", label: "Instrument boards", family: "electronics", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 2550 }, reference_major: 900 },
        { id: "cobalt_ore", label: "Cobalt ore", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 600 }, reference_major: 80 },
      ],
    };
    render(CatalogStudio, { documentJson: goodsDoc, onChange });
    expect(screen.getByTestId("goods-hold-plan-summary").textContent).toContain("60× structural_alloys + 40× instrument_boards");
    expect(screen.getByTestId("goods-hold-plan-summary").textContent).toContain("60,000 cr (+41.8% lift");

    await fireEvent.click(screen.getByRole("button", { name: "Dray-P 86t" }));
    expect(screen.getByTestId("goods-hold-plan-summary").textContent).toContain("52× structural_alloys + 34× instrument_boards");
    expect(screen.getByTestId("goods-hold-plan-summary").textContent).toContain("51,400 cr (+42.8% lift");

    await fireEvent.click(screen.getByRole("button", { name: "+ Munitions" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as { goods: Array<{ id: string }> };
    expect(updated.goods.some((g) => g.id === "ammo_crate")).toBe(true);
  });

  it("applies governed hardware/recipe presets and simulates monthly fab output and profit", async () => {
    const onChange = vi.fn();
    const hwDoc: JsonValue = {
      manifest: { id: "tacsim.pack.hardware", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.hardware.catalogue": {
          kind: "hardware_catalogue",
          def: {
            scale: 2,
            tank: "tacsim.unit.line_tank",
            tank_minor: 10000000,
            core_minor: [300000, 800000, 2500000],
            monthly_dies: [64, 16, 4],
            integration_permille: 100,
            fitting_minor: 10000,
            ungovern_minor: 10000,
            die_chain: [
              [{ good: "instrument_boards", units: 1 }, { good: "strategic_ore", units: 1 }],
              [{ good: "instrument_boards", units: 2 }, { good: "strategic_ore", units: 1 }],
              [{ good: "instrument_boards", units: 4 }, { good: "strategic_ore", units: 2 }],
            ],
          },
        },
        "tacsim.hardware.recipe": {
          kind: "hardware_recipe",
          def: { label: "Refit", process: "refit", work_units: [1, 2, 4] },
        },
      },
    };
    const cat = {
      ...emptyCatalog(),
      goods: [
        { id: "instrument_boards", label: "Instrument boards", family: "electronics", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 900 },
        { id: "strategic_ore", label: "Strategic ore", family: "strategic_elements", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 600 },
      ],
    };
    render(CatalogStudio, { documentJson: hwDoc, catalog: cat, onChange });
    expect(screen.getByTestId("governed-fab-summary").textContent).toContain("84 dies (21 lances)");
    expect(screen.getByTestId("governed-fab-summary").textContent).toContain("63.4% margin");

    await fireEvent.click(screen.getByRole("button", { name: "50%" }));
    expect(screen.getByTestId("governed-fab-summary").textContent).toContain("42 dies (10 lances)");

    await fireEvent.click(screen.getByRole("button", { name: "Wartime Surge" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updatedHw = onChange.mock.calls[0]?.[0] as {
      entries: { "tacsim.hardware.catalogue": { def: { monthly_dies: number[]; integration_permille: number } } };
    };
    expect(updatedHw.entries["tacsim.hardware.catalogue"].def.monthly_dies).toEqual([128, 32, 8]);
    expect(updatedHw.entries["tacsim.hardware.catalogue"].def.integration_permille).toBe(75);

    await fireEvent.click(screen.getByText(/tacsim\.hardware\.recipe/i));
    await fireEvent.click(screen.getByRole("button", { name: "Integrate" }));
    expect(onChange).toHaveBeenCalledTimes(2);
    const updatedRec = onChange.mock.calls[1]?.[0] as {
      entries: { "tacsim.hardware.recipe": { def: { process: string; work_units: number[] } } };
    };
    expect(updatedRec.entries["tacsim.hardware.recipe"].def.process).toBe("integrate");
    expect(updatedRec.entries["tacsim.hardware.recipe"].def.work_units).toEqual([24, 48, 96]);
  });

  it("shows the industry advice bar and offers no heal", async () => {
    const onChange = vi.fn();
    const indDoc: JsonValue = {
      manifest: { id: "tacsim.industry.test", version: 2, kind: "rules_definition" },
      entries: {
        broken_fittings: {
          kind: "recipe",
          def: {
            label: "Broken Fittings",
            output_lots: "invalid",
            requires: [],
            work_units: 1,
            inputs: [
              { commodity: "structural_alloys", units: 5 },
              { commodity: "carbon_ore", units: 1 },
            ],
            outputs: [{ commodity: "industrial_parts", units: 5 }],
          },
        },
      },
    };
    const cat = {
      ...emptyCatalog(),
      goods: [
        { id: "carbon_ore", label: "Carbon Ore", family: "ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 50 },
        { id: "structural_alloys", label: "Structural Alloys", family: "metals", class: "refined", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
        { id: "industrial_parts", label: "Industrial Parts", family: "manufactured", class: "finished", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
      ],
    };

    render(CatalogStudio, { documentJson: indDoc, catalog: cat, onChange });
    const bar = screen.getByTestId("industry-readiness-bar");
    expect(bar.textContent).toContain("Industry advice score:");
    expect(bar.textContent).toContain("1 recipes");

    expect(screen.queryByTestId("industry-heal-full-btn")).toBeNull();
    expect(onChange).not.toHaveBeenCalled();
  });

  it("B-384: the inspector keeps its entry when a new label no longer matches the filter", async () => {
    const labels = (doc: unknown) =>
      Object.fromEntries(
        Object.entries((doc as { entries: Record<string, { def: { label: string } }> }).entries).map(([id, e]) => [id, e.def.label]),
      );
    const gun = (label: string) => ({ kind: "weapon", def: { label, delivery: "direct", bands: [] } });
    const type = async (doc: unknown, pick: string | null): Promise<unknown[]> => {
      const seen: unknown[] = [];
      let view: { rerender: (props: object) => Promise<void> } | null = null;
      const onChange = (next: unknown) => {
        seen.push(next);
        void view!.rerender({ documentJson: next, onChange });
      };
      const shown = render(CatalogStudio, { documentJson: doc as JsonValue, onChange });
      view = shown;
      await fireEvent.input(screen.getByPlaceholderText(/^Filter/), { target: { value: "tank" } });
      if (pick) await fireEvent.click(screen.getAllByRole("button", { name: new RegExp(pick) })[0]!);
      for (const text of ["Ta", "T"]) await fireEvent.input(screen.getAllByLabelText("Label")[0]!, { target: { value: text } });
      shown.unmount();
      return seen;
    };
    const rules = { manifest: { id: "p" }, entries: { a: gun("Tank gun A"), b: gun("Tank gun B"), c: gun("Tank gun C") } };
    // The entry that was chosen, and the first match when none was.
    expect(labels((await type(rules, "Tank gun B")).at(-1))).toEqual({ a: "Tank gun A", b: "T", c: "Tank gun C" });
    expect(labels((await type(rules, null)).at(-1))).toEqual({ a: "T", b: "Tank gun B", c: "Tank gun C" });

    const good = (id: string, label: string) => ({ id, label, stowage: "stow.bulk", reference_major: 1, quote_unit: "t", ledger_unit: "t" });
    const goods = { measures: [], goods: [good("a", "Tank A"), good("b", "Tank B"), good("c", "Tank C")] };
    for (const [pick, want] of [["Tank B", ["Tank A", "T", "Tank C"]], [null, ["T", "Tank B", "Tank C"]]] as const) {
      const last = (await type(goods, pick)).at(-1) as typeof goods;
      expect(last.goods.map((g) => g.label)).toEqual(want);
    }
  });
});

describe("CatalogStudio ammunition form (B-460)", () => {
  it("offers one penetration class control, which shows the ball class of a shipped round", () => {
    const doc = JSON.parse(
      readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/ammunition/ball_762.json"), "utf8"),
    ) as JsonValue;
    const { getAllByLabelText } = render(CatalogStudio, {
      documentJson: doc,
      catalog: emptyCatalog(),
      onChange: vi.fn(),
    });
    const controls = getAllByLabelText(/^Penetration Class/) as HTMLSelectElement[];
    expect(controls).toHaveLength(1);
    expect(controls[0]!.value).toBe("ball");
  });
});
