import { describe, expect, it } from "vitest";
import {
  BEAM_ARMOR_MULTIPLIER,
  buildBenchmarkOpponentModel,
  buildUnitCounterPickMatrix,
  evaluateUnitAgainstBenchmarks,
  facetArmorForUnit,
  runFleetRoundRobinTournament,
  simulateSpaceTorpedoScreen,
  simulateUnitDuel,
  WEAPON_PRESETS,
} from "./combat-duel-sim";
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
    expect(WEAPON_PRESETS["tacsim.weapon.cannon_105"]?.damagePerHit).toBe(120);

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
  });

  it("scales burst heat by burstRounds and supports custom weapon overrides", () => {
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
    const res = simulateUnitDuel(customTank, {
      targetPresetId: "line_tank",
      rangeM: 600,
      targetFacet: "front",
      weaponOverrides: {
        "tacsim.weapon.pulse_burst_mk2": {
          label: "Mk2 Burst Laser",
          delivery: "beam",
          cycleMs: 5000,
          burstRounds: 3,
          damagePerHit: 50,
          heatPerShot: 10,
          countPerLoad: 300,
        },
      },
    });
    // 3 burst rounds * 10 heat / 5s = 6.0 heat/sec (previously understated as 2.0 heat/sec)
    expect(res.weapons[0]?.label).toBe("Mk2 Burst Laser");
    expect(res.weapons[0]?.heatPerSec).toBe(6);

    // Out-of-range laser must not trigger overheating or add firing heat
    const outOfRange = simulateUnitDuel(customTank, {
      targetPresetId: "line_tank",
      rangeM: 3500,
      targetFacet: "front",
      weaponOverrides: {
        "tacsim.weapon.pulse_burst_mk2": {
          label: "Mk2 Burst Laser",
          delivery: "beam",
          cycleMs: 5000,
          burstRounds: 3,
          damagePerHit: 50,
          heatPerShot: 10,
          maxRangeM: 2000,
        },
      },
    });
    expect(outOfRange.weapons[0]?.inRange).toBe(false);
    expect(outOfRange.overheatTimeS).toBeNull();
    expect(outOfRange.thermalStatus).toContain("Cold");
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
    expect(tourney.standings[0]?.unitId).toBe("heavy_mk1");
    expect(ltBench.winRatePct).toBe(58);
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
