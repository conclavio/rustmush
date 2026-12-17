// Pure ground-combat fire-control, thermal projection, range-band fit, and
// locked-target dossier calculations for the web cockpit screen.
//
// Strictly honors the arena observer rule (doc 16 §1): reads ONLY the
// decoded `CockpitFrame` payload (`arena.cockpit`) and never joins against
// any other store.

import {
  scanChips,
  type CockpitContact,
  type CockpitFrame,
  type CockpitHeat,
  type CockpitNotice,
  type CockpitWeapon,
  type ScanChip,
} from "$lib/cockpit";

export type WeaponRangeFit =
  | "close"
  | "effective"
  | "far"
  | "out_of_range"
  | "no_lock"
  | "unknown";

export interface WeaponBallisticSummary {
  id: string;
  rangeFit: WeaponRangeFit;
  rangeLabel: string;
  maxRangeM: number | null;
  ammoPct: number;
  lowAmmo: boolean;
  outOfAmmo: boolean;
  heatPerShot: number;
  isColdGun: boolean;
  projectedHeatPct: number | null;
  wouldOverheat: boolean;
}

export type ThermalTone = "nominal" | "warm" | "critical" | "overheat";

export interface ThermalTelemetry {
  current: number;
  max: number;
  pct: number;
  overheated: boolean;
  readyVolleyHeat: number;
  volleyProjectedPct: number;
  volleyWouldOverheat: boolean;
  tone: ThermalTone;
}

export type AspectTone = "advantage" | "caution" | "neutral";

export interface LockedTargetDossier {
  designator: string;
  className: string;
  relation: CockpitContact["relation"];
  party: string | null;
  rangeM: number;
  bearingDeg: number;
  relativeDeg: number;
  band: string;
  aspect: string;
  aspectLabel: string;
  aspectTone: AspectTone;
  moving: boolean;
  readsDead: boolean;
  ageS: number;
  hitPercent: number | null;
  bestWeaponId: string | null;
  bestWeaponPercent: number | null;
  bestWeaponRangeLabel: string | null;
  fatalSections: string[];
  scanChips: ScanChip[];
}

export type CombatEventTone = "kill" | "crit" | "hit" | "incoming" | "warn" | "info";

export interface CombatEventBadge {
  tone: CombatEventTone;
  tag: string;
  summary: string;
}

/**
 * Evaluates a single weapon's range-band fit against `lockRangeM`, ammo state,
 * and thermal overhead/overheat risk.
 */
export function evaluateWeaponFit(
  weapon: CockpitWeapon,
  lockRangeM: number | null,
  heat: CockpitHeat | null,
): WeaponBallisticSummary {
  const positiveBands = weapon.bands_cm.filter((cm) => cm > 0);
  const maxBandCm = positiveBands.length > 0 ? positiveBands[positiveBands.length - 1]! : 0;
  const maxRangeM = maxBandCm > 0 ? Math.round(maxBandCm / 100) : null;

  let rangeFit: WeaponRangeFit = "unknown";
  let rangeLabel = "No data";

  if (lockRangeM === null || lockRangeM < 0) {
    rangeFit = "no_lock";
    rangeLabel = maxRangeM !== null ? `Max ${maxRangeM}m` : "No lock";
  } else if (positiveBands.length > 0) {
    const rangeCm = lockRangeM * 100;
    if (rangeCm > maxBandCm) {
      rangeFit = "out_of_range";
      rangeLabel = "Out of range";
    } else if (positiveBands.length === 1) {
      rangeFit = "effective";
      rangeLabel = "Effective";
    } else if (positiveBands.length === 2) {
      if (rangeCm <= positiveBands[0]!) {
        rangeFit = "close";
        rangeLabel = "Close";
      } else {
        rangeFit = "far";
        rangeLabel = "Far";
      }
    } else {
      const closeEdge = positiveBands[0]!;
      const effectiveEdge = positiveBands[Math.floor((positiveBands.length - 1) / 2)]!;
      if (rangeCm <= closeEdge) {
        rangeFit = "close";
        rangeLabel = "Close";
      } else if (rangeCm <= effectiveEdge) {
        rangeFit = "effective";
        rangeLabel = "Effective";
      } else {
        rangeFit = "far";
        rangeLabel = "Far";
      }
    }
  }

  const hasFiniteAmmo = weapon.rounds_max > 0;
  const ammoPct = hasFiniteAmmo
    ? Math.max(0, Math.min(100, Math.round((weapon.rounds / weapon.rounds_max) * 100)))
    : 100;
  const outOfAmmo = hasFiniteAmmo && weapon.rounds <= 0;
  const lowAmmo = hasFiniteAmmo && !outOfAmmo && ammoPct <= 20;

  const isColdGun = weapon.heat_per_shot <= 0;
  let projectedHeatPct: number | null = null;
  let wouldOverheat = false;
  if (heat !== null && heat.max > 0) {
    const nextHeat = heat.heat + weapon.heat_per_shot;
    projectedHeatPct = Math.max(0, Math.min(150, Math.round((nextHeat / heat.max) * 100)));
    wouldOverheat = !isColdGun && (heat.overheated || nextHeat >= heat.max);
  }

  return {
    id: weapon.id,
    rangeFit,
    rangeLabel,
    maxRangeM,
    ammoPct,
    lowAmmo,
    outOfAmmo,
    heatPerShot: weapon.heat_per_shot,
    isColdGun,
    projectedHeatPct,
    wouldOverheat,
  };
}

/**
 * Evaluates current platform heat load and the thermal projection of firing
 * every ready weapon with ammunition in a full volley.
 */
export function evaluateThermalTelemetry(
  heat: CockpitHeat | null,
  weapons: readonly CockpitWeapon[],
): ThermalTelemetry | null {
  if (heat === null || heat.max <= 0) {
    return null;
  }
  const pct = Math.max(0, Math.min(100, Math.round((heat.heat / heat.max) * 100)));
  let readyVolleyHeat = 0;
  for (const w of weapons) {
    const hasAmmo = w.rounds_max <= 0 || w.rounds > 0;
    if (w.ready && hasAmmo && w.heat_per_shot > 0) {
      readyVolleyHeat += w.heat_per_shot;
    }
  }
  const volleyProjectedPct = Math.max(
    pct,
    Math.min(100, Math.round(((heat.heat + readyVolleyHeat) / heat.max) * 100)),
  );
  const volleyWouldOverheat =
    readyVolleyHeat > 0 && (heat.overheated || heat.heat + readyVolleyHeat >= heat.max);

  let tone: ThermalTone = "nominal";
  if (heat.overheated || pct >= 100) {
    tone = "overheat";
  } else if (pct >= 80 || volleyWouldOverheat) {
    tone = "critical";
  } else if (pct >= 55) {
    tone = "warm";
  }

  return {
    current: heat.heat,
    max: heat.max,
    pct,
    overheated: heat.overheated,
    readyVolleyHeat,
    volleyProjectedPct,
    volleyWouldOverheat,
    tone,
  };
}

/**
 * Produces a structured tactical dossier for the currently locked contact
 * purely from `frame`. Returns `null` when no lock matches a held contact.
 */
export function evaluateLockedTargetDossier(frame: CockpitFrame | null): LockedTargetDossier | null {
  if (frame === null || !frame.lock_designator) {
    return null;
  }
  const contact = frame.contacts.find((c) => c.designator === frame.lock_designator);
  if (!contact) {
    return null;
  }

  const aspectLow = (contact.aspect || "front").toLowerCase();
  let aspectLabel = "Front";
  let aspectTone: AspectTone = "neutral";
  if (aspectLow === "rear") {
    aspectLabel = "Rear exposed";
    aspectTone = "advantage";
  } else if (aspectLow === "left" || aspectLow === "right") {
    aspectLabel = aspectLow === "left" ? "Left flank" : "Right flank";
    aspectTone = "caution";
  }

  const rangeM = frame.lock_range_m ?? contact.range_m;

  let bestWeaponId: string | null = null;
  let bestWeaponPercent: number | null = null;
  let bestWeaponRangeLabel: string | null = null;

  for (const w of frame.weapons) {
    const outOfAmmo = w.rounds_max > 0 && w.rounds <= 0;
    if (outOfAmmo) continue;
    const oddsEntry = contact.odds.find((o) => o.weapon === w.id);
    const pct = w.percent ?? oddsEntry?.percent ?? null;
    if (pct === null) continue;
    const fit = evaluateWeaponFit(w, rangeM, frame.heat);
    if (fit.rangeFit === "out_of_range") continue;
    if (bestWeaponPercent === null || pct > bestWeaponPercent) {
      bestWeaponId = w.id;
      bestWeaponPercent = pct;
      bestWeaponRangeLabel = fit.rangeLabel;
    }
  }

  if (bestWeaponId === null && contact.odds.length > 0) {
    const sorted = [...contact.odds].sort((a, b) => b.percent - a.percent);
    bestWeaponId = sorted[0]!.weapon;
    bestWeaponPercent = sorted[0]!.percent;
  }

  const chips = scanChips(contact, frame.scan_tables);

  return {
    designator: contact.designator,
    className: contact.class,
    relation: contact.relation,
    party: contact.party,
    rangeM,
    bearingDeg: ((Math.round(contact.bearing_deg) % 360) + 360) % 360,
    relativeDeg: contact.relative_deg,
    band: contact.band,
    aspect: aspectLow,
    aspectLabel,
    aspectTone,
    moving: contact.moving,
    readsDead: contact.reads_dead === true,
    ageS: contact.age_s,
    hitPercent: frame.lock_percent ?? bestWeaponPercent,
    bestWeaponId,
    bestWeaponPercent,
    bestWeaponRangeLabel,
    fatalSections: contact.fatal ?? [],
    scanChips: chips,
  };
}

/**
 * Extracts high-signal combat feedback badges from the current frame's
 * structured notices (hits, kills, section crits, incoming fire, refusals).
 */
export function summarizeCombatEvents(
  notices: readonly CockpitNotice[],
  limit = 4,
): CombatEventBadge[] {
  const out: CombatEventBadge[] = [];
  for (let i = notices.length - 1; i >= 0 && out.length < limit; i -= 1) {
    const n = notices[i]!;
    const tgt = n.designator ?? "target";
    const sec = n.section ? ` (${n.section})` : "";
    switch (n.kind) {
      case "kill":
        out.push({ tone: "kill", tag: "Kill", summary: `${tgt} destroyed` });
        break;
      case "target_section_lost":
        out.push({ tone: "crit", tag: "Crit", summary: `${tgt}${sec} lost` });
        break;
      case "hit":
        out.push({
          tone: "hit",
          tag: "Hit",
          summary: `${tgt}${sec}${n.spent ? " (spent)" : ""}`,
        });
        break;
      case "miss":
        out.push({ tone: "info", tag: "Miss", summary: `Wide on ${tgt}` });
        break;
      case "struck":
        out.push({ tone: "incoming", tag: "Incoming", summary: `Struck${sec}` });
        break;
      case "section_lost":
        out.push({ tone: "incoming", tag: "Damage", summary: `Section lost${sec}` });
        break;
      case "destroyed":
        out.push({ tone: "incoming", tag: "Wreck", summary: "Hull destroyed" });
        break;
      case "slot_fired":
        out.push({
          tone: "info",
          tag: `S${n.slot?.slot ?? "?"}`,
          summary: `${n.weapon ?? "gun"} fired${n.slot?.percent != null ? ` (${n.slot.percent}%)` : ""}`,
        });
        break;
      case "refused":
        out.push({
          tone: "warn",
          tag: "Refused",
          summary: `${n.order ?? "order"}: ${n.refusal ?? "blocked"}`,
        });
        break;
      default:
        break;
    }
  }
  return out;
}
