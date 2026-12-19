import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeSpaceFit,
  balanceSpaceFitRcsDamping,
  flipDualModeLaserPosture,
  repairSpaceFit,
} from "./space-fit-audit";

const SAMPLE_SPACE_FITS: JsonValue = {
  manifest: { id: "tacsim.pack.space_fits", version: 1, kind: "rules_definition", requires: [] },
  entries: {
    "tacsim.space_fit.dray": {
      kind: "space_fit",
      def: {
        label: "Dray bulk hauler",
        unit: "tacsim.unit.dray",
        decoys: 4,
        rcs: {
          trans_dv_mmps_per_frame: 40,
          attitude_rate_mdeg_s_per_frame: 200,
          roll_rate_mdeg_s_per_frame: 240,
          damp_trans_mmps_per_frame: 4,
          damp_attitude_mdeg_s_per_frame: 20,
          damp_roll_mdeg_s_per_frame: 120,
        },
        mounts: [
          { id: "laser_1", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
          { id: "pdc_1", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
          { id: "pdc_2", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
        ],
      },
    },
  },
};

describe("space-fit-audit", () => {
  it("evaluates salvo screen rating, flags unbalanced RCS damping, balances damping, and flips laser posture", () => {
    const def = (
      SAMPLE_SPACE_FITS as { entries: Record<string, { def: JsonValue }> }
    ).entries["tacsim.space_fit.dray"]!.def;

    const rep = analyzeSpaceFit(def);
    expect(rep.screenRating).toBe("hauler");
    expect(rep.screenCapacity).toBe(1.0);
    expect(rep.pdcBurstEnduranceS).toBe(40);
    expect(rep.rcsBalanced).toBe(false);
    expect(rep.findings.some((f) => f.code === "RCS_DAMPING_UNBALANCED")).toBe(true);

    const balanced = balanceSpaceFitRcsDamping(SAMPLE_SPACE_FITS, "tacsim.space_fit.dray");
    const upgraded = flipDualModeLaserPosture(balanced, "tacsim.space_fit.dray", "defence");
    const afterDef = (
      upgraded as { entries: Record<string, { def: JsonValue }> }
    ).entries["tacsim.space_fit.dray"]!.def;

    const clean = analyzeSpaceFit(afterDef);
    expect(clean.rcsBalanced).toBe(true);
    expect(clean.transDampPct).toBe(50);
    expect(clean.screenRating).toBe("warship");
    expect(clean.screenCapacity).toBe(2.0);
    expect(clean.readinessScore).toBe(100);
  });

  it("flags invalid laser mode, empty kinetic magazines, non-positive RCS rates, and heals in one click", () => {
    const broken: JsonValue = {
      manifest: { id: "tacsim.pack.space_fits", version: 1, kind: "rules_definition", requires: [] },
      entries: {
        "tacsim.space_fit.corvette": {
          kind: "space_fit",
          def: {
            label: "Broken Corvette",
            unit: "tacsim.unit.corvette",
            decoys: 0,
            rcs: {
              trans_dv_mmps_per_frame: 0,
              attitude_rate_mdeg_s_per_frame: 200,
              roll_rate_mdeg_s_per_frame: 240,
              damp_trans_mmps_per_frame: 0,
              damp_attitude_mdeg_s_per_frame: 10,
              damp_roll_mdeg_s_per_frame: 120,
              kg_per_pulse_batch: 0,
            },
            mounts: [
              { id: "laser_1", mount: "tacsim.space_mount.turret_laser", modes: ["defence"], mode: "offence" },
              { id: "laser_1", mount: "tacsim.space_mount.rotary_pd", magazine: 0 },
              { id: "tubes_1", mount: "tacsim.space_mount.twin_tubes", magazine: 0 },
              { id: "spinal_1", mount: "tacsim.space_mount.spinal_gun", magazine: 0 },
            ],
          },
        },
      },
    };

    const defBefore = (broken as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.space_fit.corvette"]!.def;
    const before = analyzeSpaceFit(defBefore);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("DUPLICATE_MOUNT_ID")).toBe(true);
    expect(codes.has("INVALID_LASER_MODE")).toBe(true);
    expect(codes.has("EMPTY_WEAPON_MAGAZINE")).toBe(true);
    expect(codes.has("NON_POSITIVE_RCS_RATE")).toBe(true);
    expect(codes.has("NO_DECOYS")).toBe(true);
    expect(before.torpedoTubes).toBe(1);
    expect(before.spinalGuns).toBe(1);

    const { doc: healed, fixedCount } = repairSpaceFit(broken, "tacsim.space_fit.corvette");
    expect(fixedCount).toBeGreaterThanOrEqual(7);
    const defAfter = (healed as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.space_fit.corvette"]!.def;
    const after = analyzeSpaceFit(defAfter);
    expect(after.findings).toEqual([]);
    expect(after.readinessScore).toBe(100);
  });

  it("skips single-mode lasers when flipping dual-mode posture and repairs non-positive RCS rates in balanceSpaceFitRcsDamping", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.space_fits", version: 1 },
      entries: {
        "tacsim.space_fit.mixed": {
          kind: "space_fit",
          def: {
            label: "Mixed Lasers",
            decoys: 4,
            rcs: {
              trans_dv_mmps_per_frame: 0,
              attitude_rate_mdeg_s_per_frame: 200,
              roll_rate_mdeg_s_per_frame: 240,
              damp_trans_mmps_per_frame: 0,
              damp_attitude_mdeg_s_per_frame: 100,
              damp_roll_mdeg_s_per_frame: 120,
            },
            mounts: [
              { id: "off_only", mount: "tacsim.space_mount.turret_laser", modes: ["offence"], mode: "offence" },
              { id: "dual_laser", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
              { id: "pdc_1", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
              { id: "pdc_2", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
            ],
          },
        },
      },
    };

    const balanced = balanceSpaceFitRcsDamping(doc, "tacsim.space_fit.mixed");
    const flipped = flipDualModeLaserPosture(balanced, "tacsim.space_fit.mixed", "defence");
    const afterDef = (flipped as { entries: Record<string, { def: { mounts: Array<{ id: string; mode: string }> } }> })
      .entries["tacsim.space_fit.mixed"]!.def;
    expect(afterDef.mounts[0]!.mode).toBe("offence");
    expect(afterDef.mounts[1]!.mode).toBe("defence");

    const rep = analyzeSpaceFit(afterDef as unknown as JsonValue);
    expect(rep.rcsBalanced).toBe(true);
    expect(rep.findings).toEqual([]);
    expect(rep.readinessScore).toBe(100);
  });
});
