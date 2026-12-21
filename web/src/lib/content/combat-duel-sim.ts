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

export type MatchupOutcome = "win" | "draw" | "loss";

export type BenchmarkMetaVerdict =
  | "unarmed"
  | "overtuned"
  | "competitive"
  | "specialist"
  | "underpowered";

export interface UnitBenchmarkMatchupRow {
  opponentId: string;
  opponentLabel: string;
  attackerTtkS: number | null;
  opponentTtkS: number | null;
  ttkDeltaS: number | null;
  outcome: MatchupOutcome;
  runsDryBeforeKill: boolean;
}

export interface UnitBenchmarkMatrixReport {
  rangeM: number;
  targetFacet: DuelFacet;
  rows: UnitBenchmarkMatchupRow[];
  winCount: number;
  drawCount: number;
  lossCount: number;
  winRatePct: number;
  avgAttackerTtkS: number | null;
  fastestKillTargetId: string;
  toughestMatchupTargetId: string;
  metaVerdict: BenchmarkMetaVerdict;
}

export interface FleetTournamentStanding {
  unitId: string;
  label: string;
  wins: number;
  draws: number;
  losses: number;
  winRatePct: number;
  avgOutgoingTtkS: number | null;
  avgTtkDeltaS: number | null;
  status: "overtuned" | "balanced" | "underpowered";
}

export interface FleetRoundRobinReport {
  rangeM: number;
  targetFacet: DuelFacet;
  combatantCount: number;
  matchCount: number;
  standings: FleetTournamentStanding[];
  overtunedIds: string[];
  underpoweredIds: string[];
  winRateSpreadPct: number;
  metaBalanceScore: number;
  metaGrade: "A" | "B" | "C" | "D";
}

const BENCHMARK_ARMAMENTS: Record<string, readonly string[]> = {
  line_tank: ["tacsim.weapon.cannon_105", "tacsim.weapon.mg_coax"],
  heavy_mk1: ["tacsim.weapon.cannon_105", "tacsim.weapon.autocannon_30"],
  scout_mk1: ["tacsim.weapon.autocannon_30"],
  biped_mk1: ["tacsim.weapon.laser_mk1", "tacsim.weapon.mg_coax"],
  dray: [],
  corvette: ["tacsim.weapon.laser_mk1", "tacsim.weapon.missile_lr"],
};

/** Build a canonical armed `UnitShipModel` for any shipped `DUEL_TARGET_PRESETS` benchmark hull. */
export function buildBenchmarkOpponentModel(presetId: string): UnitShipModel {
  const preset =
    DUEL_TARGET_PRESETS.find((p) => p.id === presetId) ?? DUEL_TARGET_PRESETS[0]!;
  const isShip = preset.id === "dray" || preset.id === "corvette";
  const weapons = BENCHMARK_ARMAMENTS[preset.id] ?? [];
  const frontW = roundAwayFromZeroDuel((preset.frontWidthM ?? preset.targetRadiusM * 2) * 100);
  const sideW = roundAwayFromZeroDuel((preset.sideWidthM ?? preset.targetRadiusM * 2) * 100);
  const rearW = roundAwayFromZeroDuel((preset.rearWidthM ?? preset.targetRadiusM * 2) * 100);
  const totalArmor = preset.armorFront + preset.armorSide * 2 + preset.armorRear;

  return {
    packId: `tacsim.benchmark.${preset.id}`,
    unitId: preset.id,
    label: preset.label,
    unitClass: isShip ? "ship" : preset.id === "biped_mk1" ? "walker" : "armour",
    isShip,
    sensorHeightCm: isShip ? 1200 : 220,
    heatMax: 150,
    heatDissipationPerS: 18,
    note: "",
    sections: [
      {
        id: "hull",
        internals: preset.internals,
        facets: [
          { id: "front", armor: preset.armorFront },
          { id: "left", armor: preset.armorSide },
          { id: "right", armor: preset.armorSide },
          { id: "rear", armor: preset.armorRear },
        ],
        consequences: [],
        struckThrough: null,
        totalArmor,
      },
    ],
    components: weapons.map((refId, index) => ({
      index,
      id: `w_${index}`,
      section: "hull",
      roleKind: "weapon",
      refId,
      coaxial: refId === "tacsim.weapon.mg_coax",
    })),
    facetBands: [],
    silhouettes: [
      { band: "front", widthCm: frontW, heightCm: isShip ? 1200 : 240 },
      { band: "left", widthCm: sideW, heightCm: isShip ? 1200 : 240 },
      { band: "rear", widthCm: rearW, heightCm: isShip ? 1200 : 240 },
    ],
    mobilityKind: isShip ? "orbital" : "tracked",
    maxSpeedCms: 0,
    accelCms2: 0,
    brakeCms2: 0,
    turnRateMdegS: 0,
    reverseFactorPct: 50,
    hasLogistics: isShip,
    dryMassT: 0,
    berths: 1,
    occupantAllowanceKg: 100,
    payloadCeilingKg: 220,
    hasDrive: isShip,
    driveClass: "",
    accelMg: 0,
    exhaustKms: 0,
    landingAccelMg: 0,
    stowage: [],
    hasInterior: false,
    interiorSpace: "",
    interiorRooms: [],
    interiorExits: [],
    totalArmor,
    totalInternals: preset.internals,
    maxSectionArmor: preset.armorFront,
  };
}

function resolveHeadToHeadPair(
  attackerTtkS: number | null,
  opponentTtkS: number | null,
): { outcome: MatchupOutcome; ttkDeltaS: number | null } {
  if (attackerTtkS !== null && opponentTtkS !== null) {
    const diffTenths = roundAwayFromZeroDuel((opponentTtkS - attackerTtkS) * 10);
    const ttkDeltaS = diffTenths / 10;
    const outcome: MatchupOutcome =
      diffTenths > 10 ? "win" : diffTenths < -10 ? "loss" : "draw";
    return { outcome, ttkDeltaS };
  }
  if (attackerTtkS !== null && opponentTtkS === null) {
    return { outcome: "win", ttkDeltaS: null };
  }
  if (attackerTtkS === null && opponentTtkS !== null) {
    return { outcome: "loss", ttkDeltaS: null };
  }
  return { outcome: "draw", ttkDeltaS: null };
}

function matchupDominanceMetric(
  attackerTtkS: number | null,
  opponentTtkS: number | null,
  ttkDeltaS: number | null,
): number {
  if (ttkDeltaS !== null) return ttkDeltaS;
  if (attackerTtkS === null && opponentTtkS !== null) return -10000 - (10000 - opponentTtkS);
  if (attackerTtkS !== null && opponentTtkS === null) return 10000 - attackerTtkS;
  return 0;
}

/**
 * Evaluate the edited unit in symmetric two-sided TTK duels against all 6 shipped
 * TacSim benchmark hulls (`line_tank`, `heavy_mk1`, `scout_mk1`, `biped_mk1`, `dray`, `corvette`).
 */
export function evaluateUnitAgainstBenchmarks(
  attacker: UnitShipModel,
  opts: {
    rangeM?: number;
    targetFacet?: DuelFacet;
    weaponOverrides?: Readonly<Record<string, Partial<WeaponBallisticsPreset>>>;
  } = {},
): UnitBenchmarkMatrixReport {
  const rangeM = Math.max(50, Math.min(4000, opts.rangeM ?? 1000));
  const targetFacet: DuelFacet =
    opts.targetFacet === "side" || opts.targetFacet === "rear" ? opts.targetFacet : "front";

  const rows: UnitBenchmarkMatchupRow[] = [];
  let winCount = 0;
  let drawCount = 0;
  let lossCount = 0;
  let ttkSum = 0;
  let killCount = 0;
  let fastestKillTargetId = "";
  let fastestKillTtk = Number.POSITIVE_INFINITY;
  let toughestMatchupTargetId = "";
  let lowestDominance = Number.POSITIVE_INFINITY;

  for (const preset of DUEL_TARGET_PRESETS) {
    const opp = buildBenchmarkOpponentModel(preset.id);
    const outSim = simulateUnitDuel(attacker, {
      targetPresetId: preset.id,
      rangeM,
      targetFacet,
      targetUnit: opp,
      weaponOverrides: opts.weaponOverrides,
    });
    const inSim = simulateUnitDuel(opp, {
      targetPresetId: attacker.unitId,
      rangeM,
      targetFacet,
      targetUnit: attacker,
      weaponOverrides: opts.weaponOverrides,
    });

    const { outcome, ttkDeltaS } = resolveHeadToHeadPair(outSim.timeToKillS, inSim.timeToKillS);
    if (outcome === "win") winCount++;
    else if (outcome === "draw") drawCount++;
    else lossCount++;

    if (outSim.timeToKillS !== null) {
      ttkSum += outSim.timeToKillS;
      killCount++;
      if (outSim.timeToKillS < fastestKillTtk) {
        fastestKillTtk = outSim.timeToKillS;
        fastestKillTargetId = preset.id;
      }
    }

    const dom = matchupDominanceMetric(outSim.timeToKillS, inSim.timeToKillS, ttkDeltaS);
    if (dom < lowestDominance) {
      lowestDominance = dom;
      toughestMatchupTargetId = preset.id;
    }

    rows.push({
      opponentId: preset.id,
      opponentLabel: preset.label,
      attackerTtkS: outSim.timeToKillS,
      opponentTtkS: inSim.timeToKillS,
      ttkDeltaS,
      outcome,
      runsDryBeforeKill: outSim.runsDryBeforeKill,
    });
  }

  const winRatePct =
    rows.length > 0
      ? roundAwayFromZeroDuel(((winCount + drawCount * 0.5) / rows.length) * 100)
      : 0;
  const avgAttackerTtkS =
    killCount > 0 ? roundAwayFromZeroDuel((ttkSum / killCount) * 10) / 10 : null;
  const metaVerdict: BenchmarkMetaVerdict =
    killCount === 0
      ? "unarmed"
      : winRatePct >= 85
        ? "overtuned"
        : winRatePct >= 50
          ? "competitive"
          : winRatePct >= 25
            ? "specialist"
            : "underpowered";

  return {
    rangeM,
    targetFacet,
    rows,
    winCount,
    drawCount,
    lossCount,
    winRatePct,
    avgAttackerTtkS,
    fastestKillTargetId,
    toughestMatchupTargetId,
    metaVerdict,
  };
}

/**
 * Run a full N×N round-robin combat duel tournament across any roster of unit designs,
 * flagging overtuned (>75% win rate) and underpowered (<25%) hulls plus a 0–100 meta balance score.
 */
export function runFleetRoundRobinTournament(
  combatants: readonly UnitShipModel[],
  opts: {
    rangeM?: number;
    targetFacet?: DuelFacet;
    weaponOverrides?: Readonly<Record<string, Partial<WeaponBallisticsPreset>>>;
  } = {},
): FleetRoundRobinReport {
  const rangeM = Math.max(50, Math.min(4000, opts.rangeM ?? 1000));
  const targetFacet: DuelFacet =
    opts.targetFacet === "side" || opts.targetFacet === "rear" ? opts.targetFacet : "front";
  const n = combatants.length;
  if (n < 2) {
    return {
      rangeM,
      targetFacet,
      combatantCount: n,
      matchCount: 0,
      standings: combatants.map((c) => ({
        unitId: c.unitId,
        label: c.label || c.unitId,
        wins: 0,
        draws: 0,
        losses: 0,
        winRatePct: 0,
        avgOutgoingTtkS: null,
        avgTtkDeltaS: null,
        status: "balanced",
      })),
      overtunedIds: [],
      underpoweredIds: [],
      winRateSpreadPct: 0,
      metaBalanceScore: 100,
      metaGrade: "A",
    };
  }

  const wins = new Array<number>(n).fill(0);
  const draws = new Array<number>(n).fill(0);
  const losses = new Array<number>(n).fill(0);
  const ttkSum = new Array<number>(n).fill(0);
  const ttkCnt = new Array<number>(n).fill(0);
  const deltaSum = new Array<number>(n).fill(0);
  const deltaCnt = new Array<number>(n).fill(0);

  for (let i = 0; i < n; i++) {
    for (let j = i + 1; j < n; j++) {
      const a = combatants[i]!;
      const b = combatants[j]!;
      const simAB = simulateUnitDuel(a, {
        targetPresetId: b.unitId,
        targetUnit: b,
        rangeM,
        targetFacet,
        weaponOverrides: opts.weaponOverrides,
      });
      const simBA = simulateUnitDuel(b, {
        targetPresetId: a.unitId,
        targetUnit: a,
        rangeM,
        targetFacet,
        weaponOverrides: opts.weaponOverrides,
      });

      if (simAB.timeToKillS !== null) {
        ttkSum[i]! += simAB.timeToKillS;
        ttkCnt[i]! += 1;
      }
      if (simBA.timeToKillS !== null) {
        ttkSum[j]! += simBA.timeToKillS;
        ttkCnt[j]! += 1;
      }

      const pair = resolveHeadToHeadPair(simAB.timeToKillS, simBA.timeToKillS);
      if (pair.outcome === "win") {
        wins[i]! += 1;
        losses[j]! += 1;
      } else if (pair.outcome === "loss") {
        losses[i]! += 1;
        wins[j]! += 1;
      } else {
        draws[i]! += 1;
        draws[j]! += 1;
      }
      if (pair.ttkDeltaS !== null) {
        deltaSum[i]! += pair.ttkDeltaS;
        deltaCnt[i]! += 1;
        deltaSum[j]! -= pair.ttkDeltaS;
        deltaCnt[j]! += 1;
      }
    }
  }

  const standings: FleetTournamentStanding[] = combatants.map((c, idx) => {
    const winRatePct = roundAwayFromZeroDuel(((wins[idx]! + draws[idx]! * 0.5) / (n - 1)) * 100);
    const avgOutgoingTtkS =
      ttkCnt[idx]! > 0 ? roundAwayFromZeroDuel((ttkSum[idx]! / ttkCnt[idx]!) * 10) / 10 : null;
    const avgTtkDeltaS =
      deltaCnt[idx]! > 0 ? roundAwayFromZeroDuel((deltaSum[idx]! / deltaCnt[idx]!) * 10) / 10 : null;
    const status: "overtuned" | "balanced" | "underpowered" =
      winRatePct > 75 ? "overtuned" : winRatePct < 25 ? "underpowered" : "balanced";
    return {
      unitId: c.unitId,
      label: c.label || c.unitId,
      wins: wins[idx]!,
      draws: draws[idx]!,
      losses: losses[idx]!,
      winRatePct,
      avgOutgoingTtkS,
      avgTtkDeltaS,
      status,
    };
  });

  standings.sort((a, b) => {
    if (b.winRatePct !== a.winRatePct) return b.winRatePct - a.winRatePct;
    const da = a.avgTtkDeltaS ?? -999999;
    const db = b.avgTtkDeltaS ?? -999999;
    if (db !== da) return db - da;
    return a.unitId < b.unitId ? -1 : a.unitId > b.unitId ? 1 : 0;
  });

  const overtunedIds = standings.filter((s) => s.status === "overtuned").map((s) => s.unitId);
  const underpoweredIds = standings.filter((s) => s.status === "underpowered").map((s) => s.unitId);
  const winRateSpreadPct =
    standings.length >= 2
      ? standings[0]!.winRatePct - standings[standings.length - 1]!.winRatePct
      : 0;
  const spreadPenalty = Math.max(0, roundAwayFromZeroDuel((winRateSpreadPct - 40) * 0.5));
  const metaBalanceScore = Math.max(
    0,
    100 - overtunedIds.length * 18 - underpoweredIds.length * 15 - spreadPenalty,
  );
  const metaGrade: "A" | "B" | "C" | "D" =
    metaBalanceScore >= 90
      ? "A"
      : metaBalanceScore >= 75
        ? "B"
        : metaBalanceScore >= 55
          ? "C"
          : "D";

  return {
    rangeM,
    targetFacet,
    combatantCount: n,
    matchCount: (n * (n - 1)) / 2,
    standings,
    overtunedIds,
    underpoweredIds,
    winRateSpreadPct,
    metaBalanceScore,
    metaGrade,
  };
}

export type CounterPickVerdict =
  | "hard_counter"
  | "favorable"
  | "contested"
  | "hard_countered";

export type TacticalCounterProfile =
  | "unarmed"
  | "overtuned"
  | "versatile_line"
  | "range_specialist"
  | "niche_support"
  | "underpowered";

export interface UnitCounterPickRow {
  opponentId: string;
  opponentLabel: string;
  winRangesCount: number;
  drawRangesCount: number;
  lossRangesCount: number;
  engagedRangesCount: number;
  bestRangeM: number;
  bestOutcome: MatchupOutcome;
  bestAttackerTtkS: number | null;
  bestOpponentTtkS: number | null;
  bestTtkDeltaS: number | null;
  counterVerdict: CounterPickVerdict;
  tacticalAdvice: string;
}

export interface UnitCounterPickMatrixReport {
  targetFacet: DuelFacet;
  rangesTested: number[];
  totalOpponents: number;
  hardCounterCount: number;
  favorableCount: number;
  contestedCount: number;
  hardCounteredCount: number;
  bandWinRatePct: number;
  preferredRangeM: number;
  bestMatchupId: string;
  worstCounterId: string;
  tacticalProfile: TacticalCounterProfile;
  rows: UnitCounterPickRow[];
  summary: string;
  markdown: string;
}

function fmtDuelTtkCell(val: number | null): string {
  return val !== null ? `${val.toFixed(1)}s` : "n/a";
}

/**
 * Evaluate the edited unit across all canonical engagement ranges against all 6
 * shipped TacSim benchmark hulls to derive optimal engagement bands, counter-pick
 * verdicts, tactical role profile, and an LF-normalized PR balance Markdown table.
 */
export function buildUnitCounterPickMatrix(
  attacker: UnitShipModel,
  opts: {
    targetFacet?: DuelFacet;
    weaponOverrides?: Readonly<Record<string, Partial<WeaponBallisticsPreset>>>;
    rangesM?: readonly number[];
  } = {},
): UnitCounterPickMatrixReport {
  const targetFacet: DuelFacet =
    opts.targetFacet === "side" || opts.targetFacet === "rear" ? opts.targetFacet : "front";
  const ranges =
    opts.rangesM && opts.rangesM.length > 0
      ? opts.rangesM.map((r) => Math.max(50, Math.min(4000, Math.round(r))))
      : [...CANONICAL_SWEEP_RANGES_M];
  const bandCount = ranges.length;
  const hardThreshold = Math.ceil(bandCount * 0.8);

  const winsPerRange = new Array<number>(bandCount).fill(0);
  const lossesPerRange = new Array<number>(bandCount).fill(0);
  const rows: UnitCounterPickRow[] = [];

  let hardCounterCount = 0;
  let favorableCount = 0;
  let contestedCount = 0;
  let hardCounteredCount = 0;
  let overallWinCells = 0;
  let overallDrawCells = 0;
  let anyEngaged = false;

  let bestMatchupId = "";
  let highestDom = Number.NEGATIVE_INFINITY;
  let worstCounterId = "";
  let lowestDom = Number.POSITIVE_INFINITY;

  for (const preset of DUEL_TARGET_PRESETS) {
    const opp = buildBenchmarkOpponentModel(preset.id);
    let winRangesCount = 0;
    let drawRangesCount = 0;
    let lossRangesCount = 0;
    let engagedRangesCount = 0;

    let bestRangeM = ranges[0] ?? 250;
    let bestOutcome: MatchupOutcome = "draw";
    let bestAttackerTtkS: number | null = null;
    let bestOpponentTtkS: number | null = null;
    let bestTtkDeltaS: number | null = null;
    let bestDom = Number.NEGATIVE_INFINITY;

    for (let ri = 0; ri < bandCount; ri++) {
      const rangeM = ranges[ri]!;
      const outSim = simulateUnitDuel(attacker, {
        targetPresetId: preset.id,
        rangeM,
        targetFacet,
        targetUnit: opp,
        weaponOverrides: opts.weaponOverrides,
      });
      const inSim = simulateUnitDuel(opp, {
        targetPresetId: attacker.unitId,
        rangeM,
        targetFacet,
        targetUnit: attacker,
        weaponOverrides: opts.weaponOverrides,
      });
      if (outSim.timeToKillS !== null) {
        engagedRangesCount++;
        anyEngaged = true;
      }

      const { outcome, ttkDeltaS } = resolveHeadToHeadPair(outSim.timeToKillS, inSim.timeToKillS);
      if (outcome === "win") {
        winRangesCount++;
        overallWinCells++;
        winsPerRange[ri]! += 1;
      } else if (outcome === "loss") {
        lossRangesCount++;
        lossesPerRange[ri]! += 1;
      } else {
        drawRangesCount++;
        overallDrawCells++;
      }

      const dom = matchupDominanceMetric(outSim.timeToKillS, inSim.timeToKillS, ttkDeltaS);
      if (dom > bestDom) {
        bestDom = dom;
        bestRangeM = rangeM;
        bestOutcome = outcome;
        bestAttackerTtkS = outSim.timeToKillS;
        bestOpponentTtkS = inSim.timeToKillS;
        bestTtkDeltaS = ttkDeltaS;
      }
    }

    let counterVerdict: CounterPickVerdict;
    if (winRangesCount >= hardThreshold) {
      counterVerdict = "hard_counter";
      hardCounterCount++;
    } else if (winRangesCount > lossRangesCount && winRangesCount >= 1) {
      counterVerdict = "favorable";
      favorableCount++;
    } else if (bestOutcome === "win" || bestOutcome === "draw") {
      counterVerdict = "contested";
      contestedCount++;
    } else {
      counterVerdict = "hard_countered";
      hardCounteredCount++;
    }

    let tacticalAdvice: string;
    if (engagedRangesCount === 0) {
      tacticalAdvice = "Out of range / unarmed vs target";
    } else if (counterVerdict === "hard_counter") {
      tacticalAdvice = `Dominates across ${winRangesCount}/${bandCount} bands (peak @ ${bestRangeM}m)`;
    } else if (counterVerdict === "favorable") {
      tacticalAdvice = `Engage @ ${bestRangeM}m (${winRangesCount}/${bandCount} winning bands)`;
    } else if (counterVerdict === "contested") {
      tacticalAdvice = `Only contest @ ${bestRangeM}m (${bestOutcome}); avoid other bands`;
    } else {
      tacticalAdvice = `Avoid frontal duel; countered across all ${bandCount} bands`;
    }

    if (
      bestDom > highestDom ||
      (bestDom === highestDom && bestMatchupId !== "" && preset.id < bestMatchupId)
    ) {
      highestDom = bestDom;
      bestMatchupId = preset.id;
    }
    if (
      bestDom < lowestDom ||
      (bestDom === lowestDom && worstCounterId !== "" && preset.id < worstCounterId)
    ) {
      lowestDom = bestDom;
      worstCounterId = preset.id;
    }

    rows.push({
      opponentId: preset.id,
      opponentLabel: preset.label,
      winRangesCount,
      drawRangesCount,
      lossRangesCount,
      engagedRangesCount,
      bestRangeM,
      bestOutcome,
      bestAttackerTtkS,
      bestOpponentTtkS,
      bestTtkDeltaS,
      counterVerdict,
      tacticalAdvice,
    });
  }

  const totalOpponents = rows.length;
  const totalCells = totalOpponents * bandCount;
  const bandWinRatePct =
    totalCells > 0
      ? roundAwayFromZeroDuel(((overallWinCells + overallDrawCells * 0.5) / totalCells) * 100)
      : 0;

  let preferredRangeM = 0;
  let bestRangeWins = 0;
  let bestRangeLosses = Number.POSITIVE_INFINITY;
  for (let ri = 0; ri < bandCount; ri++) {
    const w = winsPerRange[ri]!;
    const l = lossesPerRange[ri]!;
    if (w > 0 && (w > bestRangeWins || (w === bestRangeWins && l < bestRangeLosses))) {
      bestRangeWins = w;
      bestRangeLosses = l;
      preferredRangeM = ranges[ri]!;
    }
  }

  let tacticalProfile: TacticalCounterProfile;
  if (!anyEngaged) {
    tacticalProfile = "unarmed";
  } else if (hardCounterCount >= 5) {
    tacticalProfile = "overtuned";
  } else if (hardCounterCount + favorableCount >= 4) {
    tacticalProfile = "versatile_line";
  } else if (hardCounterCount + favorableCount >= 2) {
    tacticalProfile = "range_specialist";
  } else if (hardCounterCount + favorableCount >= 1 || contestedCount >= 2) {
    tacticalProfile = "niche_support";
  } else {
    tacticalProfile = "underpowered";
  }

  const summary = `Counter-Pick Matrix (${tacticalProfile}): ${hardCounterCount} dominant / ${favorableCount} fav / ${contestedCount} contested / ${hardCounteredCount} countered · Best band ${preferredRangeM}m (${bandWinRatePct}% cell win rate)`;

  const mdLines: string[] = [
    `### Multi-Range Counter-Pick Matrix (${targetFacet} facet)`,
    "",
    summary,
    "",
    "| Opponent | Verdict | Best Band | Win Bands | Best Out TTK | Best In TTK | Guidance |",
    "| --- | --- | ---: | ---: | ---: | ---: | --- |",
  ];
  for (const r of rows) {
    mdLines.push(
      `| ${r.opponentLabel} | ${r.counterVerdict} | ${r.bestRangeM}m | ${r.winRangesCount}/${bandCount} | ${fmtDuelTtkCell(r.bestAttackerTtkS)} | ${fmtDuelTtkCell(r.bestOpponentTtkS)} | ${r.tacticalAdvice} |`,
    );
  }

  return {
    targetFacet,
    rangesTested: ranges,
    totalOpponents,
    hardCounterCount,
    favorableCount,
    contestedCount,
    hardCounteredCount,
    bandWinRatePct,
    preferredRangeM,
    bestMatchupId,
    worstCounterId,
    tacticalProfile,
    rows,
    summary,
    markdown: mdLines.join("\n"),
  };
}
