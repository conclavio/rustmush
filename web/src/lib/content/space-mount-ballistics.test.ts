import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeSpaceMountBallistics,
  normalizeSpaceMountBounds,
} from "./space-mount-ballistics";

describe("analyzeSpaceMountBallistics & normalizeSpaceMountBounds", () => {
  it("computes laser half-distance falloff, flags cycle & range violations, and repairs them", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1, kind: "rules_definition" },
      entries: {
        turret_laser: {
          kind: "space_mount",
          def: {
            label: "Dual-mode turret laser",
            family: {
              laser: {
                base_damage: 30,
                falloff_half_m: 25000,
                max_range_m: 100000,
                defence_range_m: 120000,
                heat_per_shot_permille: 140,
                modes: {
                  offence: { cycle_ms: 2000 },
                  defence: { cycle_ms: 4000 },
                },
              },
            },
          },
        },
      },
    };

    const laserDef = (doc as Record<string, Record<string, Record<string, JsonValue>>>).entries?.turret_laser?.def ?? null;
    const rep = analyzeSpaceMountBallistics(laserDef);
    expect(rep.familyKind).toBe("laser");
    expect(rep.envelope.find((p) => p.rangeKm === 25)?.numericValue).toBe(15);
    expect(rep.findings.some((f) => f.code === "DEFENSE_EXCEEDS_MAX_RANGE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "LASER_CYCLE_UNDER_FLOOR")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeSpaceMountBounds(doc, "turret_laser");
    expect(fixedCount).toBe(2);
    const afterDef = (fixed as Record<string, Record<string, Record<string, JsonValue>>>).entries?.turret_laser?.def ?? null;
    const after = analyzeSpaceMountBallistics(afterDef);
    expect(after.errorCount).toBe(0);
    expect(after.sustainedDpm).toBe(360);
  });

  it("computes torpedo flight times, spinal dodge windows, and point-defense intercept speed", () => {
    const tubes = analyzeSpaceMountBallistics({
      label: "Twin torpedo tubes",
      family: {
        tubes: { salvo: 2, reload_ms: 8000, accel_mps2: 250, dv_mps: 12000, warhead_damage: 180 },
      },
    });
    expect(tubes.salvoDamage).toBe(360);
    expect(tubes.accelG).toBe(25.5);
    expect(tubes.envelope).toHaveLength(3);

    const pd = analyzeSpaceMountBallistics({
      label: "Point-defense rotary",
      family: {
        point_defence: { envelope_m: 4000, burst_rounds: 50, cycle_ms: 500, damage_per_burst: 50 },
      },
    });
    expect(pd.burstsToKillTorpedo).toBe(2);
    expect(pd.killTimeS).toBe(1);
    expect(pd.maxInterceptSpeedMps).toBe(4000);
  });
});
