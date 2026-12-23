import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeSpaceFit,
  analyzeSpaceFitPackReadiness,
  auditCatalogSpaceOrdnanceSuite,
  balanceSpaceFitRcsDamping,
  flipDualModeLaserPosture,
  healSpaceFitPack,
  isSpaceFitEligibleShipUnit,
  isSpaceFitPackDoc,
  isSpaceMountPackDoc,
  repairSpaceFit,
  type SpaceFitUnitRef,
} from "./space-fit-audit";
import { SHIPPED_GUNS, layGunCatalog } from "./shipped-guns";

function mountPackOf(mountId: string, family: JsonValue): JsonValue {
  return {
    manifest: { id: `pack.${mountId}`, version: 1 },
    entries: { [mountId]: { kind: "space_mount", def: { label: "A new mount", family } } },
  };
}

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
    // B-390: two rotaries of 2,000 rounds, each a burst of 50 every 0.5 s from its own magazine.
    expect(rep.pdcBurstEnduranceS).toBe(20);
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

  it("flags invalid laser mode, empty kinetic magazines and non-positive RCS rates, and mends only what the loader refuses", () => {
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
    expect(fixedCount).toBe(5);
    const defAfter = (healed as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.space_fit.corvette"]!.def;
    const after = analyzeSpaceFit(defAfter);
    expect(after.findings.filter((f) => f.severity === "error")).toEqual([]);
    // Empty magazines and no decoys are legal, so they stay as the author wrote them.
    const mended = defAfter as { decoys: number; mounts: Array<{ magazine?: number }> };
    expect(mended.decoys).toBe(0);
    expect(mended.mounts.map((m) => m.magazine)).toEqual([undefined, 0, 0, 0]);
  });

  it("refuses the laser slots the loader refuses, on the shipped corvette", () => {
    const shipped = JSON.parse(
      readFileSync(path.resolve(__dirname, "../../../../crates/tacsim/content/space/fits.json"), "utf-8"),
    ) as { entries: Record<string, { def: { mounts: Array<Record<string, JsonValue>> } }> };
    const id = "tacsim.space_fit.corvette";
    const edited = (change: (slot: Record<string, JsonValue>) => void): JsonValue => {
      const doc = JSON.parse(JSON.stringify(shipped)) as typeof shipped;
      for (const slot of doc.entries[id]!.def.mounts) {
        if (String(slot.mount).includes("laser")) change(slot);
      }
      return doc as unknown as JsonValue;
    };
    const defOf = (doc: JsonValue): JsonValue =>
      (doc as unknown as { entries: Record<string, { def: JsonValue }> }).entries[id]!.def;
    const codes = (doc: JsonValue): string[] => [
      ...new Set(analyzeSpaceFit(defOf(doc)).findings.map((f) => f.code)),
    ];
    expect(codes(edited(() => {}))).toEqual([]);

    const noModes = edited((s) => {
      delete s.modes;
      delete s.mode;
      s.magazine = 5;
    });
    expect(codes(noModes)).toEqual(["INVALID_LASER_MODE", "LASER_HAS_MAGAZINE"]);
    expect(analyzeSpaceFit(defOf(noModes)).readinessScore).toBeLessThan(100);
    expect(codes(edited((s) => void delete s.mode))).toEqual(["INVALID_LASER_MODE"]);
    expect(codes(edited((s) => void (s.modes = [])))).toEqual(["INVALID_LASER_MODE"]);
    expect(codes(edited((s) => void (s.magazine = 5)))).toEqual(["LASER_HAS_MAGAZINE"]);

    const fixed = defOf(repairSpaceFit(noModes, id).doc);
    expect(analyzeSpaceFit(fixed).findings.filter((f) => f.severity === "error")).toEqual([]);
    for (const slot of (fixed as { mounts: Array<Record<string, JsonValue>> }).mounts) {
      if (String(slot.mount).includes("laser")) expect(slot).not.toHaveProperty("magazine");
    }

    // The healer that swaps an unknown mount for a laser takes the old magazine off.
    const swapped = healSpaceFitPack(
      edited((s) => {
        s.mount = "tacsim.space_mount.laser_mk9";
        s.magazine = 5;
      }),
    );
    expect(swapped.changed).toBe(true);
    for (const slot of (defOf(swapped.doc) as { mounts: Array<Record<string, JsonValue>> }).mounts) {
      if (String(slot.mount).includes("laser")) expect(slot).not.toHaveProperty("magazine");
    }
    expect(codes(swapped.doc)).toEqual([]);
  });

  it("reads a slot's family and modes from its row, whatever the row is called", () => {
    const id = "tacsim.space_fit.gunboat";
    const fitOf = (slot: object): JsonValue => ({
      entries: { [id]: { kind: "space_fit", def: { unit: "tacsim.unit.dray", mounts: [{ id: "m1", ...slot }] } } },
    });
    const errors = (doc: JsonValue, guns: ReturnType<typeof layGunCatalog>): string[] => {
      const def = (doc as unknown as { entries: Record<string, { def: JsonValue }> }).entries[id]!.def;
      return analyzeSpaceFit(def, guns).findings.filter((f) => f.severity === "error").map((f) => f.code);
    };
    const beam = "tacsim.space_mount.heavy_beam";
    const guns = layGunCatalog([
      mountPackOf(beam, { laser: { modes: { offence: { cycle_ms: 5000 } } } }),
      mountPackOf("tacsim.space_mount.hail", { point_defence: { burst_rounds: 50 } }),
      mountPackOf("tacsim.space_mount.laser_guided_tubes", { tubes: { salvo: 2 } }),
    ]);
    for (const slot of [
      { mount: beam, modes: ["offence"], mode: "offence" },
      { mount: "tacsim.space_mount.hail", magazine: 900_000 },
      { mount: "tacsim.space_mount.laser_guided_tubes", magazine: 12 },
      // No known pack declares this row, so nobody here can tell its family.
      { mount: "tacsim.space_mount.not_seen_laser", magazine: 900_000 },
    ]) {
      const doc = fitOf(slot);
      expect(errors(doc, guns), slot.mount).toEqual([]);
      expect(repairSpaceFit(doc, id, guns)).toEqual({ doc, fixedCount: 0 });
    }

    // The loader refuses a mode that the row does not work in.
    const dual = fitOf({ mount: beam, modes: ["offence", "defence"], mode: "defence" });
    expect(errors(dual, guns)).toEqual(["INVALID_LASER_MODE"]);
    expect(repairSpaceFit(dual, id, guns).doc).toEqual(
      fitOf({ mount: beam, modes: ["offence"], mode: "offence" }),
    );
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

  it("scores the real shipped space/fits.json at 100% Grade A against shipped ship units", () => {
    const shippedPath = path.resolve(
      __dirname,
      "../../../../crates/tacsim/content/space/fits.json",
    );
    const shippedDoc = JSON.parse(readFileSync(shippedPath, "utf-8")) as JsonValue;
    const shippedUnits: SpaceFitUnitRef[] = [
      { unit_id: "tacsim.unit.dray", label: "Dray-class bulk hauler", class: "hauler", is_ship: true },
      { unit_id: "tacsim.unit.dray_p", label: "Dray-P prospecting hauler", class: "hauler", is_ship: true },
      { unit_id: "tacsim.unit.corvette", label: "Corvette-class customs patrol cutter", class: "capital", is_ship: true },
      { unit_id: "tacsim.unit.raider_heavy", label: "Belt raider", class: "capital", is_ship: true },
      { unit_id: "tacsim.unit.halcyon", label: "Halcyon-class relief cruiser", class: "capital", is_ship: true },
      { unit_id: "tacsim.unit.tycho_lifter", label: "Tycho heavy lifter", class: "hauler", is_ship: true },
      { unit_id: "tacsim.unit.line_tank", label: "Line tank", class: "armour", is_ship: false },
    ];

    expect(isSpaceFitEligibleShipUnit(shippedUnits[5]!)).toBe(false);
    const rep = analyzeSpaceFitPackReadiness(shippedDoc, shippedUnits);
    expect(rep.isSpaceFitPack).toBe(true);
    expect(rep.fitCount).toBe(6);
    expect(rep.warshipCount).toBe(4);
    expect(rep.haulerCount).toBe(2);
    expect(rep.unscreenedCount).toBe(0);
    expect(rep.eligibleShipUnitCount).toBe(5);
    expect(rep.coveredShipUnitCount).toBe(5);
    expect(rep.fleetCoveragePct).toBe(100);
    expect(rep.missingSpaceMountsRequire).toBe(false);
    expect(rep.totalErrors).toBe(0);
    expect(rep.totalWarnings).toBe(0);
    expect(rep.readinessScore).toBe(100);
    expect(rep.grade).toBe("A");
    expect(rep.readyForRelease).toBe(true);
    expect(rep.autoFixableCount).toBe(0);
    expect(healSpaceFitPack(shippedDoc, shippedUnits).changed).toBe(false);
  });

  it("adds no fit to an empty space_fits pack, takes a mount row that a laid pack declares, and heals idempotently", () => {
    const emptyPack: JsonValue = {
      manifest: { id: "tacsim.pack.space_fits", version: 1, kind: "rules_definition", requires: [] },
      entries: {},
    };
    const fleet: SpaceFitUnitRef[] = [
      { unit_id: "tacsim.unit.dray", label: "Dray", class: "hauler", is_ship: true },
      { unit_id: "tacsim.unit.cruiser_mk2", label: "Cruiser Mk2", class: "capital", is_ship: true },
    ];

    const before = analyzeSpaceFitPackReadiness(emptyPack, fleet);
    expect(before.fitCount).toBe(0);
    expect(before.readinessScore).toBe(0);
    expect(before.grade).toBe("F");
    expect(before.uncoveredShipUnitIds).toEqual(["tacsim.unit.cruiser_mk2", "tacsim.unit.dray"]);
    // An unfitted hull is shown. A stock fit is the shipped pack's own entry.
    const heal = healSpaceFitPack(emptyPack, fleet);
    expect((heal.doc as { entries: object }).entries).toEqual({});

    // A mount row counts as known once its pack is laid over the shipped ones.
    const customDoc: JsonValue = {
      manifest: {
        id: "tacsim.pack.space_fits",
        version: 1,
        requires: [{ id: "tacsim.pack.space_mounts", version: 1 }],
      },
      entries: {
        "tacsim.space_fit.custom": {
          kind: "space_fit",
          def: {
            label: "Custom Escort",
            unit: "tacsim.unit.dray",
            decoys: 4,
            mounts: [
              { id: "laser_custom", mount: "mod.space_mount.heavy_laser", modes: ["defence"], mode: "defence" },
            ],
          },
        },
      },
    };
    expect(analyzeSpaceFitPackReadiness(customDoc, []).unknownMountRefCount).toBe(1);
    const mountPack = mountPackOf("mod.space_mount.heavy_laser", {
      laser: { modes: { defence: { cycle_ms: 4000 } } },
    });
    const withCustom = analyzeSpaceFitPackReadiness(customDoc, [], layGunCatalog([mountPack]));
    expect(withCustom.unknownMountRefCount).toBe(0);
    expect(withCustom.readinessScore).toBe(100);
    expect(withCustom.readyForRelease).toBe(true);
  });

  it("cross-audits shipped space/fits.json x space/mounts.json as Grade A 100% with 34/34 slots linked (PR 270)", () => {
    const fitsPath = path.resolve(__dirname, "../../../../crates/tacsim/content/space/fits.json");
    const mountsPath = path.resolve(__dirname, "../../../../crates/tacsim/content/space/mounts.json");
    const fitsDoc = JSON.parse(readFileSync(fitsPath, "utf-8")) as JsonValue;
    const mountsDoc = JSON.parse(readFileSync(mountsPath, "utf-8")) as JsonValue;

    expect(isSpaceFitPackDoc(fitsDoc)).toBe(true);
    expect(isSpaceMountPackDoc(fitsDoc)).toBe(false);
    expect(isSpaceMountPackDoc(mountsDoc)).toBe(true);
    expect(isSpaceFitPackDoc(mountsDoc)).toBe(false);
    expect(isSpaceFitPackDoc(null)).toBe(false);
    expect(isSpaceMountPackDoc(null)).toBe(false);

    const rep = auditCatalogSpaceOrdnanceSuite([
      { packId: "space/fits.json", doc: fitsDoc },
      { packId: "space/mounts.json", doc: mountsDoc },
    ]);
    expect(rep.totalPacks).toBe(2);
    expect(rep.readyPackCount).toBe(2);
    expect(rep.totalFits).toBe(6);
    expect(rep.warshipFitCount).toBe(4);
    expect(rep.haulerFitCount).toBe(2);
    expect(rep.totalMounts).toBe(6);
    expect(rep.usedMountCount).toBe(6);
    expect(rep.unusedMountCount).toBe(0);
    expect(rep.coveredFamilies).toEqual(["tubes", "laser", "spinal", "point_defence"]);
    expect(rep.missingFamilies).toEqual([]);
    expect(rep.totalSlotCount).toBe(34);
    expect(rep.resolvedSlotCount).toBe(34);
    expect(rep.unresolvedSlotCount).toBe(0);
    expect(rep.suiteScore).toBe(100);
    expect(rep.grade).toBe("A");
    expect(rep.findings).toHaveLength(0);
    expect(rep.markdownReport).toContain("## Space Ship-Fit & Mount Cross-Pack Ordnance Matrix");

    const empty = auditCatalogSpaceOrdnanceSuite([]);
    expect(empty.suiteScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.findings.map((f) => f.code)).toEqual(["EMPTY_SPACE_ORDNANCE_SUITE"]);
  });

  it("links every slot of the shipped fits when only the fits are staged", () => {
    const doc = JSON.parse(
      readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/space/fits.json"), "utf8"),
    ) as { entries: Record<string, { def: { mounts?: Array<Record<string, unknown>> } }> };
    const audit = (unread: boolean) =>
      auditCatalogSpaceOrdnanceSuite([{ packId: "space/fits.json", doc: doc as unknown as JsonValue }], {
        ...SHIPPED_GUNS,
        unread,
      });
    const report = audit(false);
    expect([report.resolvedSlotCount, report.totalSlotCount]).toEqual([34, 34]);
    expect(report.findings).toEqual([]);
    expect(report.fits.every((f) => f.combinedSustainedDpm > 0)).toBe(true);

    const slot = Object.values(doc.entries).find((e) => (e.def.mounts?.length ?? 0) > 0)!.def.mounts![0]!;
    slot.mount = "tacsim.space_mount.nowhere";
    expect(audit(false).findings.map((f) => f.code)).toContain("UNKNOWN_MOUNT_REFERENCE");
    expect(audit(true).findings.map((f) => f.code)).not.toContain("UNKNOWN_MOUNT_REFERENCE");
  });
});
