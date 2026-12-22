import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeSpaceMountBallistics,
  analyzeSpaceMountPackReadiness,
  healSpaceMountPack,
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
    // The loader bounds the two reaches each on its own, so this one is advice.
    expect(rep.findings.find((f) => f.code === "DEFENSE_EXCEEDS_MAX_RANGE")?.severity).toBe("warn");
    expect(rep.findings.some((f) => f.code === "LASER_CYCLE_UNDER_FLOOR")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeSpaceMountBounds(doc, "turret_laser");
    expect(fixedCount).toBe(1);
    const afterDef = (fixed as Record<string, Record<string, Record<string, JsonValue>>>).entries?.turret_laser?.def ?? null;
    const after = analyzeSpaceMountBallistics(afterDef);
    expect(after.errorCount).toBe(0);
    expect(after.sustainedDpm).toBe(360);
    expect(
      (afterDef as { family: { laser: Record<string, unknown> } }).family.laser.defence_range_m,
    ).toBe(120000);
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

  it("repairs tubes and spinal floors and deduplicates 100 km spinal envelope probes", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1 },
      entries: {
        fast_tubes: {
          kind: "space_mount",
          def: {
            label: "Fast Tubes",
            family: { tubes: { salvo: 0, reload_ms: 1500, accel_mps2: 200, dv_mps: 2000, warhead_damage: 0 } },
          },
        },
        slow_spinal: {
          kind: "space_mount",
          def: {
            label: "Slow Spinal",
            family: { spinal: { muzzle_mps: 2500, max_range_m: 100000, round_damage: 0, heat_per_shot_permille: 200, cycle_ms: 2000 } },
          },
        },
      },
    };

    const spinalBefore = analyzeSpaceMountBallistics(
      (doc as Record<string, Record<string, Record<string, JsonValue>>>).entries!.slow_spinal!.def!,
    );
    expect(spinalBefore.envelope.map((e) => e.rangeKm)).toEqual([50, 100]);

    const tFix = normalizeSpaceMountBounds(doc, "fast_tubes");
    expect(tFix.fixedCount).toBe(3);
    const tDef = (tFix.doc as Record<string, Record<string, Record<string, JsonValue>>>).entries!.fast_tubes!.def!;
    expect(analyzeSpaceMountBallistics(tDef).errorCount).toBe(0);
    expect((tDef as { family: { tubes: { dv_mps: number } } }).family.tubes.dv_mps).toBe(2000);

    const sFix = normalizeSpaceMountBounds(tFix.doc, "slow_spinal");
    expect(sFix.fixedCount).toBe(2);
    const sDef = (sFix.doc as Record<string, Record<string, Record<string, JsonValue>>>).entries!.slow_spinal!.def!;
    expect(analyzeSpaceMountBallistics(sDef).errorCount).toBe(0);
    expect((sDef as { family: { spinal: { muzzle_mps: number } } }).family.spinal.muzzle_mps).toBe(2500);
  });

  it("handles corrupt non-numeric fields safely, repairs them, and preserves healthy doc reference", () => {
    const corrupt: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1 },
      entries: {
        bad_pd: {
          kind: "space_mount",
          def: {
            label: "Corrupt PD",
            family: {
              point_defence: {
                envelope_m: "bad",
                damage_per_burst: "bad",
                cycle_ms: "bad",
              },
            },
          },
        },
      },
    };
    const beforeDef = (corrupt as Record<string, Record<string, Record<string, JsonValue>>>).entries!.bad_pd!.def!;
    const before = analyzeSpaceMountBallistics(beforeDef);
    expect(Number.isFinite(before.sustainedDpm)).toBe(true);
    expect(Number.isFinite(before.maxRangeKm)).toBe(true);

    const fixed = normalizeSpaceMountBounds(corrupt, "bad_pd");
    expect(fixed.fixedCount).toBe(3);
    const noop = normalizeSpaceMountBounds(fixed.doc, "bad_pd");
    expect(noop.fixedCount).toBe(0);
    expect(noop.doc).toBe(fixed.doc);
  });

  it("scores the real shipped space/mounts.json at 100% Grade A and adds no stock mount to a small pack", () => {
    const shippedPath = path.resolve(
      __dirname,
      "../../../../crates/tacsim/content/space/mounts.json",
    );
    const shippedDoc = JSON.parse(readFileSync(shippedPath, "utf-8")) as JsonValue;
    const shipped = analyzeSpaceMountPackReadiness(shippedDoc);
    expect(shipped.isSpaceMountPack).toBe(true);
    expect(shipped.mountCount).toBe(6);
    expect(shipped.tubesCount).toBe(1);
    expect(shipped.laserCount).toBe(2);
    expect(shipped.spinalCount).toBe(2);
    expect(shipped.pointDefenceCount).toBe(1);
    expect(shipped.missingFamilies).toEqual([]);
    expect(shipped.familyCoveragePct).toBe(100);
    expect(shipped.totalErrors).toBe(0);
    expect(shipped.totalWarnings).toBe(0);
    expect(shipped.readinessScore).toBe(100);
    expect(shipped.grade).toBe("A");
    expect(shipped.readyForRelease).toBe(true);
    expect(shipped.autoFixableCount).toBe(0);
    expect(healSpaceMountPack(shippedDoc).changed).toBe(false);

    const emptyPack: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1, kind: "rules_definition" },
      entries: {},
    };
    const emptyBefore = analyzeSpaceMountPackReadiness(emptyPack);
    expect(emptyBefore.mountCount).toBe(0);
    expect(emptyBefore.readinessScore).toBe(0);
    expect(emptyBefore.grade).toBe("F");
    expect(emptyBefore.missingFamilies).toEqual(["tubes", "laser", "spinal", "point_defence"]);

    // The stock mounts belong to the shipped pack, and one id in two packs is refused.
    expect(healSpaceMountPack(emptyPack)).toMatchObject({ changed: false, doc: emptyPack });

    const oneTube: JsonValue = {
      manifest: { id: "tacsim.pack.my_tubes", version: 1, kind: "rules_definition" },
      entries: {
        "mod.space_mount.tubes": (shippedDoc as { entries: Record<string, JsonValue> }).entries[
          "tacsim.space_mount.twin_tubes"
        ]!,
      },
    };
    const one = analyzeSpaceMountPackReadiness(oneTube);
    expect(one.missingFamilies).toEqual(["laser", "spinal", "point_defence"]);
    expect(one.readyForRelease).toBe(true);
    expect(one.autoFixableCount).toBe(0);
    expect(healSpaceMountPack(oneTube)).toMatchObject({ changed: false, doc: oneTube });
  });
});
