// Pure DOM-free Combat Duel, Armor Breach / Time-to-Kill (TTK), Thermal
// Sustainability, Doc 49 CC.2/CC.3 ballistics & beam-vs-armor rules, and Space
// Torpedo Screen Saturation simulator for the Ship & Combat Unit Designer.
import { computeEngineHitProbPct } from "./catalog-editor";
import type { UnitCatalogEntry } from "./store";
import type { UnitShipModel } from "./unit-ship-editor";

export const CATALOG_DUEL_TARGET_PREFIX = "catalog:";

export const BEAM_ARMOR_PERMILLE = 200; // `crates/tacsim/src/arena/damage.rs:145`
export const BEAM_ARMOR_MULTIPLIER = BEAM_ARMOR_PERMILLE / 1000; // Doc 49 CC.3: beams deal 1/5 damage vs armor, full vs internals

/** Exact per-hit armor spend and internal overflow matching `crates/tacsim/src/arena/damage.rs:1026-1047`. */
export function resolveEngineHitDamage(
  armorRemaining: number,
  damage: number,
  isBeam: boolean,
): { armorSpent: number; internalOverflow: number } {
  const room = Math.max(0, Math.floor(armorRemaining));
  const dmg = Math.max(0, Math.floor(damage));
  if (isBeam) {
    const against = Math.floor((dmg * BEAM_ARMOR_PERMILLE) / 1000);
    if (against < room) {
      return { armorSpent: against, internalOverflow: 0 };
    }
    const used = Math.floor((room * 1000 + BEAM_ARMOR_PERMILLE - 1) / BEAM_ARMOR_PERMILLE);
    return { armorSpent: room, internalOverflow: Math.max(0, dmg - used) };
  }
  const spent = Math.min(dmg, room);
  return { armorSpent: spent, internalOverflow: Math.max(0, dmg - spent) };
}

export interface WeaponBallisticsPreset {
  id: string;
  label: string;
  delivery: "direct" | "beam";
  cycleMs: number;
  burstRounds: number;
  damagePerHit: number;
  heatPerShot: number;
  countPerLoad: number;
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
  frontWidthM?: number;
  sideWidthM?: number;
  rearWidthM?: number;
}

export interface WeaponDuelBreakdown {
  slotId: string;
  weaponRef: string;
  label: string;
  delivery: "direct" | "beam";
  inRange: boolean;
  hitProbPct: number;
  rawDps: number;
  effectiveDps: number;
  armorEffectiveDps: number;
  heatPerSec: number;
  ammoEnduranceS: number;
  runsDryBeforeKill: boolean;
}

export interface IncomingThreatRow {
  weaponLabel: string;
  delivery: "direct" | "beam";
  hitProbPct: number;
  effectiveDps: number;
  armorEffectiveDps: number;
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
  totalArmorEffectiveDps: number;
  timeToBreachS: number | null;
  timeToKillS: number | null;
  sustainedEnduranceS: number | null;
  runsDryBeforeKill: boolean;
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

/** Shipped Doc 49 weapon & ammunition specs (`crates/tacsim/content/{weapons,ammunition}/*.json`). */
export const WEAPON_PRESETS: Record<string, WeaponBallisticsPreset> = {
  "tacsim.weapon.cannon_105": {
    id: "tacsim.weapon.cannon_105",
    label: "105 mm Cannon",
    delivery: "direct",
    cycleMs: 15000,
    burstRounds: 1,
    damagePerHit: 120,
    heatPerShot: 0,
    countPerLoad: 24,
    maxRangeM: 3000,
    innerRangeM: 1500,
    innerMrad: 3,
    outerMrad: 6,
  },
  "tacsim.weapon.autocannon_30": {
    id: "tacsim.weapon.autocannon_30",
    label: "30 mm Autocannon",
    delivery: "direct",
    cycleMs: 10000,
    burstRounds: 3,
    damagePerHit: 20,
    heatPerShot: 0,
    countPerLoad: 120,
    maxRangeM: 2000,
    innerRangeM: 1000,
    innerMrad: 4,
    outerMrad: 8,
  },
  "tacsim.weapon.laser_mk1": {
    id: "tacsim.weapon.laser_mk1",
    label: "Mk1 Pulse Laser",
    delivery: "beam",
    cycleMs: 5000,
    burstRounds: 1,
    damagePerHit: 120,
    heatPerShot: 20,
    countPerLoad: 500,
    maxRangeM: 2400,
    innerRangeM: 1200,
    innerMrad: 2,
    outerMrad: 5,
  },
  "tacsim.weapon.mg_coax": {
    id: "tacsim.weapon.mg_coax",
    label: "7.62 mm Coax MG",
    delivery: "direct",
    cycleMs: 5000,
    burstRounds: 10,
    damagePerHit: 3,
    heatPerShot: 0,
    countPerLoad: 600,
    maxRangeM: 1200,
    innerRangeM: 600,
    innerMrad: 8,
    outerMrad: 16,
  },
  "tacsim.weapon.missile_lr": {
    id: "tacsim.weapon.missile_lr",
    label: "Long-Range Missile",
    delivery: "direct",
    cycleMs: 30000,
    burstRounds: 1,
    damagePerHit: 350,
    heatPerShot: 0,
    countPerLoad: 4,
    maxRangeM: 3000,
    innerRangeM: 600,
    innerMrad: 12,
    outerMrad: 2,
  },
};

/** Shipped hull armor, internals & silhouette widths (`crates/tacsim/content/units/*.json`). */
export const DUEL_TARGET_PRESETS: DuelTargetPreset[] = [
  { id: "line_tank", label: "Line Tank", armorFront: 400, armorSide: 250, armorRear: 150, internals: 200, targetRadiusM: 2.5, frontWidthM: 3.5, sideWidthM: 7.0, rearWidthM: 3.5 },
  { id: "heavy_mk1", label: "Heavy Tank Mk1", armorFront: 700, armorSide: 450, armorRear: 250, internals: 320, targetRadiusM: 3.0, frontWidthM: 4.0, sideWidthM: 7.5, rearWidthM: 4.0 },
  { id: "scout_mk1", label: "Scout Recon Mk1", armorFront: 200, armorSide: 140, armorRear: 100, internals: 120, targetRadiusM: 2.0, frontWidthM: 2.4, sideWidthM: 4.8, rearWidthM: 2.4 },
  { id: "biped_mk1", label: "Biped Walker Mk1", armorFront: 450, armorSide: 300, armorRear: 220, internals: 260, targetRadiusM: 2.6, frontWidthM: 5.2, sideWidthM: 5.2, rearWidthM: 5.2 },
  { id: "dray", label: "Dray Bulk Hauler", armorFront: 120, armorSide: 80, armorRear: 60, internals: 600, targetRadiusM: 6.0, frontWidthM: 18.0, sideWidthM: 60.0, rearWidthM: 18.0 },
  { id: "corvette", label: "Customs Corvette", armorFront: 120, armorSide: 80, armorRear: 60, internals: 600, targetRadiusM: 8.0, frontWidthM: 18.0, sideWidthM: 60.0, rearWidthM: 18.0 },
];

function lookupWeaponPreset(
  refId: string,
  overrides?: Readonly<Record<string, Partial<WeaponBallisticsPreset>>>,
): WeaponBallisticsPreset {
  const base: WeaponBallisticsPreset = WEAPON_PRESETS[refId] ?? {
    id: refId,
    label: refId.replace(/^tacsim\.weapon\./, ""),
    delivery: refId.includes("laser") ? "beam" : "direct",
    cycleMs: 10000,
    burstRounds: 1,
    damagePerHit: 40,
    heatPerShot: 0,
    countPerLoad: 30,
    maxRangeM: 2000,
    innerRangeM: 1000,
    innerMrad: 4,
    outerMrad: 8,
  };
  const custom = overrides?.[refId];
  return custom ? { ...base, ...custom, id: refId } : base;
}

/** Read primary hull armor for a facet, mapping `"side"` to shipped `"left"`/`"right"` facets. */
export function facetArmorForUnit(
  unit: UnitShipModel,
  facet: "front" | "side" | "rear",
): number {
  let maxArmor = 0;
  for (const sec of unit.sections) {
    if (facet === "side") {
      let sideSum = 0;
      let sideCount = 0;
      for (const f of sec.facets) {
        if (f.id === "side" || f.id === "left" || f.id === "right") {
          sideSum += f.armor;
          sideCount += 1;
        }
      }
      if (sideCount > 0) {
        const avgSide = Math.round(sideSum / sideCount);
        if (avgSide > maxArmor) maxArmor = avgSide;
      }
    } else {
      for (const f of sec.facets) {
        if (f.id === facet && f.armor > maxArmor) maxArmor = f.armor;
      }
    }
  }
  if (maxArmor > 0) return maxArmor;
  const firstSec = unit.sections[0];
  return firstSec?.facets[0]?.armor ?? 80;
}

function silhouetteWidthForUnit(unit: UnitShipModel, facet: "front" | "side" | "rear"): number {
  const candidates = facet === "side" ? ["left", "right", "side"] : [facet];
  for (const band of candidates) {
    const sil = unit.silhouettes.find((s) => s.band === band);
    if (sil && sil.widthCm > 0) return sil.widthCm / 100;
  }
  return unit.isShip ? 18.0 : facet === "side" ? 7.0 : 3.5;
}

/**
 * Build an approximate `UnitShipModel` duel target directly from a live
 * `catalog.units` summary entry (used immediately before/without a full pack read).
 */
export function buildDuelTargetFromCatalogEntry(entry: UnitCatalogEntry): UnitShipModel {
  const secCount = Math.max(1, entry.section_count || 1);
  const perSecArmor = Math.max(40, Math.round((entry.total_armor || 0) / secCount));
  const frontArmor = entry.is_ship
    ? Math.max(40, Math.round(perSecArmor * 0.35))
    : Math.max(40, Math.round(perSecArmor * 0.42));
  const sideArmor = entry.is_ship
    ? Math.max(40, Math.round(perSecArmor * 0.3))
    : Math.max(30, Math.round(perSecArmor * 0.25));
  const rearArmor = entry.is_ship
    ? Math.max(30, Math.round(perSecArmor * 0.22))
    : Math.max(20, Math.round(perSecArmor * 0.14));
  const internals = Math.max(40, Math.round((entry.total_internals || 160) / secCount));

  return {
    packId: entry.pack_id,
    unitId: entry.unit_id,
    label: entry.label || entry.unit_id,
    unitClass: entry.class || (entry.is_ship ? "ship" : "armour"),
    isShip: entry.is_ship,
    sensorHeightCm: 200,
    heatMax: null,
    heatDissipationPerS: null,
    note: "",
    sections: [
      {
        id: "hull",
        internals,
        facets: [
          { id: "front", armor: frontArmor },
          { id: "left", armor: sideArmor },
          { id: "right", armor: sideArmor },
          { id: "rear", armor: rearArmor },
        ],
        consequences: [],
        struckThrough: null,
        totalArmor: frontArmor + sideArmor * 2 + rearArmor,
      },
    ],
    components: [],
    facetBands: [],
    silhouettes: entry.is_ship
      ? [
          { band: "front", widthCm: 1800, heightCm: 1200 },
          { band: "left", widthCm: 6000, heightCm: 1200 },
          { band: "rear", widthCm: 1800, heightCm: 1200 },
        ]
      : [
          { band: "front", widthCm: 350, heightCm: 240 },
          { band: "left", widthCm: 700, heightCm: 240 },
          { band: "rear", widthCm: 350, heightCm: 240 },
        ],
    mobilityKind: entry.is_ship ? "orbital" : "tracked",
    maxSpeedCms: 0,
    accelCms2: 0,
    brakeCms2: 0,
    turnRateMdegS: 0,
    reverseFactorPct: 50,
    hasLogistics: entry.is_ship,
    dryMassT: entry.dry_mass_t || 0,
    berths: 1,
    occupantAllowanceKg: 100,
    payloadCeilingKg: 220,
    hasDrive: entry.is_ship,
    driveClass: "",
    accelMg: 0,
    exhaustKms: 0,
    landingAccelMg: 0,
    stowage: [],
    hasInterior: entry.interior_room_count > 0,
    interiorSpace: "",
    interiorRooms: [],
    interiorExits: [],
    totalArmor: entry.total_armor || frontArmor + sideArmor * 2 + rearArmor,
    totalInternals: entry.total_internals || internals,
    maxSectionArmor: frontArmor,
  };
}

/**
 * Resolve a `"catalog:<unit_id>"` duel selection into a concrete `UnitShipModel`,
 * preferring an already-loaded exact model over the synthesized catalog summary.
 */
export function resolveCatalogDuelTarget(
  targetId: string,
  catalogUnits: readonly UnitCatalogEntry[] = [],
  loadedTargets?: Readonly<Record<string, UnitShipModel>>,
): { targetUnit: UnitShipModel | null; exactLoaded: boolean; entry: UnitCatalogEntry | null } {
  if (!targetId.startsWith(CATALOG_DUEL_TARGET_PREFIX)) {
    return { targetUnit: null, exactLoaded: false, entry: null };
  }
  const uid = targetId.slice(CATALOG_DUEL_TARGET_PREFIX.length);
  const entry = catalogUnits.find((u) => u.unit_id === uid) ?? null;
  const loaded = loadedTargets?.[uid] ?? null;
  if (loaded) return { targetUnit: loaded, exactLoaded: true, entry };
  if (entry) return { targetUnit: buildDuelTargetFromCatalogEntry(entry), exactLoaded: false, entry };
  return { targetUnit: null, exactLoaded: false, entry: null };
}

/**
 * Simulate an engagement between the edited unit/ship (`attacker`) and a
 * target unit or preset (`targetUnit` / `"mirror"` / `targetPresetId`) at `rangeM`
 * against `targetFacet`. Applies `resolution.json` hit curves, Doc 49 CC.3 beam-vs-armor
 * 1/5th damage scaling (`damage.rs:1026-1047`), and Q-49-22 ammo endurance.
 */
export function simulateUnitDuel(
  attacker: UnitShipModel,
  opts: {
    targetPresetId: string;
    rangeM: number;
    targetFacet: "front" | "side" | "rear";
    targetUnit?: UnitShipModel | null;
    weaponOverrides?: Readonly<Record<string, Partial<WeaponBallisticsPreset>>>;
  },
): DuelSimulationResult {
  const rangeM = Math.max(50, Math.min(4000, opts.rangeM));
  const preset: DuelTargetPreset = opts.targetUnit
    ? {
        id: opts.targetUnit.unitId,
        label: opts.targetUnit.label || opts.targetUnit.unitId,
        armorFront: facetArmorForUnit(opts.targetUnit, "front"),
        armorSide: facetArmorForUnit(opts.targetUnit, "side"),
        armorRear: facetArmorForUnit(opts.targetUnit, "rear"),
        internals: Math.max(40, opts.targetUnit.sections[0]?.internals ?? 160),
        targetRadiusM: opts.targetUnit.isShip ? 6.5 : 2.5,
        frontWidthM: silhouetteWidthForUnit(opts.targetUnit, "front"),
        sideWidthM: silhouetteWidthForUnit(opts.targetUnit, "side"),
        rearWidthM: silhouetteWidthForUnit(opts.targetUnit, "rear"),
      }
    : opts.targetPresetId === "mirror"
      ? {
          id: "mirror",
          label: `${attacker.label || attacker.unitId} (Mirror)`,
          armorFront: facetArmorForUnit(attacker, "front"),
          armorSide: facetArmorForUnit(attacker, "side"),
          armorRear: facetArmorForUnit(attacker, "rear"),
          internals: Math.max(40, attacker.sections[0]?.internals ?? 160),
          targetRadiusM: attacker.isShip ? 6.5 : 2.5,
          frontWidthM: silhouetteWidthForUnit(attacker, "front"),
          sideWidthM: silhouetteWidthForUnit(attacker, "side"),
          rearWidthM: silhouetteWidthForUnit(attacker, "rear"),
        }
      : (DUEL_TARGET_PRESETS.find((t) => t.id === opts.targetPresetId) ?? DUEL_TARGET_PRESETS[0]!);

  const targetArmor =
    opts.targetFacet === "front"
      ? preset.armorFront
      : opts.targetFacet === "side"
        ? preset.armorSide
        : preset.armorRear;
  const targetWidthM =
    opts.targetFacet === "front"
      ? (preset.frontWidthM ?? preset.targetRadiusM * 2)
      : opts.targetFacet === "side"
        ? (preset.sideWidthM ?? preset.targetRadiusM * 2)
        : (preset.rearWidthM ?? preset.targetRadiusM * 2);

  const weapons: WeaponDuelBreakdown[] = [];
  let totalEffDps = 0;
  let totalArmorEffDps = 0;
  let totalHeatPerSec = 0;
  let maxInRangeEnduranceS: number | null = null;

  for (const comp of attacker.components) {
    if (comp.roleKind !== "weapon") continue;
    const wp = lookupWeaponPreset(comp.refId, opts.weaponOverrides);
    const inRange = rangeM <= wp.maxRangeM;
    const mrad = rangeM <= wp.innerRangeM ? wp.innerMrad : wp.outerMrad;
    const hitProbPct = inRange ? computeEngineHitProbPct(rangeM, mrad, targetWidthM) : 0;
    const cycleS = Math.max(1, wp.cycleMs / 1000);
    const burst = Math.max(1, wp.burstRounds);
    const dmg = Math.max(0, wp.damagePerHit);
    const rawDps = Number(((dmg * burst) / cycleS).toFixed(2));
    const effectiveDps = Number((rawDps * (hitProbPct / 100)).toFixed(2));
    const armorMult = wp.delivery === "beam" ? BEAM_ARMOR_MULTIPLIER : 1.0;
    const armorEffectiveDps = Number((effectiveDps * armorMult).toFixed(2));
    const heatPerSec = Number(((Math.max(0, wp.heatPerShot) * burst) / cycleS).toFixed(2));
    const pulls = Math.max(1, Math.floor(Math.max(0, wp.countPerLoad) / burst));
    const ammoEnduranceS = Math.round(pulls * cycleS);

    totalEffDps += effectiveDps;
    totalArmorEffDps += armorEffectiveDps;
    if (inRange) {
      totalHeatPerSec += heatPerSec;
      maxInRangeEnduranceS =
        maxInRangeEnduranceS === null
          ? ammoEnduranceS
          : Math.max(maxInRangeEnduranceS, ammoEnduranceS);
    }

    weapons.push({
      slotId: comp.id,
      weaponRef: comp.refId,
      label: wp.label,
      delivery: wp.delivery,
      inRange,
      hitProbPct,
      rawDps,
      effectiveDps,
      armorEffectiveDps,
      heatPerSec,
      ammoEnduranceS,
      runsDryBeforeKill: false,
    });
  }

  totalEffDps = Number(totalEffDps.toFixed(2));
  totalArmorEffDps = Number(totalArmorEffDps.toFixed(2));
  const timeToBreachS =
    totalArmorEffDps > 0 ? Number((targetArmor / totalArmorEffDps).toFixed(1)) : null;
  const timeToKillS =
    timeToBreachS !== null && totalEffDps > 0
      ? Number((timeToBreachS + preset.internals / totalEffDps).toFixed(1))
      : null;

  for (const w of weapons) {
    w.runsDryBeforeKill =
      w.inRange && timeToKillS !== null && w.ammoEnduranceS < timeToKillS;
  }
  const runsDryBeforeKill =
    timeToKillS !== null &&
    maxInRangeEnduranceS !== null &&
    maxInRangeEnduranceS < timeToKillS;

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

  // Incoming survivability against benchmark weapons at this range (applying Doc 49 beam armor rule)
  const ownFront = facetArmorForUnit(attacker, "front");
  const ownSide = facetArmorForUnit(attacker, "side");
  const ownFrontWidthM = silhouetteWidthForUnit(attacker, "front");
  const incomingThreats: IncomingThreatRow[] = [
    lookupWeaponPreset("tacsim.weapon.cannon_105", opts.weaponOverrides),
    lookupWeaponPreset("tacsim.weapon.autocannon_30", opts.weaponOverrides),
    lookupWeaponPreset("tacsim.weapon.laser_mk1", opts.weaponOverrides),
  ].map((wp) => {
    const inRange = rangeM <= wp.maxRangeM;
    const mrad = rangeM <= wp.innerRangeM ? wp.innerMrad : wp.outerMrad;
    const hitProbPct = inRange
      ? computeEngineHitProbPct(rangeM, mrad, ownFrontWidthM)
      : 0;
    const rawDps = (Math.max(0, wp.damagePerHit) * Math.max(1, wp.burstRounds)) / Math.max(1, wp.cycleMs / 1000);
    const effDps = Number((rawDps * (hitProbPct / 100)).toFixed(2));
    const armorMult = wp.delivery === "beam" ? BEAM_ARMOR_MULTIPLIER : 1.0;
    const armorEffDps = Number((effDps * armorMult).toFixed(2));
    return {
      weaponLabel: wp.label,
      delivery: wp.delivery,
      hitProbPct,
      effectiveDps: effDps,
      armorEffectiveDps: armorEffDps,
      breachFrontS: armorEffDps > 0 ? Number((ownFront / armorEffDps).toFixed(1)) : null,
      breachSideS: armorEffDps > 0 ? Number((ownSide / armorEffDps).toFixed(1)) : null,
    };
  });

  return {
    targetLabel: preset.label,
    rangeM,
    targetFacet: opts.targetFacet,
    targetArmor,
    targetInternals: preset.internals,
    totalEffectiveDps: totalEffDps,
    totalArmorEffectiveDps: totalArmorEffDps,
    timeToBreachS,
    timeToKillS,
    sustainedEnduranceS: maxInRangeEnduranceS,
    runsDryBeforeKill,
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

export const CANONICAL_SWEEP_RANGES_M: readonly number[] = [250, 500, 1000, 1500, 2000];

export type DuelFacet = "front" | "side" | "rear";

export type DuelEnvelopeVerdict =
  | "dominant_all_range"
  | "long_range_specialist"
  | "mid_range_line"
  | "close_brawler"
  | "outmatched"
  | "unarmed";

export interface DuelRangeSweepRow {
  rangeM: number;
  inRangeWeaponCount: number;
  maxWeaponHitPct: number;
  totalEffectiveDps: number;
  totalArmorEffectiveDps: number;
  timeToBreachS: number | null;
  timeToKillS: number | null;
  bestIncomingBreachS: number | null;
  survivabilityMarginS: number | null;
  favorable: boolean;
  runsDryBeforeKill: boolean;
}

export interface DuelRangeSweepReport {
  targetLabel: string;
  targetFacet: DuelFacet;
  rows: DuelRangeSweepRow[];
  engagedRangeCount: number;
  favorableRangeCount: number;
  bestTtkRangeM: number;
  bestTtkS: number | null;
  optimalStandOffRangeM: number;
  maxEffectiveRangeM: number;
  envelopeVerdict: DuelEnvelopeVerdict;
}

function roundAwayFromZeroDuel(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Sweep `simulateUnitDuel` across canonical engagement distances (250m..2000m)
 * to surface optimal stand-off range, TTK curve, and survivability margin vs benchmark fire.
 */
export function sweepDuelAcrossRanges(
  attacker: UnitShipModel,
  opts: {
    targetPresetId: string;
    targetFacet: DuelFacet;
    weaponOverrides?: Record<string, Partial<WeaponBallisticsPreset>>;
    targetUnit?: UnitShipModel | null;
    rangesM?: readonly number[];
  },
): DuelRangeSweepReport {
  const ranges =
    opts.rangesM && opts.rangesM.length > 0 ? opts.rangesM : CANONICAL_SWEEP_RANGES_M;
  const rows: DuelRangeSweepRow[] = [];
  let targetLabel = "";
  let engagedRangeCount = 0;
  let favorableRangeCount = 0;
  let bestTtkRangeM = 0;
  let bestTtkS: number | null = null;
  let bestMarginRangeM = 0;
  let bestMarginS: number | null = null;
  let maxEffectiveRangeM = 0;

  for (const rawRange of ranges) {
    const sim = simulateUnitDuel(attacker, {
      targetPresetId: opts.targetPresetId,
      rangeM: rawRange,
      targetFacet: opts.targetFacet,
      weaponOverrides: opts.weaponOverrides,
      targetUnit: opts.targetUnit,
    });
    if (!targetLabel) targetLabel = sim.targetLabel;
    const inRangeWeaponCount = sim.weapons.filter((w) => w.inRange).length;
    let maxWeaponHitPct = 0;
    for (const w of sim.weapons) {
      if (w.hitProbPct > maxWeaponHitPct) maxWeaponHitPct = w.hitProbPct;
    }

    let bestIncomingBreachS: number | null = null;
    for (const th of sim.incomingThreats) {
      const val = opts.targetFacet === "front" ? th.breachFrontS : th.breachSideS;
      if (val !== null && (bestIncomingBreachS === null || val < bestIncomingBreachS)) {
        bestIncomingBreachS = val;
      }
    }

    const survivabilityMarginS =
      sim.timeToKillS !== null && bestIncomingBreachS !== null
        ? roundAwayFromZeroDuel((bestIncomingBreachS - sim.timeToKillS) * 10) / 10
        : null;
    const favorable =
      sim.timeToKillS !== null &&
      (bestIncomingBreachS === null || sim.timeToKillS <= bestIncomingBreachS);

    if (sim.timeToKillS !== null) {
      engagedRangeCount++;
      if (sim.rangeM > maxEffectiveRangeM) maxEffectiveRangeM = sim.rangeM;
      if (bestTtkS === null || sim.timeToKillS < bestTtkS) {
        bestTtkS = sim.timeToKillS;
        bestTtkRangeM = sim.rangeM;
      }
      if (survivabilityMarginS !== null && (bestMarginS === null || survivabilityMarginS > bestMarginS)) {
        bestMarginS = survivabilityMarginS;
        bestMarginRangeM = sim.rangeM;
      }
    }
    if (favorable) favorableRangeCount++;

    rows.push({
      rangeM: sim.rangeM,
      inRangeWeaponCount,
      maxWeaponHitPct,
      totalEffectiveDps: sim.totalEffectiveDps,
      totalArmorEffectiveDps: sim.totalArmorEffectiveDps,
      timeToBreachS: sim.timeToBreachS,
      timeToKillS: sim.timeToKillS,
      bestIncomingBreachS,
      survivabilityMarginS,
      favorable,
      runsDryBeforeKill: sim.runsDryBeforeKill,
    });
  }

  const optimalStandOffRangeM = bestMarginS !== null ? bestMarginRangeM : bestTtkRangeM;
  const envelopeVerdict: DuelEnvelopeVerdict =
    engagedRangeCount === 0
      ? "unarmed"
      : favorableRangeCount === rows.length
        ? "dominant_all_range"
        : favorableRangeCount === 0
          ? "outmatched"
          : optimalStandOffRangeM >= 1500
            ? "long_range_specialist"
            : optimalStandOffRangeM >= 1000
              ? "mid_range_line"
              : "close_brawler";

  return {
    targetLabel,
    targetFacet: opts.targetFacet,
    rows,
    engagedRangeCount,
    favorableRangeCount,
    bestTtkRangeM,
    bestTtkS,
    optimalStandOffRangeM,
    maxEffectiveRangeM,
    envelopeVerdict,
  };
}
