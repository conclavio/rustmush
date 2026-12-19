import { describe, expect, it } from "vitest";
import {
  analyzePicketCast,
  analyzeProvingScenarios,
  analyzeRaidersDoc,
  mutateRaiderUnits,
  mutateScenarioSpawn,
  updatePicketActor,
  updateRaiderParty,
} from "./encounter-studio";
import { detectComponentDocShape } from "./catalog-editor";

describe("encounter-studio (raiders, proving scenarios, picket cast)", () => {
  it("analyzes and mutates frontier raiders with ramp Chebyshev reach checks", () => {
    const doc = {
      schema: 5,
      brief: "Test raiders",
      raiders: [
        {
          id: "tacsim.raider.ahuna_skulks",
          label: "Skulk raiders",
          leader: "Varga Teodor",
          organization: "Skulk Syndicate",
          resolve_permille: 400,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Skulk Barge", cell: [28, -2], heading_mdeg: 90000, ramp: [31, -2] },
          units: [{ unit: "tacsim.unit.line_tank", name: "Skulk One", heading_mdeg: 90000 }],
          director: { presence_flights: 3, ore_kg: 1000, cooldown_ic_s: 43200, threat: 2 },
        },
      ],
    };
    expect(detectComponentDocShape(doc)).toBe("raiders_table");
    const rep = analyzeRaidersDoc(doc);
    expect(rep.parties[0]!.rampChebyshevDist).toBe(3);
    expect(rep.parties[0]!.rampValid).toBe(true);

    const badRamp = updateRaiderParty(doc, 0, { rampCell: [40, -2] });
    expect(analyzeRaidersDoc(badRamp).parties[0]!.rampValid).toBe(false);

    const added = mutateRaiderUnits(doc, 0, { type: "add", unit: "tacsim.unit.scout_mk1", name: "Skulk Two" });
    expect(analyzeRaidersDoc(added).parties[0]!.units.length).toBe(2);
  });

  it("analyzes proving scenarios engagement distance and spawn symmetry", () => {
    const doc = {
      format: 1,
      ground: "tacsim.arena.proving_ground",
      chassis: { I: "tacsim.unit.line_tank", II: "tacsim.unit.line_tank", III: "tacsim.unit.heavy_mk1" },
      scenarios: [
        { name: "duel", mode: "skirmish", red: [[100, 97]], blue: [[150, 97]] },
      ],
    };
    expect(detectComponentDocShape(doc)).toBe("proving_scenarios");
    const rep = analyzeProvingScenarios(doc);
    expect(rep.scenarios[0]!.engagementDistanceM).toBe(500);
    expect(rep.scenarios[0]!.symmetryDelta).toBe(0);

    const uneven = mutateScenarioSpawn(doc, 0, "red", { type: "add", cell: [101, 97] });
    const rep2 = analyzeProvingScenarios(uneven);
    expect(rep2.scenarios[0]!.red.length).toBe(2);
    expect(rep2.warnings.length).toBe(1);
  });

  it("analyzes space picket cast orbital closest approach and validates 64-hex digests", () => {
    const doc = {
      corvette: {
        commander: "Customs Picket Commander",
        organization: "Republic Customs",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette",
        doctrine: "kirkwood_picket",
        doctrine_sha256: "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e",
        pos_m: [-6000, 400, 0],
        vel_mmps: [13800, 0, 0],
      },
      raider: {
        commander: "Kaelen Vane",
        organization: "Kirkwood Corsairs",
        hull_name: "Belt Raider",
        unit: "tacsim.unit.raider_heavy",
        overlay: "tacsim.unit.raider_heavy",
        doctrine: "belt_raider",
        doctrine_sha256: "47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4",
        pos_m: [120000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      interdictor: {
        commander: "Interdictor",
        organization: null,
        hull_name: "Interdictor",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette_interdictor",
        doctrine: "interdictor_patrol",
        doctrine_sha256: "dce6882f4a92a7f69aab1cee83a314e9bcbb458a46e43d94eb0d87d052256eda",
        pos_m: [18000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      drone: {
        doctrine: "drone_mining",
        doctrine_sha256: "f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04",
      },
    };
    expect(detectComponentDocShape(doc)).toBe("picket_cast");
    const rep = analyzePicketCast(doc);
    expect(rep.warnings).toEqual([]);
    expect(rep.intercept).not.toBeNull();
    expect(rep.intercept!.closingSpeedMs).toBeGreaterThan(30);
    expect(rep.intercept!.closestApproachKm).toBeLessThan(1);

    const bad = updatePicketActor(doc, "corvette", { doctrine_sha256: "bad" });
    expect(analyzePicketCast(bad).warnings.length).toBe(1);
  });
});
