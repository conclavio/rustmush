import { describe, expect, it } from "vitest";
import { computeEngineHitProbPct, evaluateEngineHitPermille } from "./catalog-editor";
import { resolveEngineHitDamage, simulateUnitDuel } from "./combat-duel-sim";
import { auditGoodsCatalog, repairInvalidGoodMeasures } from "./goods-catalog-audit";
import { analyzeMindScript } from "./mind-script-editor";
import { analyzeSensorEwMatrix } from "./sensor-ew-matrix";
import { analyzeSpaceMountBallistics } from "./space-mount-ballistics";
import { extractStationBlueprint } from "./station-layout-editor";
import { DEFAULT_THEME_BANNED_TERMS, lintStationProse } from "./station-prose-linter";
import { extractUnitShipModel } from "./unit-ship-editor";

describe("PR 127 simulator, auditor, and engine formula parity (B-131..B-138)", () => {
  it("matches resolution.json hit curve and damage.rs beam-vs-armor overflow (B-131, B-136)", () => {
    expect(evaluateEngineHitPermille(875)).toBe(300);
    expect(computeEngineHitProbPct(1000, 3, 3.5)).toBe(30);
    expect(resolveEngineHitDamage(100, 120, true)).toEqual({ armorSpent: 24, internalOverflow: 0 });
    expect(resolveEngineHitDamage(10, 120, true)).toEqual({ armorSpent: 10, internalOverflow: 70 });

    const attacker = extractUnitShipModel({
      manifest: { id: "tacsim.unit.attacker", version: 1 },
      entries: {
        attacker: {
          kind: "unit",
          def: {
            label: "Attacker",
            class: "armour",
            sections: [{ id: "hull", facets: [{ id: "front", armor: 300 }], internals: 200, consequences: [] }],
            components: [{ id: "gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } }],
            silhouettes: [{ band: "front", width_cm: 350, height_cm: 250 }],
          },
        },
      },
    })!;
    const targetUnit = extractUnitShipModel({
      manifest: { id: "tacsim.unit.custom_target", version: 1 },
      entries: {
        custom_target: {
          kind: "unit",
          def: {
            label: "Custom Hull",
            class: "armour",
            sections: [
              {
                id: "hull",
                facets: [
                  { id: "front", armor: 500 },
                  { id: "left", armor: 220 },
                  { id: "right", armor: 260 },
                ],
                internals: 300,
                consequences: [],
              },
            ],
            components: [],
            silhouettes: [{ band: "left", width_cm: 800, height_cm: 300 }],
          },
        },
      },
    })!;
    const res = simulateUnitDuel(attacker, {
      targetPresetId: "line_tank",
      rangeM: 1000,
      targetFacet: "side",
      targetUnit,
    });
    expect(res.targetLabel).toBe("Custom Hull");
    expect(res.targetArmor).toBe(240);
    expect(res.targetInternals).toBe(300);
    expect(res.weapons[0]!.hitProbPct).toBeLessThanOrEqual(95);
  });

  it("computes Lorentzian laser falloff in whole km matching space_mount.rs:165 (B-136)", () => {
    const rep = analyzeSpaceMountBallistics({
      label: "Turret Laser",
      family: {
        laser: {
          base_damage: 30,
          falloff_half_m: 25000,
          max_range_m: 100000,
          defence_range_m: 50000,
          heat_per_shot_permille: 140,
          modes: { offence: { cycle_ms: 5000 }, defence: { cycle_ms: 5000 } },
        },
      },
    });
    expect(rep.envelope.find((p) => p.rangeKm === 25)?.numericValue).toBe(15);
    expect(rep.envelope.find((p) => p.rangeKm === 50)?.numericValue).toBe(6);
    expect(rep.envelope.find((p) => p.rangeKm === 100)?.numericValue).toBe(1);
  });

  it("matches perception.rs two-pod floor and attenuation recovery order across all EW roles (B-136)", () => {
    const jRep = analyzeSensorEwMatrix({
      label: "Mk1 Jammer",
      jamming: { radius_cells: 6, attenuation_cost: 25, signature_permille: 150 },
    });
    expect(jRep.burnThroughTwoPodsRangeM).toBe(52);
    expect(jRep.scenarios.find((s) => s.id === "jam2_filter")?.lightWoodsPierced).toBe(false);

    const fRep = analyzeSensorEwMatrix({
      label: "Mk1 Filter",
      emission: { attenuation_recovery: 25, signature_recovery_permille: 75 },
    });
    expect(fRep.burnThroughTwoPodsRangeM).toBe(52);
    expect(fRep.scenarios.find((s) => s.id === "jam2_rec")?.lightWoodsPierced).toBe(false);

    const sRep = analyzeSensorEwMatrix({
      label: "Mk1 Sight",
      max_range_cells: 60,
      max_attenuation: 40,
      signature: [{ class: "ground", moving_permille: 1000, stopped_permille: 900 }],
    });
    expect(sRep.burnThroughTwoPodsRangeM).toBe(52);
    expect(sRep.scenarios.find((s) => s.id === "jam2_filter")?.lightWoodsPierced).toBe(false);
  });

  it("skips hull kits in goods audit/repair and matches shipped theme rules in prose linter (B-135)", () => {
    const goodsDoc = {
      goods: [
        { id: "kit_dray", label: "Dray Hull Kit", class: "kit", stowage: "stow.kit", measures: {}, reference_major: 1 },
      ],
    };
    const audit = auditGoodsCatalog(goodsDoc);
    expect(audit.errorCount).toBe(0);
    expect(audit.warningCount).toBe(0);
    const repaired = repairInvalidGoodMeasures(goodsDoc);
    expect(repaired.fixedCount).toBe(0);
    expect(repaired.updated).toBe(goodsDoc);

    expect(DEFAULT_THEME_BANNED_TERMS).not.toContain("you feel");
    expect(DEFAULT_THEME_BANNED_TERMS).not.toContain("you hear");
    const bp = extractStationBlueprint({
      manifest: { id: "neighborhood.test", version: 1 },
      entries: {
        "room.exchange": {
          kind: "room",
          def: {
            name: "Exchange",
            desc: "A".repeat(760),
            short_desc: "Busy floor.",
            interior: { floor: 0, footprint: [[0, 0], [10, 10]] },
          },
        },
      },
    });
    expect(lintStationProse(bp).findings).toHaveLength(0);
  });

  it("removes nonexistent legacy calls from mind script checker and flags unknown free calls (B-137)", () => {
    const res = analyzeMindScript(`
      fn think(v, c) {
        move_to(1, 2);
        bogus_call();
        lock(v.lock);
        let x = abs(-3);
        stock::think(v, c, #{});
      }
    `);
    expect(res.apiCalls).not.toContain("move_to");
    expect(res.apiCalls).toContain("lock");
    expect(res.unknownCalls).toEqual(["move_to", "bogus_call"]);
    expect(res.warnings.some((w) => w.includes("Unknown host function"))).toBe(true);
  });
});
