import path from "node:path";
import { readdirSync, readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "$lib/proto";
import {
  analyzeGroundWeaponPackReadiness,
  auditCatalogWeaponArsenal,
  auditGroundWeaponDef,
  healGroundWeaponPack,
  isGroundWeaponPackDoc,
  normalizeGroundWeaponBounds,
} from "./ground-weapon-audit";
import { layGunCatalog } from "./shipped-guns";

describe("auditGroundWeaponDef & normalizeGroundWeaponBounds", () => {
  it("passes shipped cannon, laser, and missile weapons with zero findings", () => {
    const cannon = auditGroundWeaponDef({
      label: "105 mm cannon",
      delivery: "direct",
      bands: [
        { max_range_cm: 150000, dispersion_mrad: 3 },
        { max_range_cm: 300000, dispersion_mrad: 6 },
      ],
      cycle_ms: 15000,
      ammunition: "tacsim.ammunition.he_105",
      burst_rounds: 1,
      muzzle_speed_cms: 100000,
      heat_per_shot: 0,
    });
    expect(cannon.errorCount).toBe(0);
    expect(cannon.warningCount).toBe(0);
    expect(cannon.engagedPulsesPerCycle).toBe(30);
    expect(cannon.sustainedFireMin).toBe(6);

    const laser = auditGroundWeaponDef({
      label: "Mk1 pulse laser",
      delivery: "beam",
      bands: [
        { max_range_cm: 120000, dispersion_mrad: 2 },
        { max_range_cm: 240000, dispersion_mrad: 5 },
      ],
      cycle_ms: 5000,
      ammunition: "tacsim.ammunition.laser_charge",
      burst_rounds: 1,
      muzzle_speed_cms: 0,
      heat_per_shot: 20,
    });
    expect(laser.errorCount).toBe(0);
    expect(laser.warningCount).toBe(0);
    expect(laser.shotsToLockout).toBe(3);
    expect(laser.flightTimeMaxS).toBe(0);

    // Missile rack intentionally narrows dispersion in outer shared-plot band
    const missile = auditGroundWeaponDef({
      label: "missile rack",
      delivery: "direct",
      bands: [
        { max_range_cm: 60000, dispersion_mrad: 12 },
        { max_range_cm: 300000, dispersion_mrad: 2 },
      ],
      cycle_ms: 30000,
      ammunition: "tacsim.ammunition.missile_round",
      burst_rounds: 1,
      muzzle_speed_cms: 25000,
      heat_per_shot: 0,
    });
    expect(missile.errorCount).toBe(0);
    expect(missile.warningCount).toBe(0);
    expect(missile.flightTime600mS).toBe(2.4);
    expect(missile.sustainedFireMin).toBe(2);
  });

  it("flags CC.2 floor violations, beam muzzle error, unsorted bands, and normalizes cleanly", () => {
    const brokenDoc: JsonValue = {
      manifest: { id: "tacsim.pack.bad_gun", version: 1 },
      entries: {
        "tacsim.weapon.bad_gun": {
          kind: "weapon",
          def: {
            label: "Broken Beam",
            delivery: "beam",
            bands: [
              { max_range_cm: 240000, dispersion_mrad: 0 },
              { max_range_cm: 120000, dispersion_mrad: 5 },
            ],
            cycle_ms: 1500,
            ammunition: "tacsim.ammunition.laser_charge",
            burst_rounds: 0,
            muzzle_speed_cms: 80000,
            heat_per_shot: 20,
            automatic_defence: true,
          },
        },
      },
    };

    const entries = (brokenDoc as Record<string, Record<string, Record<string, unknown>>>).entries;
    const before = auditGroundWeaponDef(entries?.["tacsim.weapon.bad_gun"]?.def as JsonValue);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("CYCLE_BELOW_CC2_FLOOR")).toBe(true);
    expect(codes.has("AUTOMATIC_DEFENCE_REFUSED")).toBe(true);
    expect(codes.has("BEAM_NONZERO_MUZZLE")).toBe(true);
    expect(codes.has("BANDS_NOT_ASCENDING")).toBe(true);
    expect(codes.has("INVALID_BAND_DISPERSION")).toBe(true);
    expect(codes.has("INVALID_BURST_ROUNDS")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeGroundWeaponBounds(brokenDoc, "tacsim.weapon.bad_gun");
    expect(fixedCount).toBeGreaterThanOrEqual(5);
    const fixedEntries = (fixed as Record<string, Record<string, Record<string, unknown>>>).entries;
    const after = auditGroundWeaponDef(fixedEntries?.["tacsim.weapon.bad_gun"]?.def as JsonValue);
    expect(after.errorCount).toBe(0);
    expect(after.cycleMs).toBe(5000);
    expect(after.muzzleSpeedMps).toBe(0);
    expect(after.maxRangeM).toBe(2400);
  });

  it("separates saturated max-range bands strictly, flags invalid delivery, and seeds missing ammunition", () => {
    const saturatedDoc: JsonValue = {
      manifest: { id: "tacsim.pack.sat_gun", version: 1 },
      entries: {
        "tacsim.weapon.sat_gun": {
          kind: "weapon",
          def: {
            label: "Saturated Plasma",
            delivery: "plasma",
            bands: [
              { max_range_cm: 10_000_000, dispersion_mrad: 4 },
              { max_range_cm: 10_000_000, dispersion_mrad: 6 },
              { max_range_cm: 12_000_000, dispersion_mrad: 8 },
            ],
            cycle_ms: 10_000,
            ammunition: "",
            burst_rounds: 1,
            muzzle_speed_cms: 100_000,
            heat_per_shot: 0,
          },
        },
      },
    };
    const entries = (saturatedDoc as Record<string, Record<string, Record<string, unknown>>>).entries;
    const before = auditGroundWeaponDef(entries?.["tacsim.weapon.sat_gun"]?.def as JsonValue);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("INVALID_DELIVERY_KIND")).toBe(true);
    expect(codes.has("MISSING_AMMUNITION_ID")).toBe(true);
    expect(codes.has("BANDS_NOT_ASCENDING")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeGroundWeaponBounds(saturatedDoc, "tacsim.weapon.sat_gun");
    expect(fixedCount).toBe(3);
    const fixedDef = (fixed as Record<string, Record<string, Record<string, unknown>>>).entries?.[
      "tacsim.weapon.sat_gun"
    ]?.def as Record<string, unknown>;
    const after = auditGroundWeaponDef(fixedDef as JsonValue);
    expect(after.errorCount).toBe(0);
    expect(fixedDef.delivery).toBe("direct");
    expect(fixedDef.ammunition).toBe("tacsim.ammunition.he_105");
    const ranges = (fixedDef.bands as Array<{ max_range_cm: number }>).map((b) => b.max_range_cm);
    expect(ranges[0]! < ranges[1]! && ranges[1]! < ranges[2]!).toBe(true);
    expect(ranges[2]!).toBeLessThanOrEqual(10_000_000);
  });

  it("repairs corrupt non-numeric band range, dispersion, and heat fields without writing NaN", () => {
    const corruptDoc: JsonValue = {
      manifest: { id: "tacsim.pack.corrupt_gun", version: 1 },
      entries: {
        "tacsim.weapon.corrupt_gun": {
          kind: "weapon",
          def: {
            label: "Corrupt Beam",
            delivery: "beam",
            bands: [{ max_range_cm: "bad", dispersion_mrad: "bad" }],
            cycle_ms: 5000,
            ammunition: "tacsim.ammunition.laser_charge",
            burst_rounds: 1,
            muzzle_speed_cms: "bad",
            heat_per_shot: "bad",
          },
        },
      },
    };
    const beforeDef = (corruptDoc as Record<string, Record<string, Record<string, JsonValue>>>).entries![
      "tacsim.weapon.corrupt_gun"
    ]!.def!;
    const before = auditGroundWeaponDef(beforeDef);
    expect(Number.isFinite(before.muzzleSpeedMps)).toBe(true);
    expect(before.findings.some((f) => f.code === "BEAM_NONZERO_MUZZLE")).toBe(true);
    expect(before.findings.some((f) => f.code === "EXCESSIVE_HEAT_PER_SHOT")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeGroundWeaponBounds(corruptDoc, "tacsim.weapon.corrupt_gun");
    expect(fixedCount).toBe(3);
    const fixedDef = (fixed as Record<string, Record<string, Record<string, JsonValue>>>).entries![
      "tacsim.weapon.corrupt_gun"
    ]!.def!;
    const after = auditGroundWeaponDef(fixedDef);
    expect(after.errorCount).toBe(0);
    expect(after.maxRangeM).toBe(1000);
  });

  it("audits pack-wide ground weapon arsenal readiness and heals bounds, dangling ammo, and manifest requires idempotently", () => {
    const pack: JsonValue = {
      manifest: { id: "tacsim.pack.arsenal", version: 1, requires: [] },
      entries: {
        "tacsim.weapon.hot_laser": {
          kind: "weapon",
          def: {
            label: "Hot Laser",
            delivery: "beam",
            bands: [{ max_range_cm: 120000, dispersion_mrad: 2 }],
            cycle_ms: 2500,
            ammunition: "tacsim.ammunition.missing",
            burst_rounds: 2,
            muzzle_speed_cms: 10000,
            heat_per_shot: 61,
          },
        },
        "tacsim.weapon.cannon_105": {
          kind: "weapon",
          def: {
            label: "105 mm Cannon",
            delivery: "direct",
            bands: [{ max_range_cm: 300000, dispersion_mrad: 4 }],
            cycle_ms: 15000,
            ammunition: "tacsim.ammunition.he_105",
            burst_rounds: 1,
            muzzle_speed_cms: 100000,
            heat_per_shot: 0,
          },
        },
      },
    };
    const before = analyzeGroundWeaponPackReadiness(pack);
    expect(before.weaponCount).toBe(2);
    expect(before.unknownAmmoWeaponIds).toEqual(["tacsim.weapon.hot_laser"]);
    expect(before.missingAmmoPackRequires).toEqual(["tacsim.pack.he_105"]);
    expect(before.overheatingWeaponIds).toEqual(["tacsim.weapon.hot_laser"]);
    expect(before.readyForRelease).toBe(false);

    const healed = healGroundWeaponPack(pack);
    expect(healed.changed).toBe(true);
    // The loader takes the heat, so the healer leaves it: the finding stays, as advice.
    expect(
      (healed.doc as { entries: Record<string, { def: { heat_per_shot: number } }> }).entries[
        "tacsim.weapon.hot_laser"
      ]!.def.heat_per_shot,
    ).toBe(61);
    expect(healed.ammoRefsRepaired).toBe(1);
    expect(healed.ammoRequiresAdded).toEqual(["tacsim.pack.he_105", "tacsim.pack.laser_charge"]);

    const after = analyzeGroundWeaponPackReadiness(healed.doc);
    expect(after.weaponErrorCount).toBe(0);
    expect(after.overheatingWeaponIds).toEqual(["tacsim.weapon.hot_laser"]);
    expect(after.autoFixableCount).toBe(0);
    expect(after.readyForRelease).toBe(true);
    expect(healGroundWeaponPack(healed.doc).changed).toBe(false);
  });

  it("counts heat once a pull and leaves a legal burst gun as it is", () => {
    const doc: JsonValue = {
      manifest: {
        id: "tacsim.pack.burst_laser",
        version: 1,
        requires: [{ id: "tacsim.pack.laser_charge", version: 1 }],
      },
      entries: {
        "tacsim.weapon.burst_laser": {
          kind: "weapon",
          def: {
            label: "Burst Laser",
            delivery: "beam",
            bands: [{ max_range_cm: 120000, dispersion_mrad: 2 }],
            cycle_ms: 5000,
            ammunition: "tacsim.ammunition.laser_charge",
            burst_rounds: 10,
            muzzle_speed_cms: 0,
            heat_per_shot: 20,
          },
        },
      },
    };
    const def = (doc as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.burst_laser"]!.def;
    const audit = auditGroundWeaponDef(def);
    expect(audit.heatPerPull).toBe(20);
    expect(audit.heatPerMinute).toBe(240);
    expect(audit.shotsToLockout).toBe(3);
    expect(audit.findings).toEqual([]);
    expect(healGroundWeaponPack(doc)).toMatchObject({ changed: false, doc });
  });

  it("warns when a gun makes heat and a unit that mounts it has no heat_max", () => {
    const cannon = JSON.parse(
      readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/weapons/cannon_105.json"), "utf8"),
    ) as { entries: Record<string, { def: Record<string, JsonValue> }> };
    const id = "tacsim.weapon.cannon_105";
    const cold = cannon.entries[id]!.def;
    expect(auditGroundWeaponDef(cold, id).findings).toEqual([]);
    const hot = auditGroundWeaponDef({ ...cold, heat_per_shot: 14 }, id);
    expect(hot.findings.map((f) => f.code)).toEqual(["UNIT_WITHOUT_HEAT_MAX"]);
    expect(hot.findings[0]?.message).toContain("tacsim.unit.line_tank,");

    // A staged unit counts too, and one with a ceiling is not named.
    const unit = (heatMax: number): JsonValue => ({
      manifest: { id: "tacsim.pack.new_tank", version: 1 },
      entries: {
        "tacsim.unit.new_tank": {
          kind: "unit",
          def: {
            heat_max: heatMax,
            components: [{ id: "g", role: { kind: "weapon", weapon: "tacsim.weapon.new_gun" } }],
          },
        },
      },
    });
    const newGun = { ...cold, heat_per_shot: 14 };
    const codes = (heatMax: number): string[] =>
      auditGroundWeaponDef(newGun, "tacsim.weapon.new_gun", layGunCatalog([unit(heatMax)])).findings.map(
        (f) => f.code,
      );
    expect(codes(0)).toEqual(["UNIT_WITHOUT_HEAT_MAX"]);
    expect(codes(60)).toEqual([]);
  });

  it("finds nothing in, and changes nothing of, every shipped gun pack", () => {
    const dir = path.resolve(process.cwd(), "../crates/tacsim/content/weapons");
    for (const file of readdirSync(dir)) {
      const doc = JSON.parse(readFileSync(path.join(dir, file), "utf8")) as JsonValue;
      const report = analyzeGroundWeaponPackReadiness(doc);
      expect([report.weaponErrorCount, report.weaponWarningCount, report.autoFixableCount], file).toEqual([0, 0, 0]);
      expect(healGroundWeaponPack(doc), file).toMatchObject({ changed: false, doc });
    }
  });

  it("audits all 5 shipped TacSim ground weapon packs at Grade A 100% across all 3 range brackets and both delivery types", () => {
    const weaponsDir = path.resolve(process.cwd(), "../crates/tacsim/content/weapons");
    const files = ["mg_coax.json", "autocannon_30.json", "laser_mk1.json", "cannon_105.json", "missile_lr.json"];
    const packs = files.map((file) => ({
      packId: `weapons/${file}`,
      doc: JSON.parse(readFileSync(path.join(weaponsDir, file), "utf8")) as JsonValue,
    }));

    expect(packs.every((p) => isGroundWeaponPackDoc(p.doc))).toBe(true);
    const arsenal = auditCatalogWeaponArsenal(packs);
    expect(arsenal.totalPacks).toBe(5);
    expect(arsenal.readyPackCount).toBe(5);
    expect(arsenal.totalWeapons).toBe(5);
    expect(arsenal.directCount).toBe(4);
    expect(arsenal.beamCount).toBe(1);
    expect(arsenal.thermalSustainableCount).toBe(4);
    expect(arsenal.thermalLimitedCount).toBe(1);
    expect(arsenal.coveredRangeBrackets).toEqual(["close", "medium", "long"]);
    expect(arsenal.missingRangeBrackets).toEqual([]);
    expect(arsenal.distinctAmmunitionIds).toHaveLength(5);
    expect(arsenal.minArsenalRangeM).toBe(1200);
    expect(arsenal.maxArsenalRangeM).toBe(3000);
    expect(arsenal.errorCount).toBe(0);
    expect(arsenal.warningCount).toBe(0);
    expect(arsenal.arsenalScore).toBe(100);
    expect(arsenal.grade).toBe("A");
    expect(arsenal.markdownReport).toContain("## Ground Weapon Arsenal Balance & Range-Band Matrix");
    expect(arsenal.markdownReport).toContain("tacsim.weapon.laser_mk1");
  });

  it("reports EMPTY_WEAPON_ARSENAL Grade F (0%) when no weapon packs are supplied", () => {
    const empty = auditCatalogWeaponArsenal([{ packId: "other.json", doc: { manifest: { id: "x" }, entries: {} } }]);
    expect(empty.totalWeapons).toBe(0);
    expect(empty.arsenalScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.errorCount).toBe(1);
    expect(empty.findings[0]?.code).toBe("EMPTY_WEAPON_ARSENAL");
  });
});
