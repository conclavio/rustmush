import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeShipFlightReadiness,
  analyzeShipMissionEnvelope,
  auditShipLogisticsRail,
  autoSizeShipForMission,
  healShipFlightLogistics,
  planMultiLegShipMission,
  repairShipLogisticsRail,
} from "./ship-logistics-rail-audit";

describe("auditShipLogisticsRail & repairShipLogisticsRail", () => {
  it("passes shipped Dray-class logistics, clears Ceres/Vesta/Phobos, and computes corridor crossings", () => {
    const dray: JsonValue = {
      manifest: { id: "tacsim.pack.dray", version: 5 },
      entries: {
        "tacsim.unit.dray": {
          kind: "unit",
          def: {
            label: "Dray-class bulk hauler",
            class: "hauler",
            logistics: {
              dry_mass_t: 240,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
                provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 480 } },
              },
              berths: 2,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 181000,
              drive: {
                class: "coast_hauler",
                law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } },
              },
            },
          },
        },
      },
    };

    const rep = auditShipLogisticsRail(dray);
    expect(rep.hasLogistics).toBe(true);
    expect(rep.hasFlipDrive).toBe(true);
    expect(rep.payloadFloorKg).toBe(180680);
    expect(rep.payloadHeadroomKg).toBe(320);
    expect(rep.clearedBodyCount).toBe(3); // Phobos, Vesta, Ceres
    expect(rep.provisionsCrewDays).toBe(60);
    expect(rep.crossings.length).toBe(4);
    expect(rep.errorCount).toBe(0);
    expect(rep.warningCount).toBe(0);
    expect(rep.railHealthScore).toBe(100);
    expect(repairShipLogisticsRail(dray).fixedCount).toBe(0);
  });

  it("flags payload rail below stowage floor and invalid drive/berth bounds, then repairs in one click", () => {
    const broken: JsonValue = {
      manifest: { id: "tacsim.pack.custom_hauler", version: 1 },
      entries: {
        "tacsim.unit.custom_hauler": {
          kind: "unit",
          def: {
            label: "Overloaded Hauler",
            class: "hauler",
            logistics: {
              dry_mass_t: 200,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 150000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
                provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 480 } },
              },
              berths: 0,
              occupant_allowance_kg: 0,
              payload_ceiling_kg: 181000,
              drive: {
                class: "coast_hauler",
                law: { flip: { accel_mg: 0, exhaust_kms: 0, landing_accel_mg: 0 } },
              },
            },
          },
        },
      },
    };

    const before = auditShipLogisticsRail(broken);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("PAYLOAD_BELOW_STOWAGE_FLOOR")).toBe(true);
    expect(codes.has("INVALID_BERTH_COUNT")).toBe(true);
    expect(codes.has("INVALID_OCCUPANT_ALLOWANCE")).toBe(true);
    expect(codes.has("INVALID_DRIVE_PARAMS")).toBe(true);

    const { doc: fixed, fixedCount } = repairShipLogisticsRail(broken);
    expect(fixedCount).toBeGreaterThanOrEqual(5);

    const after = auditShipLogisticsRail(fixed);
    expect(after.errorCount).toBe(0);
    expect(after.payloadCeilingKg).toBeGreaterThanOrEqual(after.payloadFloorKg);
    expect(after.berths).toBe(1);
    expect(after.effectiveLandingMg).toBe(50);
  });

  it("matches stow.provisions and stow.ore bays by accepts tag even under custom locker/hopper keys", () => {
    const prospector: JsonValue = {
      manifest: { id: "tacsim.pack.custom_prospector", version: 1 },
      entries: {
        "tacsim.unit.custom_prospector": {
          kind: "unit",
          def: {
            label: "Prospector Tender",
            class: "hauler",
            logistics: {
              dry_mass_t: 120,
              stowage: {
                hopper: { accepts: ["stow.ore"], limits: { "si.mass_kg": 12000 } },
                tank: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 40000 } },
                locker: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 240 } },
              },
              berths: 2,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 53000,
              drive: {
                class: "coast_hauler",
                law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } },
              },
            },
          },
        },
      },
    };

    const rep = auditShipLogisticsRail(prospector);
    // 240 kg / (2 berths * 4 kg/day) = 30 days
    expect(rep.provisionsCrewDays).toBe(30);
    expect(rep.crossings.length).toBe(4);
    expect(rep.crossings[0]!.withinTank).toBe(true);
    expect(rep.errorCount).toBe(0);
  });

  it("repairs payload_ceiling_kg even when occupant_allowance_kg is omitted and counts stow.general cargo bays", () => {
    const omittedOcc: JsonValue = {
      manifest: { id: "tacsim.pack.omitted_occ", version: 1 },
      entries: {
        "tacsim.unit.omitted_occ": {
          kind: "unit",
          def: {
            label: "General Freighter",
            class: "hauler",
            logistics: {
              dry_mass_t: 120,
              stowage: {
                hold: { accepts: ["stow.general"], limits: { "si.mass_kg": 50000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 40000 } },
              },
              berths: 2,
              payload_ceiling_kg: 80000,
              drive: { class: "coast_hauler", law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } } },
            },
          },
        },
      },
    };

    const { doc: fixed, fixedCount } = repairShipLogisticsRail(omittedOcc);
    expect(fixedCount).toBe(1);
    const after = auditShipLogisticsRail(fixed);
    expect(after.errorCount).toBe(0);
    expect(after.payloadCeilingKg).toBe(91000);
    // Final mass includes 50t stow.general hold (120 + 50 = 170t), not just dry 120t
    expect(after.crossings[0]!.burnTonnes).toBeGreaterThan(2.5);
  });

  it("analyzes mission delta-V tradeoff curve and synthesizes missing propellant/provisions bays in one click", () => {
    const bareShip: JsonValue = {
      manifest: { id: "tacsim.pack.bare_tug", version: 1 },
      entries: {
        "tacsim.unit.bare_tug": {
          kind: "unit",
          def: {
            label: "Bare Belt Tug",
            class: "hauler",
            logistics: {
              dry_mass_t: 150,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 40000, "si.volume_l": 40000 } },
              },
              berths: 2,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 41000,
              drive: { class: "coast_hauler", law: { flip: { accel_mg: 500, exhaust_kms: 15000, landing_accel_mg: 50 } } },
            },
          },
        },
      },
    };
    const before = analyzeShipMissionEnvelope(bareShip, "belt_local");
    expect(before.hasMissionProfile).toBe(true);
    expect(before.fullLoadDeltaVKms).toBe(0);
    expect(before.meetsTargetMission).toBe(false);

    const sized = autoSizeShipForMission(bareShip, "belt_local");
    expect(sized.resized).toBe(true);
    expect(sized.nextPropellantT).toBeGreaterThan(0);
    expect(sized.nextProvisionsKg).toBeGreaterThanOrEqual(100);
    expect(auditShipLogisticsRail(sized.doc).errorCount).toBe(0);

    const after = analyzeShipMissionEnvelope(sized.doc, "belt_local");
    expect(after.meetsTargetMission).toBe(true);
    expect(after.unladenMaxRangeAu).toBeGreaterThan(after.fullLoadMaxRangeAu);
    expect(autoSizeShipForMission(sized.doc, "belt_local").resized).toBe(false);
  });

  it("scores all 6 shipped ship hulls at 100% and leaves a hull with no drive alone", () => {
    const shippedShips = [
      "dray.json",
      "dray_p.json",
      "corvette.json",
      "raider_heavy.json",
      "halcyon.json",
      "tycho_lifter.json",
    ];
    for (const file of shippedShips) {
      const p = path.resolve(__dirname, "../../../../crates/tacsim/content/units", file);
      const doc = JSON.parse(readFileSync(p, "utf-8")) as JsonValue;
      const rep = analyzeShipFlightReadiness(doc, "inner_corridor");
      expect(rep.hasLogistics).toBe(true);
      expect(rep.totalErrors).toBe(0);
      expect(rep.totalWarnings).toBe(0);
      expect(rep.readinessScore).toBe(100);
      expect(rep.grade).toBe("A");
      expect(rep.readyForFlight).toBe(true);
      expect(healShipFlightLogistics(doc, "inner_corridor").changed).toBe(false);
    }

    const noDriveShip: JsonValue = {
      manifest: { id: "tacsim.pack.driveless", version: 1 },
      entries: {
        "tacsim.unit.driveless": {
          kind: "unit",
          def: {
            label: "Driveless Barge",
            class: "hauler",
            logistics: {
              dry_mass_t: 200,
              berths: 2,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 50000,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 40000 } },
              },
            },
          },
        },
      },
    };
    const before = analyzeShipFlightReadiness(noDriveShip, "inner_corridor");
    expect(before.missingDriveLaw).toBe(false);
    expect(before.totalErrors).toBe(0);
    const heal = healShipFlightLogistics(noDriveShip, "inner_corridor");
    expect(heal.changed).toBe(false);
    expect(heal.doc).toBe(noDriveShip);
  });

  it("asks for a law on a drive that has none, and accepts a coast drive as it is", () => {
    const withLaw = (law: JsonValue): JsonValue => ({
      manifest: { id: "tacsim.pack.coaster", version: 1 },
      entries: {
        "tacsim.unit.coaster": {
          kind: "unit",
          def: {
            label: "Coaster",
            class: "hauler",
            logistics: {
              dry_mass_t: 200,
              berths: 2,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 50000,
              stowage: {},
              drive: { class: "coast_hauler", law },
            },
          },
        },
      },
    });
    const lawless = withLaw({});
    expect(analyzeShipFlightReadiness(lawless, "inner_corridor").missingDriveLaw).toBe(true);
    expect(healShipFlightLogistics(lawless, "inner_corridor").doc).toBe(lawless);
    const coast = withLaw({ coast: { transit_days: 40 } });
    const report = analyzeShipFlightReadiness(coast, "inner_corridor");
    expect(report.missingDriveLaw).toBe(false);
    expect(report.totalErrors).toBe(0);
    expect(healShipFlightLogistics(coast, "inner_corridor").doc).toBe(coast);
  });

  it("clamps berths to 1..16 and keeps the interior's berth slot in step", () => {
    const ship = (berths: number): JsonValue => ({
      manifest: { id: "tacsim.pack.liner", version: 1 },
      entries: {
        "tacsim.unit.liner": {
          kind: "unit",
          def: {
            label: "Liner",
            class: "hauler",
            logistics: { dry_mass_t: 200, berths, occupant_allowance_kg: 100, payload_ceiling_kg: 50000, stowage: {} },
            interior: { berths_slot: { room: "bunks", maximum_items: 2 }, rooms: [], exits: [] },
          },
        },
      },
    });
    expect(auditShipLogisticsRail(ship(40)).findings.map((f) => f.code)).toContain("INVALID_BERTH_COUNT");
    const { doc } = repairShipLogisticsRail(ship(40));
    const def = (doc as { entries: Record<string, { def: Record<string, Record<string, unknown>> }> }).entries[
      "tacsim.unit.liner"
    ]!.def;
    expect(def.logistics!.berths).toBe(16);
    expect(def.interior!.berths_slot).toEqual({ room: "bunks", maximum_items: 16 });
  });

  it("plans multi-leg convoy voyages with en-route refueling, gravity checks, and unrefueled return legs across shipped Dray hull", () => {
    const drayPath = path.resolve(__dirname, "../../../../crates/tacsim/content/units/dray.json");
    const drayDoc = JSON.parse(readFileSync(drayPath, "utf-8")) as JsonValue;

    const beltRun = planMultiLegShipMission(drayDoc, {
      routeId: "inner_belt_milk_run",
      cargoLoadPct: 100,
      allowPortRefuel: true,
    });
    expect(beltRun.hasMissionPlan).toBe(true);
    expect(beltRun.feasible).toBe(true);
    expect(beltRun.legs).toHaveLength(3);
    expect(beltRun.clearedLandingCount).toBe(3);
    expect(beltRun.markdownItinerary).toContain("## Multi-Leg Convoy Mission Plan");

    const noRefuel = planMultiLegShipMission(drayDoc, {
      routeId: "mars_corridor_express",
      cargoLoadPct: 100,
      allowPortRefuel: false,
    });
    expect(noRefuel.refuelStopCount).toBe(0);
    expect(noRefuel.totalRefuelTonnes).toBe(0);

    const noDrive = planMultiLegShipMission({ manifest: { id: "x", version: 1 }, entries: {} });
    expect(noDrive.hasMissionPlan).toBe(false);
    expect(noDrive.feasible).toBe(false);
    expect(noDrive.findings[0]?.code).toBe("NO_FLIP_DRIVE");
  });
});
