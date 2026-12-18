// Pure DOM-free Combat Duel, Armor Breach / Time-to-Kill (TTK), Thermal
// Sustainability, and Space Torpedo Screen Saturation simulator for the
// Content Studio Ship & Combat Unit Designer (PR 12).
import { computeCircularHitProbPct } from "./catalog-editor";
import type { UnitShipModel } from "./unit-ship-editor";

export interface WeaponBallisticsPreset {
  id: string;
  label: string;
  cycleMs: number;
  burstRounds: number;
  damagePerHit: number;
  heatPerShot: number;
  maxRangeM: number;
  innerRangeM: number;
  innerMrad: number;
  outerMrad: number;
}

export interface DuelTargetPreset {
  id: string;
  label: string;
  armorFront: number;
  armorSide: number;
  armorRear: number;
  internals: number;
  targetRadiusM: number;
}

export interface WeaponDuelBreakdown {
  slotId: string;
  weaponRef: string;
  label: string;
  inRange: boolean;
  hitProbPct: number;
  rawDps: number;
  effectiveDps: number;
  heatPerSec: number;
}

export interface IncomingThreatRow {
  weaponLabel: string;
  hitProbPct: number;
  effectiveDps: number;
  breachFrontS: number | null;
  breachSideS: number | null;
}

export interface DuelSimulationResult {
  targetLabel: string;
  rangeM: number;
  targetFacet: "front" | "side" | "rear";
  targetArmor: number;
  targetInternals: number;
  totalEffectiveDps: number;
  timeToBreachS: number | null;
  timeToKillS: number | null;
  netHeatPerSec: number;
  overheatTimeS: number | null;
  thermalStatus: string;
  weapons: WeaponDuelBreakdown[];
  incomingThreats: IncomingThreatRow[];
}

export interface SpaceScreenSimulation {
  salvoSize: number;
  defenceLasers: number;
  rotaryPds: number;
  interceptedCount: number;
  leakerCount: number;
  expectedHullDamage: number;
  screenRating: "Warship Screen (Stops Salvo)" | "Hauler Screen (Leaks)" | "Unscreened";
}

export const WEAPON_PRESETS: Record<string, WeaponBallisticsPreset> = {
  "tacsim.weapon.cannon_105": {
    id: "tacsim.weapon.cannon_105",
    label: "105 mm Cannon",
    cycleMs: 15000,
    burstRounds: 1,
    damagePerHit: 45,
    heatPerShot: 0,
    maxRangeM: 3000,
    innerRangeM: 1500,
    innerMrad: 3,
    outerMrad: 6,
  },
  "tacsim.weapon.autocannon_30": {
    id: "tacsim.weapon.autocannon_30",
    label: "30 mm Autocannon",
    cycleMs: 4000,
    burstRounds: 3,
    damagePerHit: 10,
    heatPerShot: 0,
    maxRangeM: 2000,
    innerRangeM: 1000,
    innerMrad: 4,
    outerMrad: 8,
  },
  "tacsim.weapon.laser_mk1": {
    id: "tacsim.weapon.laser_mk1",
    label: "Mk1 Pulse Laser",
    cycleMs: 5000,
    burstRounds: 1,
    damagePerHit: 28,
    heatPerShot: 24,
    maxRangeM: 2200,
    innerRangeM: 1100,
    innerMrad: 1.5,
    outerMrad: 3,
  },
  "tacsim.weapon.mg_coax": {
    id: "tacsim.weapon.mg_coax",
    label: "7.62 mm Coax MG",
    cycleMs: 2500,
    burstRounds: 5,
    damagePerHit: 2,
    heatPerShot: 0,
    maxRangeM: 900,
    innerRangeM: 450,
    innerMrad: 6,
    outerMrad: 12,
  },
  "tacsim.weapon.missile_lr": {
    id: "tacsim.weapon.missile_lr",
    label: "Long-Range Missile",
    cycleMs: 18000,
    burstRounds: 1,
    damagePerHit: 60,
    heatPerShot: 4,
    maxRangeM: 3500,
    innerRangeM: 1800,
    innerMrad: 2,
    outerMrad: 3.5,
  },
};

export const DUEL_TARGET_PRESETS: DuelTargetPreset[] = [
  { id: "line_tank", label: "Line Tank", armorFront: 140, armorSide: 95, armorRear: 55, internals: 180, targetRadiusM: 2.5 },
  { id: "heavy_mk1", label: "Heavy Tank Mk1", armorFront: 210, armorSide: 140, armorRear: 80, internals: 260, targetRadiusM: 3.0 },
  { id: "scout_mk1", label: "Scout Recon Mk1", armorFront: 60, armorSide: 40, armorRear: 30, internals: 110, targetRadiusM: 2.0 },
  { id: "biped_mk1", label: "Biped Walker Mk1", armorFront: 130, armorSide: 90, armorRear: 60, internals: 190, targetRadiusM: 2.6 },
  { id: "dray", label: "Dray Bulk Hauler", armorFront: 110, armorSide: 85, armorRear: 65, internals: 450, targetRadiusM: 6.0 },
  { id: "corvette", label: "Customs Corvette", armorFront: 220, armorSide: 170, armorRear: 130, internals: 700, targetRadiusM: 8.0 },
];

function lookupWeaponPreset(refId: string): WeaponBallisticsPreset {
  return (
    WEAPON_PRESETS[refId] ?? {
      id: refId,
      label: refId.replace(/^tacsim\.weapon\./, ""),
      cycleMs: 8000,
      burstRounds: 1,
      damagePerHit: 25,
      heatPerShot: 0,
      maxRangeM: 2000,
      innerRangeM: 1000,
      innerMrad: 4,
      outerMrad: 8,
    }
  );
}

function facetArmorForUnit(unit: UnitShipModel, facet: "front" | "side" | "rear"): number {
  let maxArmor = 0;
  for (const sec of unit.sections) {
    for (const f of sec.facets) {
      if (f.id === facet && f.armor > maxArmor) maxArmor = f.armor;
    }
  }
  if (maxArmor > 0) return maxArmor;
  const firstSec = unit.sections[0];
  return firstSec?.facets[0]?.armor ?? 80;
}

/**
 * Simulate an engagement between the edited unit/ship (`attacker`) and a
 * target preset (or `"mirror"` self-duel) at `rangeM` against `targetFacet`.
 */
export function simulateUnitDuel(
  attacker: UnitShipModel,
  opts: {
    targetPresetId: string;
    rangeM: number;
    targetFacet: "front" | "side" | "rear";
  },
): DuelSimulationResult {
  const rangeM = Math.max(50, Math.min(4000, opts.rangeM));
  const preset =
    opts.targetPresetId === "mirror"
      ? {
          id: "mirror",
          label: `${attacker.label || attacker.unitId} (Mirror)`,
          armorFront: facetArmorForUnit(attacker, "front"),
          armorSide: facetArmorForUnit(attacker, "side"),
          armorRear: facetArmorForUnit(attacker, "rear"),
          internals: Math.max(40, attacker.sections[0]?.internals ?? 160),
          targetRadiusM: attacker.isShip ? 6.5 : 2.5,
        }
      : (DUEL_TARGET_PRESETS.find((t) => t.id === opts.targetPresetId) ?? DUEL_TARGET_PRESETS[0]!);

  const targetArmor =
    opts.targetFacet === "front"
      ? preset.armorFront
      : opts.targetFacet === "side"
        ? preset.armorSide
        : preset.armorRear;

  const weapons: WeaponDuelBreakdown[] = [];
  let totalEffDps = 0;
  let totalHeatPerSec = 0;

  for (const comp of attacker.components) {
    if (comp.roleKind !== "weapon") continue;
    const wp = lookupWeaponPreset(comp.refId);
    const inRange = rangeM <= wp.maxRangeM;
    const mrad = rangeM <= wp.innerRangeM ? wp.innerMrad : wp.outerMrad;
    const sigmaM = (rangeM * mrad) / 1000;
    const hitProbPct = inRange ? computeCircularHitProbPct(sigmaM, preset.targetRadiusM) : 0;
    const cycleS = Math.max(1, wp.cycleMs / 1000);
    const rawDps = Number(((wp.damagePerHit * wp.burstRounds) / cycleS).toFixed(2));
    const effectiveDps = Number((rawDps * (hitProbPct / 100)).toFixed(2));
    const heatPerSec = Number((wp.heatPerShot / cycleS).toFixed(2));
    totalEffDps += effectiveDps;
    totalHeatPerSec += heatPerSec;

    weapons.push({
      slotId: comp.id,
      weaponRef: comp.refId,
      label: wp.label,
      inRange,
      hitProbPct,
      rawDps,
      effectiveDps,
      heatPerSec,
    });
  }

  totalEffDps = Number(totalEffDps.toFixed(2));
  const timeToBreachS =
    totalEffDps > 0 ? Number((targetArmor / totalEffDps).toFixed(1)) : null;
  const timeToKillS =
    totalEffDps > 0
      ? Number(((targetArmor + preset.internals) / totalEffDps).toFixed(1))
      : null;

  const dissipation = attacker.heatDissipationPerS ?? 0;
  const heatMax = attacker.heatMax ?? 0;
  const netHeatPerSec = Number((totalHeatPerSec - dissipation).toFixed(2));
  let overheatTimeS: number | null = null;
  let thermalStatus = "Cold (no heat weapons)";
  if (totalHeatPerSec > 0) {
    if (netHeatPerSec <= 0) {
      thermalStatus = `Sustained (${totalHeatPerSec.toFixed(1)} <= ${dissipation} heat/s)`;
    } else if (heatMax > 0) {
      overheatTimeS = Number((heatMax / netHeatPerSec).toFixed(1));
      thermalStatus = `Overheats in ${overheatTimeS} s (+${netHeatPerSec.toFixed(1)}/s)`;
    } else {
      overheatTimeS = 0;
      thermalStatus = "No thermal sink configured!";
    }
  }

  // Incoming survivability against benchmark weapons at this range
  const ownFront = facetArmorForUnit(attacker, "front");
  const ownSide = facetArmorForUnit(attacker, "side");
  const ownRadius = attacker.isShip ? 6.5 : 2.5;
  const incomingThreats: IncomingThreatRow[] = [
    WEAPON_PRESETS["tacsim.weapon.cannon_105"]!,
    WEAPON_PRESETS["tacsim.weapon.autocannon_30"]!,
    WEAPON_PRESETS["tacsim.weapon.laser_mk1"]!,
  ].map((wp) => {
    const inRange = rangeM <= wp.maxRangeM;
    const mrad = rangeM <= wp.innerRangeM ? wp.innerMrad : wp.outerMrad;
    const hitProbPct = inRange
      ? computeCircularHitProbPct((rangeM * mrad) / 1000, ownRadius)
      : 0;
    const rawDps = (wp.damagePerHit * wp.burstRounds) / Math.max(1, wp.cycleMs / 1000);
    const effDps = Number((rawDps * (hitProbPct / 100)).toFixed(2));
    return {
      weaponLabel: wp.label,
      hitProbPct,
      effectiveDps: effDps,
      breachFrontS: effDps > 0 ? Number((ownFront / effDps).toFixed(1)) : null,
      breachSideS: effDps > 0 ? Number((ownSide / effDps).toFixed(1)) : null,
    };
  });

  return {
    targetLabel: preset.label,
    rangeM,
    targetFacet: opts.targetFacet,
    targetArmor,
    targetInternals: preset.internals,
    totalEffectiveDps: totalEffDps,
    timeToBreachS,
    timeToKillS,
    netHeatPerSec,
    overheatTimeS,
    thermalStatus,
    weapons,
    incomingThreats,
  };
}

/**
 * Estimate space torpedo screen saturation (Doc 49 CC.8):
 * Each torpedo has 100 integrity (180 warhead damage). Each defense-mode laser
 * stops ~1.0 torpedo per salvo; each rotary PD stops ~0.5 torpedo of a fast salvo
 * (so 1 defense laser + 2 rotaries = 2.0 stops -> warship screen stops a twin salvo;
 * 2 rotaries alone = 1.0 stop -> hauler screen lets 1 in 2 through).
 */
export function simulateSpaceTorpedoScreen(opts: {
  defenceLasers: number;
  rotaryPds: number;
  salvoSize: number;
}): SpaceScreenSimulation {
  const defenceLasers = Math.max(0, Math.round(opts.defenceLasers));
  const rotaryPds = Math.max(0, Math.round(opts.rotaryPds));
  const salvoSize = Math.max(1, Math.round(opts.salvoSize));
  const capacity = defenceLasers * 1.0 + rotaryPds * 0.5;
  const interceptedCount = Math.min(salvoSize, Math.floor(capacity));
  const leakerCount = Math.max(0, salvoSize - interceptedCount);
  const expectedHullDamage = leakerCount * 180;
  const screenRating =
    leakerCount === 0
      ? "Warship Screen (Stops Salvo)"
      : interceptedCount > 0
        ? "Hauler Screen (Leaks)"
        : "Unscreened";

  return {
    salvoSize,
    defenceLasers,
    rotaryPds,
    interceptedCount,
    leakerCount,
    expectedHullDamage,
    screenRating,
  };
}
