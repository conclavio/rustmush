import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import {
  applyBatchWithRegressionHeal,
  evaluateBatchSafetyGuard,
  formatBatchPreviewSummary,
  previewBatchMacro,
} from "./batch-rebalance";
import { auditShipLogisticsRail } from "./ship-logistics-rail-audit";
import type { JsonValue } from "../proto";

describe("batch-rebalance macro engine", () => {
  it("previews and scales commodity prices, unit armor, weapons, vendor spreads, and recipes without mutating inputs", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "market.goods",
        repoPath: "market/goods.json",
        currentDoc: {
          goods: [
            { id: "iron_ore", label: "Iron Ore", class: "raw", stowage: "stow.bulk", reference_major: 100 },
            { id: "optics", label: "Optics", class: "manufactured", stowage: "stow.general", reference_major: 500 },
          ],
        },
      },
      {
        id: "units.line_tank",
        repoPath: "units/line_tank.json",
        currentDoc: {
          entries: {
            "tacsim.unit.line_tank": {
              kind: "unit",
              def: {
                label: "Line Tank",
                class: "tank",
                sections: [{ id: "hull", facets: [{ id: "front", armor: 200, armor_max: 200 }] }],
              },
            },
          },
        },
      },
      {
        id: "weapons.cannon",
        repoPath: "weapons/cannon.json",
        currentDoc: {
          entries: {
            "tacsim.weapon.cannon_105": {
              kind: "weapon",
              def: { label: "105mm Cannon", cycle_ms: 4000, heat_per_shot: 20 },
            },
          },
        },
      },
      {
        id: "lane.ceres_phobos",
        repoPath: "lane/ceres_phobos.json",
        currentDoc: {
          entries: {
            ceres_port: {
              kind: "port",
              def: {
                vendors: [
                  {
                    asks: [{ good: "water", price_major: 50 }],
                    bids: [{ good: "water", price_major: 40 }],
                  },
                ],
              },
            },
          },
        },
      },
      {
        id: "industry.recipes",
        repoPath: "industry/recipes-v2.json",
        currentDoc: {
          entries: {
            refine_alloys: {
              kind: "recipe",
              def: { label: "Refine Alloys", work_units: 20 },
            },
          },
        },
      },
    ];

    const goodsPrev = previewBatchMacro(staged, {
      kind: "scale_goods_prices",
      deltaPct: 20,
      filterText: "raw",
    });
    expect(goodsPrev.totalFieldsChanged).toBe(1);
    expect(goodsPrev.affectedFiles[0]!.sampleChanges[0]).toContain("iron_ore: 100 -> 120");
    // Input doc untouched
    expect((staged[0]!.currentDoc as { goods: Array<{ reference_major: number }> }).goods[0]!.reference_major).toBe(100);

    const armorPrev = previewBatchMacro(staged, {
      kind: "scale_unit_armor",
      deltaPct: -10,
      filterText: "tank",
    });
    expect(armorPrev.totalFieldsChanged).toBe(1);
    expect(armorPrev.affectedFiles[0]!.sampleChanges[0]).toContain("200 -> 180");

    const weaponPrev = previewBatchMacro(staged, {
      kind: "scale_weapon_cycle_heat",
      deltaPct: 25,
      filterText: "cannon",
    });
    expect(weaponPrev.totalFieldsChanged).toBe(2);

    const vendorPrev = previewBatchMacro(staged, {
      kind: "scale_vendor_spreads",
      deltaPct: 10,
      filterText: "water",
    });
    expect(vendorPrev.totalFieldsChanged).toBe(2);

    const recipePrev = previewBatchMacro(staged, {
      kind: "scale_recipe_work_units",
      deltaPct: 50,
      filterText: "",
    });
    expect(recipePrev.totalFieldsChanged).toBe(1);
    expect(recipePrev.affectedFiles[0]!.sampleChanges[0]).toContain("20 -> 30");
  });

  it("enforces Doc 49 CC.2 5000 ms weapon floor, scales section internals, and lifts ship payload rail", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "weapons.fast",
        repoPath: "weapons/fast.json",
        currentDoc: {
          entries: {
            "tacsim.weapon.fast": {
              kind: "weapon",
              def: { label: "Fast Gun", cycle_ms: 8000, heat_per_shot: 10 },
            },
          },
        },
      },
      {
        id: "units.tank_with_internals",
        repoPath: "units/tank.json",
        currentDoc: {
          entries: {
            "tacsim.unit.tank": {
              kind: "unit",
              def: {
                label: "Tank",
                class: "armour",
                sections: [{ id: "hull", internals: 200, facets: [{ id: "front", armor: 400 }] }],
              },
            },
          },
        },
      },
      {
        id: "units.hauler",
        repoPath: "units/hauler.json",
        currentDoc: {
          entries: {
            "tacsim.unit.hauler": {
              kind: "unit",
              def: {
                label: "Dray Hauler",
                class: "hauler",
                logistics: {
                  dry_mass_t: 240,
                  berths: 2,
                  occupant_allowance_kg: 100,
                  payload_ceiling_kg: 181000,
                  drive: { class: "coast_hauler", law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } } },
                  stowage: {
                    cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 120000 } },
                    propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
                    provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 480, "si.volume_l": 1200 } },
                  },
                },
              },
            },
          },
        },
      },
    ];

    // -60% on 8000 ms would be 3200 ms, clamped safely to Doc 49 CC.2 floor 5000 ms
    const wpnDown = previewBatchMacro(staged, {
      kind: "scale_weapon_cycle_heat",
      deltaPct: -60,
      filterText: "fast",
    });
    const wpnNext = (wpnDown.affectedFiles[0]!.nextDoc as { entries: Record<string, { def: { cycle_ms: number } }> })
      .entries["tacsim.weapon.fast"]!.def;
    expect(wpnNext.cycle_ms).toBe(5000);

    // Scales both armor and internals
    const tankUp = previewBatchMacro(staged, {
      kind: "scale_unit_armor",
      deltaPct: 25,
      filterText: "tank",
    });
    expect(tankUp.totalFieldsChanged).toBe(2);
    const secNext = (tankUp.affectedFiles[0]!.nextDoc as { entries: Record<string, { def: { sections: Array<{ internals: number; facets: Array<{ armor: number }> }> } }> })
      .entries["tacsim.unit.tank"]!.def.sections[0]!;
    expect(secNext.internals).toBe(250);
    expect(secNext.facets[0]!.armor).toBe(500);

    // Scales ship cargo & accel while automatically lifting payload_ceiling_kg above the rail
    const shipUp = previewBatchMacro(staged, {
      kind: "scale_ship_payload_drive",
      deltaPct: 20,
      filterText: "hauler",
    });
    expect(shipUp.affectedFiles).toHaveLength(1);
    const railAudit = auditShipLogisticsRail(shipUp.affectedFiles[0]!.nextDoc);
    expect(railAudit.railHealthScore).toBe(100);
    expect(railAudit.payloadCeilingKg).toBeGreaterThanOrEqual(railAudit.payloadFloorKg);

    // Non-finite deltaPct is a safe no-op
    const nanPrev = previewBatchMacro(staged, {
      kind: "scale_goods_prices",
      deltaPct: Number.NaN,
      filterText: "",
    });
    expect(nanPrev.totalFieldsChanged).toBe(0);

    // Non-'cargo' named holds (e.g. ore_hold accepting stow.ore) are also scaled safely
    const oreShip: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "units.ore_barge",
        repoPath: "units/ore_barge.json",
        currentDoc: {
          entries: {
            "tacsim.unit.ore_barge": {
              kind: "unit",
              def: {
                label: "Ore Barge",
                class: "hauler",
                logistics: {
                  berths: 2,
                  occupant_allowance_kg: 100,
                  payload_ceiling_kg: 120000,
                  stowage: {
                    ore_hold: { accepts: ["stow.ore"], limits: { "si.mass_kg": 100000, "si.volume_l": 80000 } },
                    propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 15000 } },
                  },
                },
              },
            },
          },
        },
      },
    ];
    const oreScaled = previewBatchMacro(oreShip, {
      kind: "scale_ship_payload_drive",
      deltaPct: 25,
      filterText: "ore",
    });
    expect(oreScaled.totalFieldsChanged).toBe(3); // mass_kg, volume_l, lifted payload_ceiling_kg
  });

  it("preserves strict bid < ask vendor spread under aggressive downward scaling and non-decreasing hardware_recipe tuples", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "lane.tight",
        repoPath: "lane/tight.json",
        currentDoc: {
          entries: {
            ceres_port: {
              kind: "port",
              def: {
                vendors: [
                  {
                    asks: [{ good: "water", price_major: 10 }],
                    bids: [{ good: "water", price_major: 9 }],
                  },
                ],
              },
            },
          },
        },
      },
      {
        id: "hardware.gov",
        repoPath: "hardware/governed.json",
        currentDoc: {
          entries: {
            core_refit: {
              kind: "hardware_recipe",
              def: { label: "Core Refit", work_units: [10, 8, 9] },
            },
          },
        },
      },
    ];

    const vendorDown = previewBatchMacro(staged, {
      kind: "scale_vendor_spreads",
      deltaPct: -95,
      filterText: "water",
    });
    const vend = (
      vendorDown.affectedFiles[0]!.nextDoc as {
        entries: Record<string, { def: { vendors: Array<{ asks: Array<{ price_major: number }>; bids: Array<{ price_major: number }> }> } }>;
      }
    ).entries.ceres_port!.def.vendors[0]!;
    expect(vend.bids[0]!.price_major).toBe(1);
    expect(vend.asks[0]!.price_major).toBe(2);
    expect(vend.asks[0]!.price_major).toBeGreaterThan(vend.bids[0]!.price_major);

    const hwScaled = previewBatchMacro(staged, {
      kind: "scale_recipe_work_units",
      deltaPct: 20,
      filterText: "core",
    });
    const wu = (
      hwScaled.affectedFiles[0]!.nextDoc as {
        entries: Record<string, { def: { work_units: number[] } }>;
      }
    ).entries.core_refit!.def.work_units;
    expect(wu[0]).toBe(12);
    expect(wu[1]).toBeGreaterThanOrEqual(wu[0]!);
    expect(wu[2]).toBeGreaterThanOrEqual(wu[1]!);

    // Null or non-numeric fields are skipped cleanly without corruption
    const nullFieldDoc: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "weapons.null_cycle",
        repoPath: "weapons/null_cycle.json",
        currentDoc: {
          entries: {
            "tacsim.weapon.null_cycle": {
              kind: "weapon",
              def: { label: "Null Gun", cycle_ms: null, heat_per_shot: 20 },
            },
          },
        },
      },
    ];
    const nullPrev = previewBatchMacro(nullFieldDoc, {
      kind: "scale_weapon_cycle_heat",
      deltaPct: 25,
      filterText: "",
    });
    expect(nullPrev.totalFieldsChanged).toBe(1);
    const nullDef = (nullPrev.affectedFiles[0]!.nextDoc as { entries: Record<string, { def: { cycle_ms: unknown; heat_per_shot: number } }> }).entries["tacsim.weapon.null_cycle"]!.def;
    expect(nullDef.cycle_ms).toBeNull();
    expect(nullDef.heat_per_shot).toBe(25);
  });

  it("scales ammunition, sensors, space mounts, and port mills with domain invariants and Markdown preview formatting", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "ammo.ap30",
        repoPath: "ammunition/ap_30.json",
        currentDoc: {
          entries: {
            "tacsim.ammunition.ap_30": {
              kind: "ammunition",
              def: { label: "30 mm AP", damage: 20, penetration_class: "ap", count_per_load: 120 },
            },
          },
        },
      },
      {
        id: "sensors.visual",
        repoPath: "sensors/visual_mk1.json",
        currentDoc: {
          entries: {
            "tacsim.sensor.visual_mk1": {
              kind: "sensor",
              def: { label: "Visual Sight", max_range_cells: 60, share_range_cells: 50, classify_after_ms: 3000 },
            },
          },
        },
      },
      {
        id: "space.mounts",
        repoPath: "space/mounts.json",
        currentDoc: {
          entries: {
            "tacsim.space_mount.turret_laser": {
              kind: "space_mount",
              def: {
                label: "Turret Laser",
                family: {
                  laser: { base_damage: 30, falloff_half_m: 25000, max_range_m: 150000, defence_range_m: 45000 },
                },
              },
            },
            "tacsim.space_mount.twin_tubes": {
              kind: "space_mount",
              def: {
                label: "Twin Tubes",
                family: {
                  tubes: { warhead_damage: 180, dv_mps: 12000 },
                },
              },
            },
          },
        },
      },
      {
        id: "lane.ceres",
        repoPath: "lane/ceres_phobos.json",
        currentDoc: {
          entries: {
            ceres_port: {
              kind: "port",
              def: {
                vendors: [
                  {
                    org: "occator",
                    mill: [{ ore: "ice_ore", into: "volatiles", batch_t: 20, per_ic_day_t: 40 }],
                  },
                ],
              },
            },
          },
        },
      },
    ];

    const ammoPrev = previewBatchMacro(staged, { kind: "scale_ammo_damage_load", deltaPct: 25, filterText: "ap" });
    expect(ammoPrev.totalFieldsChanged).toBe(2);
    expect(ammoPrev.affectedFiles[0]!.sampleChanges[0]).toContain("20 -> 25");

    const sensorPrev = previewBatchMacro(staged, { kind: "scale_sensor_range", deltaPct: 20, filterText: "visual" });
    expect(sensorPrev.totalFieldsChanged).toBe(3);

    const mountPrev = previewBatchMacro(staged, { kind: "scale_space_mount_damage_range", deltaPct: 10, filterText: "laser" });
    expect(mountPrev.totalFieldsChanged).toBe(4);
    expect(formatBatchPreviewSummary(mountPrev)).toContain("space/mounts.json");

    const millPrev = previewBatchMacro(staged, { kind: "scale_port_mill_throughput", deltaPct: 50, filterText: "ice_ore" });
    expect(millPrev.totalFieldsChanged).toBe(2);
    expect(millPrev.affectedFiles[0]!.sampleChanges[0]).toContain("40 -> 60");
  });

  it("scales passenger fares monotonically and scales port organization capital with faction filtering", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "passengers.ceres",
        repoPath: "passengers/ceres.json",
        currentDoc: {
          entries: {
            "passenger.nadia": {
              kind: "passenger",
              def: {
                npc: "npc.nadia",
                origin: "ceres",
                destination: "stickney",
                opening_fare_minor: 30000,
                max_fare_minor: 50000,
                funding_minor: 50000,
              },
            },
            "passenger.shortfall": {
              kind: "passenger",
              def: {
                npc: "npc.shortfall",
                origin: "vesta",
                destination: "ceres",
                opening_fare_minor: 50,
                max_fare_minor: 50,
                funding_minor: 45,
              },
            },
          },
        },
      },
      {
        id: "lane.ceres",
        repoPath: "lane/ceres_phobos.json",
        currentDoc: {
          entries: {
            ceres_port: {
              kind: "port",
              def: {
                venue: "ceres",
                location: "ceres_freeport",
                orgs: [
                  { id: "coop", name: "Belt Carriers", capital_major: 3100000, faction: "freeport" },
                  { id: "tycho_mutual", name: "Tycho Mutual", capital_major: 50000, faction: "concord" },
                ],
              },
            },
          },
        },
      },
    ];

    const fareUp = previewBatchMacro(staged, {
      kind: "scale_passenger_fares",
      deltaPct: 25,
      filterText: "stickney",
    });
    expect(fareUp.totalFieldsChanged).toBe(3);
    const nadia = (fareUp.affectedFiles[0]!.nextDoc as { entries: Record<string, { def: Record<string, number> }> })
      .entries["passenger.nadia"]!.def;
    expect(nadia.opening_fare_minor).toBe(37500);
    expect(nadia.max_fare_minor).toBe(62500);
    expect(nadia.funding_minor).toBe(62500);

    const fareHeal = previewBatchMacro(staged, {
      kind: "scale_passenger_fares",
      deltaPct: 10,
      filterText: "vesta",
    });
    expect(fareHeal.totalFieldsChanged).toBe(3);
    const healed = (fareHeal.affectedFiles[0]!.nextDoc as { entries: Record<string, { def: Record<string, number> }> })
      .entries["passenger.shortfall"]!.def;
    expect(healed.opening_fare_minor).toBe(55);
    expect(healed.max_fare_minor).toBe(55);
    expect(healed.funding_minor).toBe(55);

    const orgDown = previewBatchMacro(staged, {
      kind: "scale_port_org_capital",
      deltaPct: -20,
      filterText: "freeport",
    });
    expect(orgDown.totalFieldsChanged).toBe(1);
    const orgs = (orgDown.affectedFiles[0]!.nextDoc as { entries: { ceres_port: { def: { orgs: Array<{ capital_major: number }> } } } })
      .entries.ceres_port.def.orgs;
    expect(orgs[0]!.capital_major).toBe(2480000);
    expect(orgs[1]!.capital_major).toBe(50000);
  });

  it("flags inverted goods value-chain regressions on real shipped market/goods.json and auto-heals them in one click", () => {
    const goodsDoc = JSON.parse(
      readFileSync(resolve(process.cwd(), "../crates/tacsim/content/market/goods.json"), "utf8"),
    ) as JsonValue;
    const staged = [{ id: "tacsim.market.goods", repoPath: "market/goods.json", currentDoc: goodsDoc }];

    const aggressive = previewBatchMacro(staged, {
      kind: "scale_goods_prices",
      deltaPct: 500,
      filterText: "ore",
    });
    const guard = evaluateBatchSafetyGuard(staged, aggressive.affectedFiles, null);
    expect(guard.safetyVerdict).toBe("blocked");
    expect(guard.newErrorsCount).toBeGreaterThanOrEqual(1);
    expect(guard.blockedFileIds).toEqual(["tacsim.market.goods"]);
    expect(guard.autoHealAvailable).toBe(true);

    const healed = applyBatchWithRegressionHeal(staged, aggressive.affectedFiles, null);
    expect(healed.healActionsCount).toBeGreaterThanOrEqual(1);
    expect(healed.resolvedRegressionsCount).toBe(1);
    expect(healed.safetyAfterHeal.safetyVerdict).toBe("safe");
    expect(healed.safetyAfterHeal.scoreAfter).toBe(100);
  });
});
