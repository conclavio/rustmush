import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  BEAM_ARMOR_MULTIPLIER,
  buildBenchmarkOpponentModel,
  buildUnitCounterPickMatrix,
  evaluateUnitAgainstBenchmarks,
  facetArmorForUnit,
  runFleetRoundRobinTournament,
  simulateSpaceTorpedoScreen,
  simulateUnitDuel,
  DUEL_TARGET_PRESETS,
} from "./combat-duel-sim";
import { layGunCatalog } from "./shipped-guns";
import { buildNewUnitDraft } from "./studio-wizards";
import { extractUnitShipModel } from "./unit-ship-editor";

describe("combat-duel-sim", () => {
  it("simulates weapon hit probability, breach time, TTK, thermal state, and incoming survivability", () => {
    const tankDraft = buildNewUnitDraft({
      slug: "duel_tank",
      label: "Duel Tank",
      archetype: "line_tank",
    });
    const tank = extractUnitShipModel(tankDraft.primary.doc)!;
    const close = simulateUnitDuel(tank, {
      targetPresetId: "line_tank",
      rangeM: 800,
      targetFacet: "front",
    });
    const far = simulateUnitDuel(tank, {
      targetPresetId: "line_tank",
      rangeM: 2800,
      targetFacet: "front",
    });
    expect(close.weapons).toHaveLength(1);
    expect(close.totalEffectiveDps).toBeGreaterThan(far.totalEffectiveDps);
    expect(close.timeToBreachS).not.toBeNull();
    expect(close.timeToKillS!).toBeGreaterThan(close.timeToBreachS!);
    expect(close.incomingThreats).toHaveLength(3);
  });

  it("matches Doc 49 CC.8 space torpedo screen math (warship vs hauler screen)", () => {
    // 1 defense laser + 2 rotaries stops a twin salvo (2 torpedoes)
    const warship = simulateSpaceTorpedoScreen({
      defenceLasers: 1,
      rotaryPds: 2,
      salvoSize: 2,
    });
    expect(warship.leakerCount).toBe(0);
    expect(warship.screenRating).toBe("Warship Screen (Stops Salvo)");

    // 2 rotaries alone stops 1 of 2 torpedoes (hauler screen leaks 1)
    const hauler = simulateSpaceTorpedoScreen({
      defenceLasers: 0,
      rotaryPds: 2,
      salvoSize: 2,
    });
    expect(hauler.interceptedCount).toBe(1);
    expect(hauler.leakerCount).toBe(1);
    expect(hauler.expectedHullDamage).toBe(180);
    expect(hauler.screenRating).toBe("Hauler Screen (Leaks)");
  });

  it("enforces Doc 49 CC.3 1/5th beam-vs-armor rule, maps left/right side facets, and detects ammo dry-out", () => {
    const tankDraft = buildNewUnitDraft({
      slug: "doc49_tank",
      label: "Doc49 Tank",
      archetype: "line_tank",
    });
    const tank = extractUnitShipModel(tankDraft.primary.doc)!;

    // Side facet must resolve shipped left/right facets (250), not fall back to front (400)
    expect(facetArmorForUnit(tank, "front")).toBe(400);
    expect(facetArmorForUnit(tank, "side")).toBe(250);
    expect(facetArmorForUnit(tank, "rear")).toBe(150);

    const mirrorSide = simulateUnitDuel(tank, {
      targetPresetId: "mirror",
      rangeM: 800,
      targetFacet: "side",
    });
    expect(mirrorSide.targetArmor).toBe(250);
    const cannonThreat = mirrorSide.incomingThreats[0]!;
    expect(cannonThreat.breachSideS!).toBeLessThan(cannonThreat.breachFrontS!);

    // Beam weapon deals 1/5th damage against armor and full damage against internals (Doc 49 CC.3)
    const laserTank = {
      ...tank,
      components: tank.components.map((c) =>
        c.roleKind === "weapon" ? { ...c, refId: "tacsim.weapon.laser_mk1" } : c,
      ),
    };
    const laserDuel = simulateUnitDuel(laserTank, {
      targetPresetId: "line_tank",
      rangeM: 600,
      targetFacet: "front",
    });
    expect(laserDuel.weapons[0]?.delivery).toBe("beam");
    expect(laserDuel.totalArmorEffectiveDps).toBeCloseTo(
      laserDuel.totalEffectiveDps * BEAM_ARMOR_MULTIPLIER,
      1,
    );

    // 4-round missile rack (120s endurance) runs dry against a Heavy Tank at 2500m
    const missileTank = {
      ...tank,
      components: tank.components.map((c) =>
        c.roleKind === "weapon" ? { ...c, refId: "tacsim.weapon.missile_lr" } : c,
      ),
    };
    const missileDuel = simulateUnitDuel(missileTank, {
      targetPresetId: "heavy_mk1",
      rangeM: 2500,
      targetFacet: "front",
    });
    expect(missileDuel.weapons[0]?.ammoEnduranceS).toBe(120);
    expect(missileDuel.runsDryBeforeKill).toBe(true);
    // B-391: guns that run dry first make no kill, and so no win.
    expect(missileDuel.timeToKillS).toBeNull();

    // B-391: past the heat ceiling only the gun that makes heat is held back.
    const cannon = tank.components.find((c) => c.roleKind === "weapon")!;
    const mixed = {
      ...tank,
      heatMax: 60,
      heatDissipationPerS: 0,
      components: [...tank.components, { ...cannon, id: "laser", refId: "tacsim.weapon.laser_mk1" }],
    };
    const opts = { targetPresetId: "line_tank", rangeM: 600, targetFacet: "front" as const };
    const mixedHot = simulateUnitDuel(mixed, opts);
    const mixedCool = simulateUnitDuel({ ...mixed, heatDissipationPerS: 100 }, opts);
    expect(mixedHot.overheatTimeS).toBeLessThan(mixedCool.timeToKillS!);
    expect(mixedHot.timeToKillS!).toBeGreaterThan(mixedCool.timeToKillS!);
    expect(mixedHot.timeToKillS!).toBeLessThan(simulateUnitDuel(tank, opts).timeToKillS!);

    // A hot laser fires at full rate to the ceiling, then only as fast as it sheds heat.
    const hot = { ...laserTank, heatMax: 60, heatDissipationPerS: 1 };
    const hotDuel = simulateUnitDuel(hot, { targetPresetId: "line_tank", rangeM: 600, targetFacet: "front" });
    const coolDuel = simulateUnitDuel(
      { ...hot, heatDissipationPerS: 100 },
      { targetPresetId: "line_tank", rangeM: 600, targetFacet: "front" },
    );
    const made = hotDuel.netHeatPerSec + 1;
    expect(hotDuel.overheatTimeS).toBeLessThan(coolDuel.timeToKillS!);
    expect(hotDuel.timeToKillS!).toBeCloseTo(
      hotDuel.overheatTimeS! + (coolDuel.timeToKillS! - hotDuel.overheatTimeS!) * made,
      0,
    );
  });

  it("scores a new gun from its own pack, counts heat once a pull, and leaves an unknown gun out", () => {
    const tankDraft = buildNewUnitDraft({
      slug: "burst_laser_tank",
      label: "Burst Laser Tank",
      archetype: "line_tank",
    });
    const tank = extractUnitShipModel(tankDraft.primary.doc)!;
    const customTank = {
      ...tank,
      components: tank.components.map((c) =>
        c.roleKind === "weapon" ? { ...c, refId: "tacsim.weapon.pulse_burst_mk2" } : c,
      ),
    };
    const opts = { targetPresetId: "line_tank", rangeM: 600, targetFacet: "front" as const };

    const unknown = simulateUnitDuel(customTank, opts);
    expect(unknown.weapons[0]?.simulated).toBe(false);
    expect(unknown.weapons[0]?.rawDps).toBe(0);
    expect(unknown.timeToKillS).toBeNull();

    const gunPack: JsonValue = {
      manifest: { id: "tacsim.pack.pulse_burst_mk2", version: 1 },
      entries: {
        "tacsim.weapon.pulse_burst_mk2": {
          kind: "weapon",
          def: {
            label: "Mk2 Burst Laser",
            delivery: "beam",
            cycle_ms: 5000,
            burst_rounds: 3,
            heat_per_shot: 10,
            ammunition: "tacsim.ammunition.burst_cell",
            bands: [
              { max_range_cm: 50000, dispersion_mrad: 2 },
              { max_range_cm: 100000, dispersion_mrad: 40 },
              { max_range_cm: 200000, dispersion_mrad: 4 },
            ],
          },
        },
      },
    };
    const ammoPack: JsonValue = {
      manifest: { id: "tacsim.pack.burst_cell", version: 1 },
      entries: {
        "tacsim.ammunition.burst_cell": {
          kind: "ammunition",
          def: { label: "Burst cell", damage: 50, penetration_class: "beam", count_per_load: 300 },
        },
      },
    };
    // A gun whose ammunition no pack holds has no damage figure, so it is not simulated either.
    expect(
      simulateUnitDuel(customTank, { ...opts, guns: layGunCatalog([gunPack]) }).weapons[0]?.simulated,
    ).toBe(false);

    const guns = layGunCatalog([gunPack, ammoPack]);
    const res = simulateUnitDuel(customTank, { ...opts, guns });
    expect(res.weapons[0]?.simulated).toBe(true);
    expect(res.weapons[0]?.label).toBe("Mk2 Burst Laser");
    expect(res.weapons[0]?.rawDps).toBe(30);
    // `arena/heat.rs` adds heat_per_shot once a pull: 10 every 5 s, not 3 times that.
    expect(res.weapons[0]?.heatPerSec).toBe(2);
    // Each band counts, not only the first and the last.
    expect(res.weapons[0]!.hitProbPct).toBeLessThan(
      simulateUnitDuel(customTank, { ...opts, rangeM: 1500, guns }).weapons[0]!.hitProbPct,
    );

    // Out-of-range laser must not trigger overheating or add firing heat
    const outOfRange = simulateUnitDuel(customTank, { ...opts, rangeM: 3500, guns });
    expect(outOfRange.weapons[0]?.inRange).toBe(false);
    expect(outOfRange.overheatTimeS).toBeNull();
    expect(outOfRange.thermalStatus).toContain("Cold");
  });

  it("scores a shipped gun with its staged edit", () => {
    const lt = buildBenchmarkOpponentModel("line_tank");
    const cannon = JSON.parse(
      fs.readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/weapons/cannon_105.json"), "utf8"),
    ) as { entries: Record<string, { def: Record<string, unknown> }> };
    cannon.entries["tacsim.weapon.cannon_105"]!.def.cycle_ms = 7500;
    const opts = { targetPresetId: "heavy_mk1", rangeM: 1000, targetFacet: "front" as const };
    const shipped = simulateUnitDuel(lt, opts).weapons[0]!;
    const edited = simulateUnitDuel(lt, {
      ...opts,
      guns: layGunCatalog([cannon as unknown as JsonValue]),
    }).weapons[0]!;
    expect(shipped.rawDps).toBe(8);
    expect(edited.rawDps).toBe(16);
  });

  it("reads each benchmark opponent from its shipped unit pack", () => {
    for (const { id, label } of DUEL_TARGET_PRESETS) {
      const doc = JSON.parse(
        fs.readFileSync(path.resolve(process.cwd(), `../crates/tacsim/content/units/${id}.json`), "utf8"),
      ) as JsonValue;
      const shipped = extractUnitShipModel(doc)!;
      expect(buildBenchmarkOpponentModel(id), id).toEqual(shipped);
      expect(label).toBe(shipped.label);
    }
    const lt = buildBenchmarkOpponentModel("line_tank");
    expect(lt.totalArmor).toBe(2320);
    expect(lt.totalInternals).toBe(670);
  });

  it("evaluates 6-hull benchmark matchup matrix and runs N-way fleet round-robin tournament", () => {
    const lt = buildBenchmarkOpponentModel("line_tank");
    const hv = buildBenchmarkOpponentModel("heavy_mk1");
    const sc = buildBenchmarkOpponentModel("scout_mk1");
    const bp = buildBenchmarkOpponentModel("biped_mk1");
    const dray = buildBenchmarkOpponentModel("dray");

    const ltBench = evaluateUnitAgainstBenchmarks(lt, { rangeM: 1000, targetFacet: "front" });
    const hvBench = evaluateUnitAgainstBenchmarks(hv, { rangeM: 1000, targetFacet: "front" });
    const drayBench = evaluateUnitAgainstBenchmarks(dray, { rangeM: 1000, targetFacet: "front" });
    const tourney = runFleetRoundRobinTournament([lt, hv, sc, bp], {
      rangeM: 1000,
      targetFacet: "front",
    });

    expect(ltBench.rows).toHaveLength(6);
    expect(ltBench.rows.find((r) => r.opponentId === "line_tank")?.outcome).toBe("draw");
    expect(drayBench.metaVerdict).toBe("unarmed");
    expect(hvBench.winRatePct).toBeGreaterThanOrEqual(ltBench.winRatePct);
    expect(tourney.matchCount).toBe(6);
    expect(tourney.standings).toHaveLength(4);
    expect(tourney.standings[0]?.unitId).toBe("tacsim.unit.heavy_mk1");
    expect(ltBench.winRatePct).toBe(75);
    expect(hvBench.metaVerdict).toBe("overtuned");
  });

  it("builds multi-range counter-pick matrix across all 6 benchmark hulls and optimal bands (PR 255)", () => {
    const lt = buildBenchmarkOpponentModel("line_tank");
    const hv = buildBenchmarkOpponentModel("heavy_mk1");
    const dray = buildBenchmarkOpponentModel("dray");

    const ltMat = buildUnitCounterPickMatrix(lt, { targetFacet: "front" });
    const hvMat = buildUnitCounterPickMatrix(hv, { targetFacet: "front" });
    const drayMat = buildUnitCounterPickMatrix(dray, { targetFacet: "front" });

    expect(ltMat.totalOpponents).toBe(6);
    expect(ltMat.rangesTested).toEqual([250, 500, 1000, 1500, 2000]);
    expect(ltMat.rows).toHaveLength(6);
    expect(ltMat.markdown).toContain("### Multi-Range Counter-Pick Matrix (front facet)");
    expect(hvMat.bandWinRatePct).toBeGreaterThanOrEqual(ltMat.bandWinRatePct);
    expect(drayMat.tacticalProfile).toBe("unarmed");
    expect(drayMat.preferredRangeM).toBe(0);
  });
});
