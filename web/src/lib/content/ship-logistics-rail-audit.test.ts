import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  auditShipLogisticsRail,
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
    expect(rep.provisionsCrewDays).toBe(120);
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
});
