import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeSpaceFit,
  balanceSpaceFitRcsDamping,
  flipDualModeLaserPosture,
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
});
