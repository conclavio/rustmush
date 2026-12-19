import { describe, expect, it } from "vitest";
import {
  addRecipeLine,
  addSpaceFitMount,
  addWeaponBand,
  computeCircularHitProbPct,
  computeDispersionConeGeometry,
  computeHoldStowage,
  computeRecipeEconomics,
  computeSensorProfile,
  computeToolRoleSummary,
  computeWeaponBallistics,
  computeWorkshopTariffPreview,
  detectComponentDocShape,
  parseSpaceMountSummary,
  removeRecipeLine,
  removeSpaceFitMount,
  removeWeaponBand,
  toggleCabTemplateUnit,
  updateCabTemplateLogistics,
  updateRecipeLine,
  updateSpaceFitMount,
  updateSpaceMountFamily,
  updateToolRoleParams,
  updateWeaponBand,
  updateWorkshopTariff,
} from "./catalog-editor";
import type { GoodCatalogEntry } from "./store";

const SAMPLE_GOODS: GoodCatalogEntry[] = [
  {
    id: "structural_alloys",
    label: "Structural alloys",
    family: "metals",
    class: "commodity",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
    reference_major: 250,
  },
  {
    id: "carbon_ore",
    label: "Carbon ore",
    family: "ores",
    class: "commodity",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.ore",
    measures: { "si.mass_kg": 1000, "si.volume_l": 650 },
    reference_major: 80,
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
    reference_major: 420,
  },
];

describe("catalog-editor (Cut CS.3 + Component & Industry Studio)", () => {
  it("detects rules_pack, goods_table, resource_table, tool_def, workshop_tariff, and cab_templates shapes", () => {
    expect(
      detectComponentDocShape({
        manifest: { id: "tacsim.pack.cannon_105" },
        entries: {},
      }),
    ).toBe("rules_pack");
    expect(
      detectComponentDocShape({
        version: 3,
        measures: [],
        goods: [],
      }),
    ).toBe("goods_table");
    expect(
      detectComponentDocShape({
        version: 1,
        resources: [],
      }),
    ).toBe("resource_table");
    expect(
      detectComponentDocShape({
        version: 1,
        id: "tacsim.tool.drill_core_mk1",
        role: { drill: {} },
      }),
    ).toBe("tool_def");
    expect(
      detectComponentDocShape({
        version: 1,
        tariff: { cost_per_structural_point_repair: 100 },
      }),
    ).toBe("workshop_tariff");
    expect(
      detectComponentDocShape({
        version: 1,
        templates: { armour_cab: { applies: [] } },
      }),
    ).toBe("cab_templates");
  });

  it("computes weapon ballistics bands, 1σ dispersion radius, cone SVG geometry, hit probability, and RPM/heat", () => {
    const summary = computeWeaponBallistics({
      bands: [
        { max_range_cm: 150000, dispersion_mrad: 3 },
        { max_range_cm: 300000, dispersion_mrad: 6 },
      ],
      burst_rounds: 1,
      cycle_ms: 6000,
      muzzle_speed_cms: 100000,
      heat_per_shot: 12,
    });
    expect(summary.maxRangeM).toBe(3000);
    expect(summary.roundsPerMinute).toBe(10);
    expect(summary.heatPerMinute).toBe(120);
    expect(summary.bands[0]).toEqual({
      bandIndex: 1,
      maxRangeM: 1500,
      dispersionMrad: 3,
      dispersionRadiusM: 4.5,
      flightTimeS: 1.5,
    });
    expect(summary.bands[1]).toEqual({
      bandIndex: 2,
      maxRangeM: 3000,
      dispersionMrad: 6,
      dispersionRadiusM: 18,
      flightTimeS: 3,
    });

    const cone = computeDispersionConeGeometry(summary, 460, 140);
    expect(cone.ticks).toHaveLength(2);
    expect(cone.maxDispersionM).toBe(18);
    expect(cone.ticks[0]!.hitProbPct).toBeGreaterThan(cone.ticks[1]!.hitProbPct);
    // resolution.json caps p_max at 950 permille (95%)
    expect(computeCircularHitProbPct(0)).toBe(95);
    expect(cone.conePolygon.split(" ").length).toBe(6);
  });

  it("adds, edits, and removes weapon range bands immutably", () => {
    const doc = {
      manifest: { id: "tacsim.pack.cannon_105" },
      entries: {
        "tacsim.weapon.cannon_105": {
          kind: "weapon",
          def: {
            label: "105 mm cannon",
            bands: [{ max_range_cm: 150000, dispersion_mrad: 3 }],
          },
        },
      },
    };
    const withBand = addWeaponBand(doc, "tacsim.weapon.cannon_105");
    const edited = updateWeaponBand(withBand, "tacsim.weapon.cannon_105", 1, {
      dispersion_mrad: 5,
    });
    const getEntryDef = (d: unknown, id: string): Record<string, unknown> =>
      ((d as { entries?: Record<string, { def?: Record<string, unknown> }> }).entries?.[id]?.def) ??
      {};
    const bands = getEntryDef(edited, "tacsim.weapon.cannon_105").bands as Array<{
      max_range_cm: number;
      dispersion_mrad: number;
    }>;
    expect(bands).toHaveLength(2);
    expect(bands[1]).toEqual({ max_range_cm: 250000, dispersion_mrad: 5 });

    const trimmed = removeWeaponBand(edited, "tacsim.weapon.cannon_105", 1);
    const trimmedBands = getEntryDef(trimmed, "tacsim.weapon.cannon_105").bands as unknown[];
    expect(trimmedBands).toHaveLength(1);
    // Refuses to delete last band
    expect(removeWeaponBand(trimmed, "tacsim.weapon.cannon_105", 0)).toBe(trimmed);
  });

  it("computes sensor sight terrain curves and ECM jammer bubbles", () => {
    const thermal = computeSensorProfile({
      max_range_cells: 45,
      max_attenuation: 30,
      classify_after_ms: 5000,
      share_range_cells: 30,
      sees_wrecks: false,
      signature: [
        { class: "road", moving_permille: 1000, stopped_permille: 1000 },
        { class: "woods_heavy", moving_permille: 920, stopped_permille: 880 },
      ],
      jamming: null,
    });
    expect(thermal.isJammer).toBe(false);
    expect(thermal.maxRangeM).toBe(450);
    expect(thermal.terrainPoints[1]?.stoppedRangeM).toBe(396);

    const ecm = computeSensorProfile({
      max_range_cells: 1,
      max_attenuation: 0,
      classify_after_ms: 0,
      signature: [],
      jamming: { radius_cells: 6, attenuation_cost: 25, signature_permille: 150 },
    });
    expect(ecm.isJammer).toBe(true);
    expect(ecm.jammingRadiusM).toBe(60);
    expect(ecm.jammingSignaturePct).toBe(15);
  });

  it("parses and edits space_mount families and space_fit loadouts", () => {
    const mountSummary = parseSpaceMountSummary({
      label: "Twin torpedo tubes",
      family: {
        tubes: {
          salvo: 2,
          reload_ms: 8000,
          accel_mps2: 250,
          dv_mps: 12000,
          warhead_damage: 180,
        },
      },
    });
    expect(mountSummary.familyKind).toBe("tubes");
    expect(mountSummary.headline).toContain("360 alpha");

    const mountPack = {
      manifest: { id: "tacsim.pack.space_mounts" },
      entries: {
        "tacsim.space_mount.rotary_pd": {
          kind: "space_mount",
          def: {
            label: "Point-defense rotary",
            family: {
              point_defence: {
                envelope_m: 4000,
                burst_rounds: 50,
                cycle_ms: 500,
                damage_per_burst: 50,
              },
            },
          },
        },
      },
    };
    const updatedMount = updateSpaceMountFamily(
      mountPack,
      "tacsim.space_mount.rotary_pd",
      "point_defence",
      { envelope_m: 5500 },
    );
    const updatedSummary = parseSpaceMountSummary(
      ((updatedMount as { entries?: Record<string, { def?: unknown }> }).entries?.[
        "tacsim.space_mount.rotary_pd"
      ]?.def ?? {}) as never,
    );
    expect(updatedSummary.headline).toContain("5.5 km");

    const fitPack = {
      manifest: { id: "tacsim.pack.space_fits" },
      entries: {
        "tacsim.space_fit.dray": {
          kind: "space_fit",
          def: {
            label: "Dray",
            unit: "tacsim.unit.dray",
            decoys: 4,
            mounts: [{ id: "pdc_dorsal", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 }],
          },
        },
      },
    };
    const added = addSpaceFitMount(fitPack, "tacsim.space_fit.dray", {
      id: "torp_bow",
      mount: "tacsim.space_mount.twin_tubes",
      magazine: 6,
    });
    const patched = updateSpaceFitMount(added, "tacsim.space_fit.dray", 1, { magazine: 8 });
    const getMounts = (d: unknown): Array<{ id: string; magazine?: number }> =>
      (((d as { entries?: Record<string, { def?: { mounts?: unknown[] } }> }).entries?.[
        "tacsim.space_fit.dray"
      ]?.def?.mounts ?? []) as Array<{ id: string; magazine?: number }>);
    const mountsAfter = getMounts(patched);
    expect(mountsAfter).toHaveLength(2);
    expect(mountsAfter[1]).toMatchObject({ id: "torp_bow", magazine: 8 });

    const removed = removeSpaceFitMount(patched, "tacsim.space_fit.dray", 0);
    const mountsFinal = getMounts(removed);
    expect(mountsFinal).toHaveLength(1);
    expect(mountsFinal[0]?.id).toBe("torp_bow");
  });

  it("computes industry recipe BOM cost, gross margin, value/work-unit, and edits BOM lines", () => {
    const recipeDef = {
      label: "Fittings batch",
      inputs: [
        { commodity: "structural_alloys", units: 5 },
        { commodity: "carbon_ore", units: 1 },
      ],
      outputs: [{ commodity: "industrial_parts", units: 5 }],
      work_units: 6,
      output_lots: "pooled",
    };
    const econ = computeRecipeEconomics(recipeDef, SAMPLE_GOODS);
    // Input cost: 5*250 + 1*80 = 1330 cr; Output value: 5*420 = 2100 cr; Margin: +770 cr
    expect(econ.inputCostCr).toBe(1330);
    expect(econ.outputValueCr).toBe(2100);
    expect(econ.grossMarginCr).toBe(770);
    expect(econ.valuePerWorkUnitCr).toBeCloseTo(128.3, 1);
    expect(econ.unknownCommodities).toHaveLength(0);

    const pack = {
      manifest: { id: "tacsim.pack.recipes" },
      entries: { fittings: { kind: "recipe", def: recipeDef } },
    };
    const withLine = addRecipeLine(pack, "fittings", "inputs", "carbon_ore", 2);
    const patchedLine = updateRecipeLine(withLine, "fittings", "inputs", 2, { units: 4 });
    const trimmed = removeRecipeLine(patchedLine, "fittings", "inputs", 2);
    const inputsFinal =
      ((trimmed as { entries?: Record<string, { def?: { inputs?: unknown[] } }> }).entries
        ?.fittings?.def?.inputs ?? []);
    expect(inputsFinal).toHaveLength(2);
  });

  it("computes workshop tariff schedules, bay fee ceiling warnings, cab template toggles, and tool summaries", () => {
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
    const preview = computeWorkshopTariffPreview(tariffDoc);
    expect(preview.replaceComponentCr).toBe(400);
    expect(preview.refitMaxCr).toBe(800);
    expect(preview.exceedsBayCeiling).toBe(false);

    const highTariff = updateWorkshopTariff(tariffDoc, { labor_cost_replace_component: 60000 });
    expect(computeWorkshopTariffPreview(highTariff).exceedsBayCeiling).toBe(true);

    const cabDoc = {
      version: 1,
      templates: {
        armour_cab: {
          applies: ["tacsim.unit.line_tank"],
          logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
        },
      },
    };
    const toggled = toggleCabTemplateUnit(cabDoc, "armour_cab", "tacsim.unit.scout_mk1");
    const updatedCab = updateCabTemplateLogistics(toggled, "armour_cab", { berths: 2 });
    const cabEntry = (
      updatedCab as {
        templates?: Record<string, { applies?: string[]; logistics?: Record<string, number> }>;
      }
    ).templates?.armour_cab;
    expect(cabEntry?.applies).toEqual(["tacsim.unit.line_tank", "tacsim.unit.scout_mk1"]);
    expect(cabEntry?.logistics?.berths).toBe(2);

    const batteryDoc = {
      version: 1,
      id: "tacsim.tool.battery_mk1",
      label: "Mk1 rig battery",
      role: {
        battery: {
          capacity_cu: 100000,
          bay_recharge_cu_per_ic_hour: 50000,
          drive_cu_per_nominal_cell: 15,
          reserve_permille: 50,
        },
      },
    };
    const toolSummary = computeToolRoleSummary(batteryDoc);
    expect(toolSummary.roleKind).toBe("battery");
    expect(toolSummary.highlights[0]).toContain("95,000 cu");
    const upgradedBattery = updateToolRoleParams(batteryDoc, "battery", { capacity_cu: 120000 });
    expect(computeToolRoleSummary(upgradedBattery).highlights[0]).toContain("114,000 cu");
  });

  it("computes Dray (100 t / 120 m³) and Dray-P (86 t / 103.2 m³) stowage limits accurately", () => {
    const metals = computeHoldStowage(1000, 400, "stow.bulk");
    expect(metals.drayMaxUnits).toBe(100);
    expect(metals.drayLimitingFactor).toBe("mass (weighs out)");
    expect(metals.drayPMaxUnits).toBe(86);

    const boards = computeHoldStowage(1000, 2550, "stow.bulk");
    expect(boards.drayMaxUnits).toBe(47);
    expect(boards.drayLimitingFactor).toBe("volume (cubes out)");
    expect(boards.drayPMaxUnits).toBe(40);
    expect(boards.drayPLimitingFactor).toBe("volume (cubes out)");

    const ore = computeHoldStowage(1000, 600, "stow.ore");
    expect(ore.drayMaxUnits).toBe(0);
    expect(ore.drayLimitingFactor).toBe("incompatible hold");
    expect(ore.drayPMaxUnits).toBe(86);
  });

  it("guards non-finite numbers and preserves doc reference on missing entries or out-of-range indices", () => {
    expect(computeCircularHitProbPct(Number.NaN)).toBe(95);
    expect(computeHoldStowage(Number.NaN, Number.POSITIVE_INFINITY, "stow.bulk").drayMaxUnits).toBeGreaterThan(0);

    const badRecipe = computeRecipeEconomics(
      {
        inputs: [{ commodity: "structural_alloys", units: "corrupt" as unknown as number }],
        outputs: [{ commodity: "industrial_parts", units: 2 }],
        work_units: "bad" as unknown as number,
      },
      SAMPLE_GOODS,
    );
    expect(Number.isFinite(badRecipe.inputCostCr)).toBe(true);
    expect(Number.isFinite(badRecipe.valuePerWorkUnitCr)).toBe(true);
    expect(badRecipe.workUnits).toBe(1);

    const pack = {
      manifest: { id: "tacsim.pack.test" },
      entries: {
        "tacsim.weapon.test": {
          kind: "weapon",
          def: { bands: [{ max_range_cm: 100000, dispersion_mrad: 3 }] },
        },
      },
    };
    expect(addWeaponBand(pack, "tacsim.weapon.missing")).toBe(pack);
    expect(updateWeaponBand(pack, "tacsim.weapon.test", 99, { dispersion_mrad: 4 })).toBe(pack);
    expect(removeRecipeLine(pack, "tacsim.recipe.missing", "inputs", 0)).toBe(pack);

    const cab = { templates: { standard: { applies: [], logistics: { berths: 1 } } } };
    expect(toggleCabTemplateUnit(cab, "missing_cab", "tacsim.unit.dray")).toBe(cab);
    expect(updateCabTemplateLogistics(cab, "missing_cab", { berths: 2 })).toBe(cab);
  });
});
