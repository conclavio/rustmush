// Pure DOM-free Ship & Combat Unit Designer model, Tsiolkovsky drive/transit
// physics calculator, validation engine, and immutable pack mutations
// (Content Studio PR 5).
import type { JsonValue } from "../proto";
import type { UnitCatalogEntry } from "./store";

export const KNOWN_WEAPONS = [
  "tacsim.weapon.cannon_105",
  "tacsim.weapon.mg_coax",
  "tacsim.weapon.laser_mk1",
  "tacsim.weapon.autocannon_30",
  "tacsim.weapon.missile_lr",
] as const;

export const KNOWN_SENSORS = [
  "tacsim.sensor.visual_mk1",
  "tacsim.sensor.thermal_mk1",
] as const;

export const KNOWN_ECM_PODS = [
  "tacsim.sensor.ecm_mk1",
] as const;

export const KNOWN_ECCM_FILTERS = [
  "tacsim.sensor.eccm_mk1",
] as const;

export const KNOWN_CORES = [
  "tacsim.core.doctrine",
  "tacsim.core.line",
  "tacsim.core.command",
] as const;

export const KNOWN_PLANTS = [
  "tacsim.plant.light_mk1",
  "tacsim.plant.vehicle_mk1",
  "tacsim.plant.walker_mk1",
  "tacsim.plant.hauler_mk1",
  "tacsim.plant.capital_mk1",
  "tacsim.plant.station_mk1",
] as const;

export const UNIT_CLASSES = [
  "armour",
  "walker",
  "drone",
  "hauler",
  "vehicle",
  "station",
  "capital",
] as const;

export interface SectionFacet {
  id: string;
  armor: number;
}

export interface UnitSectionModel {
  id: string;
  internals: number;
  facets: SectionFacet[];
  consequences: string[];
  struckThrough: { section: string; facet: string } | null;
  totalArmor: number;
}

export interface UnitComponentModel {
  index: number;
  id: string;
  section: string;
  roleKind: string;
  refId: string;
  coaxial: boolean;
}

export interface FacetWeightBand {
  band: string;
  weights: Array<{ section: string; weight: number }>;
  totalWeight: number;
}

export interface SilhouetteBand {
  band: string;
  widthCm: number;
  heightCm: number;
}

export interface StowageBayModel {
  id: string;
  accepts: string[];
  maxMassKg: number | null;
  maxVolumeL: number | null;
  maxItems: number | null;
}

export interface ShipInteriorRoom {
  id: string;
  name: string;
  kind: string;
  shortDesc: string;
  desc: string;
  detailsCount: number;
}

export interface ShipInteriorExit {
  index: number;
  from: string;
  to: string;
  names: string[];
}

export interface ShipPerformanceMetrics {
  hasDrive: boolean;
  dryMassT: number;
  propellantMassT: number;
  wetMassT: number;
  wetDryRatio: number;
  loadedDeltaVKms: number;
  emptyDeltaVKms: number;
  effectiveAccelG: number;
  landingAccelG: number;
  ceresStickneyDays: number | null;
}

export interface UnitShipValidationIssue {
  severity: "error" | "warning";
  code: string;
  message: string;
}

export interface UnitShipModel {
  packId: string;
  unitId: string;
  label: string;
  unitClass: string;
  isShip: boolean;
  sensorHeightCm: number;
  heatMax: number | null;
  heatDissipationPerS: number | null;
  note: string;
  sections: UnitSectionModel[];
  components: UnitComponentModel[];
  facetBands: FacetWeightBand[];
  silhouettes: SilhouetteBand[];
  mobilityKind: string;
  maxSpeedCms: number;
  accelCms2: number;
  brakeCms2: number;
  turnRateMdegS: number;
  reverseFactorPct: number;
  hasLogistics: boolean;
  dryMassT: number;
  berths: number;
  occupantAllowanceKg: number;
  payloadCeilingKg: number;
  hasDrive: boolean;
  driveClass: string;
  accelMg: number;
  exhaustKms: number;
  landingAccelMg: number;
  stowage: StowageBayModel[];
  hasInterior: boolean;
  interiorSpace: string;
  interiorRooms: ShipInteriorRoom[];
  interiorExits: ShipInteriorExit[];
  totalArmor: number;
  totalInternals: number;
  maxSectionArmor: number;
}

function asObj(v: unknown): Record<string, unknown> | null {
  return v && typeof v === "object" && !Array.isArray(v)
    ? (v as Record<string, unknown>)
    : null;
}

function asStr(v: unknown, fb = ""): string {
  return typeof v === "string" ? v : fb;
}

function asNum(v: unknown, fb = 0): number {
  return typeof v === "number" && Number.isFinite(v) ? v : fb;
}

function cloneDoc(doc: JsonValue): Record<string, unknown> {
  return JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
}

function findPrimaryUnitEntry(
  root: Record<string, unknown>,
): { unitId: string; def: Record<string, unknown> } | null {
  const entries = asObj(root.entries);
  if (!entries) return null;
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObj(raw);
    if (asStr(entry?.kind) === "unit") {
      const def = asObj(entry?.def);
      if (def) return { unitId: id, def };
    }
  }
  return null;
}

/** The unit that a pack holds, or null for any other document. The studio edits the first one. */
export function unitEntryOf(
  doc: JsonValue | null,
): { unitId: string; def: Record<string, unknown> } | null {
  const root = asObj(doc);
  return root ? findPrimaryUnitEntry(root) : null;
}

/**
 * The class the server reads: the authored one, else walker if the unit's first mobility mode is
 * legged, else armour (`UnitSpec::class_of` and `MobilityDef::modes` in
 * crates/tacsim/src/definitions/unit.rs).
 */
export function unitClassOf(def: Record<string, unknown>): string {
  const authored = asStr(def.class).trim();
  if (authored) return authored;
  const mobility = asObj(def.mobility);
  const first = ["tracked", "wheeled", "legged"].find((mode) => asObj(mobility?.[mode]));
  return first === "legged" ? "walker" : "armour";
}

/**
 * False for a hull whose rack a ground preset would strip: a ship, a station, or a hull with a relay
 * socket.
 */
export function takesGroundLoadout(model: UnitShipModel): boolean {
  return (
    !model.isShip &&
    model.unitClass !== "station" &&
    !model.components.some((c) => c.roleKind === "relay")
  );
}

export function extractUnitShipModel(doc: JsonValue | null): UnitShipModel | null {
  const root = asObj(doc);
  if (!root) return null;
  const found = findPrimaryUnitEntry(root);
  if (!found) return null;

  const packId = asStr(asObj(root.manifest)?.id, "tacsim.pack.custom");
  const { unitId, def } = found;
  const label = asStr(def.label, unitId);
  const unitClass = unitClassOf(def);

  const sections: UnitSectionModel[] = [];
  let totalArmor = 0;
  let totalInternals = 0;
  let maxSectionArmor = 0;

  for (const rawSec of Array.isArray(def.sections) ? def.sections : []) {
    const sec = asObj(rawSec);
    if (!sec) continue;
    const facets: SectionFacet[] = [];
    let secArmor = 0;
    for (const rawF of Array.isArray(sec.facets) ? sec.facets : []) {
      const f = asObj(rawF);
      if (!f) continue;
      const armor = Math.max(0, Math.round(asNum(f.armor, 0)));
      facets.push({ id: asStr(f.id, "front"), armor });
      secArmor += armor;
    }
    const internals = Math.max(0, Math.round(asNum(sec.internals, 0)));
    const consequences = (Array.isArray(sec.consequences) ? sec.consequences : [])
      .map((c) => asStr(asObj(c)?.kind))
      .filter((k) => k.length > 0);
    const stObj = asObj(sec.struck_through);
    const struckThrough = stObj
      ? { section: asStr(stObj.section), facet: asStr(stObj.facet) }
      : null;

    totalArmor += secArmor;
    totalInternals += internals;
    if (secArmor > maxSectionArmor) maxSectionArmor = secArmor;

    sections.push({
      id: asStr(sec.id, "hull"),
      internals,
      facets,
      consequences,
      struckThrough,
      totalArmor: secArmor,
    });
  }

  const components: UnitComponentModel[] = [];
  (Array.isArray(def.components) ? def.components : []).forEach((rawC, index) => {
    const c = asObj(rawC);
    if (!c) return;
    const role = asObj(c.role);
    const roleKind = asStr(role?.kind, asStr(c.role, "other"));
    let refId = "";
    if (role) {
      refId =
        asStr(role.weapon) ||
        asStr(role.sensor) ||
        asStr(role.core) ||
        asStr(role.plant) ||
        asStr(role.tool) ||
        asStr(role.capability);
    }
    components.push({
      index,
      id: asStr(c.id, `comp_${index}`),
      section: asStr(c.section, sections[0]?.id ?? "hull"),
      roleKind,
      refId,
      coaxial: role?.coaxial === true,
    });
  });

  const facetBands: FacetWeightBand[] = [];
  for (const rawBand of Array.isArray(def.facets) ? def.facets : []) {
    const b = asObj(rawBand);
    if (!b) continue;
    const weights = (Array.isArray(b.sections) ? b.sections : [])
      .map((rawW) => asObj(rawW))
      .filter((x): x is Record<string, unknown> => x !== null)
      .map((w) => ({
        section: asStr(w.section),
        weight: Math.round(asNum(w.weight, 0)),
      }));
    const totalWeight = weights.reduce((acc, w) => acc + w.weight, 0);
    facetBands.push({ band: asStr(b.band), weights, totalWeight });
  }

  const silhouettes: SilhouetteBand[] = [];
  for (const rawSil of Array.isArray(def.silhouettes) ? def.silhouettes : []) {
    const s = asObj(rawSil);
    if (!s) continue;
    silhouettes.push({
      band: asStr(s.band),
      widthCm: asNum(s.width_cm, 300),
      heightCm: asNum(s.height_cm, 200),
    });
  }

  const mobObj = asObj(def.mobility);
  let mobilityKind = "none";
  let maxSpeedCms = 0;
  let accelCms2 = 0;
  let brakeCms2 = 0;
  let turnRateMdegS = 0;
  let reverseFactorPct = 50;
  if (mobObj) {
    const firstKey = Object.keys(mobObj)[0];
    if (firstKey) {
      mobilityKind = firstKey;
      const m = asObj(mobObj[firstKey]);
      if (m) {
        maxSpeedCms = asNum(m.max_speed_cms, 0);
        accelCms2 = asNum(m.accel_cms2, 0);
        brakeCms2 = asNum(m.brake_cms2, 0);
        turnRateMdegS = asNum(m.turn_rate_mdeg_s, 0);
        reverseFactorPct = asNum(m.reverse_factor_pct, 50);
      }
    }
  }

  const logObj = asObj(def.logistics);
  const driveObj = asObj(logObj?.drive);
  const flipObj = asObj(asObj(driveObj?.law)?.flip);
  const stowage: StowageBayModel[] = [];
  const stowObj = asObj(logObj?.stowage);
  if (stowObj) {
    for (const [bayId, rawBay] of Object.entries(stowObj)) {
      const bay = asObj(rawBay);
      if (!bay) continue;
      const limits = asObj(bay.limits);
      stowage.push({
        id: bayId,
        accepts: Array.isArray(bay.accepts)
          ? bay.accepts.filter((x): x is string => typeof x === "string")
          : [],
        maxMassKg:
          typeof limits?.["si.mass_kg"] === "number" && Number.isFinite(limits["si.mass_kg"])
            ? limits["si.mass_kg"]
            : null,
        maxVolumeL:
          typeof limits?.["si.volume_l"] === "number" && Number.isFinite(limits["si.volume_l"])
            ? limits["si.volume_l"]
            : null,
        maxItems:
          typeof bay.maximum_items === "number" && Number.isFinite(bay.maximum_items)
            ? bay.maximum_items
            : null,
      });
    }
  }

  const intObj = asObj(def.interior);
  const interiorRooms: ShipInteriorRoom[] = [];
  for (const rawR of Array.isArray(intObj?.rooms) ? intObj.rooms : []) {
    const r = asObj(rawR);
    if (!r) continue;
    const det = asObj(r.details);
    interiorRooms.push({
      id: asStr(r.id),
      name: asStr(r.name, asStr(r.id)),
      kind: asStr(r.kind, "walkable"),
      shortDesc: asStr(r.short_desc),
      desc: asStr(r.desc),
      detailsCount: det ? Object.keys(det).length : 0,
    });
  }
  const interiorExits: ShipInteriorExit[] = [];
  (Array.isArray(intObj?.exits) ? intObj.exits : []).forEach((rawEx, index) => {
    const ex = asObj(rawEx);
    if (!ex) return;
    interiorExits.push({
      index,
      from: asStr(ex.from),
      to: asStr(ex.to),
      names: Array.isArray(ex.names)
        ? ex.names.filter((x): x is string => typeof x === "string")
        : [],
    });
  });

  const hasDrive = driveObj !== null;
  const isShip = hasDrive || unitClass === "hauler" || unitClass === "capital";

  return {
    packId,
    unitId,
    label,
    unitClass,
    isShip,
    sensorHeightCm: asNum(def.sensor_height_cm, 150),
    heatMax: typeof def.heat_max === "number" && Number.isFinite(def.heat_max) ? def.heat_max : null,
    heatDissipationPerS:
      typeof def.heat_dissipation_per_s === "number" && Number.isFinite(def.heat_dissipation_per_s)
        ? def.heat_dissipation_per_s
        : null,
    note: asStr(def.note),
    sections,
    components,
    facetBands,
    silhouettes,
    mobilityKind,
    maxSpeedCms,
    accelCms2,
    brakeCms2,
    turnRateMdegS,
    reverseFactorPct,
    hasLogistics: logObj !== null,
    dryMassT: asNum(logObj?.dry_mass_t, 0),
    berths: asNum(logObj?.berths, 0),
    occupantAllowanceKg: asNum(logObj?.occupant_allowance_kg, 100),
    payloadCeilingKg: asNum(logObj?.payload_ceiling_kg, 0),
    hasDrive,
    driveClass: asStr(driveObj?.class),
    accelMg: asNum(flipObj?.accel_mg, 0),
    exhaustKms: asNum(flipObj?.exhaust_kms, 0),
    landingAccelMg: asNum(flipObj?.landing_accel_mg, 0),
    stowage,
    hasInterior: intObj !== null,
    interiorSpace: asStr(intObj?.space),
    interiorRooms,
    interiorExits,
    totalArmor,
    totalInternals,
    maxSectionArmor,
  };
}

/**
 * The catalog row the server would send for a unit that is not published yet (`summarize_unit_entry` in
 * crates/tacsim/src/content_studio.rs).
 */
export function unitCatalogRow(
  packId: string,
  repoPath: string,
  unitId: string,
  def: JsonValue,
): UnitCatalogEntry | null {
  const model = extractUnitShipModel({
    manifest: { id: packId },
    entries: { [unitId]: { kind: "unit", def } },
  });
  if (!model) return null;
  const weaponSlots = model.components.filter((c) => c.roleKind === "weapon").map((c) => c.id);
  return {
    pack_id: packId,
    repo_path: repoPath,
    unit_id: unitId,
    label: model.label,
    class: model.unitClass,
    is_ship: model.isShip,
    total_armor: model.totalArmor,
    total_internals: model.totalInternals,
    section_count: model.sections.length,
    sections: model.sections.map((s) => s.id),
    section_facets: Object.fromEntries(model.sections.map((s) => [s.id, s.facets.map((f) => f.id)])),
    weapon_count: weaponSlots.length,
    weapon_slots: weaponSlots,
    interior_room_count: model.interiorRooms.length,
    dry_mass_t: model.dryMassT,
  };
}

/** The studio's one reference chord from Ceres to Phobos, for this chip and the rail audit's leg. */
export const CERES_PHOBOS_AU = 1.3;

/**
 * Compute Tsiolkovsky delta-v, wet/dry ratio, and Ceres-Phobos flip-burn transit
 * estimate over {@link CERES_PHOBOS_AU} for any ship chassis.
 */
export function computeShipPerformance(model: UnitShipModel): ShipPerformanceMetrics {
  const propBay = model.stowage.find((b) => b.id === "propellant");
  const propMassT = (propBay?.maxMassKg ?? 0) / 1000;
  const dryMassT = Math.max(0, model.dryMassT);
  const wetMassT = dryMassT + Math.max(0, model.payloadCeilingKg) / 1000;
  const wetDryRatio = dryMassT > 0 ? wetMassT / dryMassT : 1;
  const dryPlusCargoT = Math.max(1, wetMassT - propMassT);

  const loadedDeltaVKms =
    model.hasDrive && model.exhaustKms > 0 && wetMassT > dryPlusCargoT
      ? model.exhaustKms * Math.log(wetMassT / dryPlusCargoT)
      : 0;
  const emptyDeltaVKms =
    model.hasDrive && model.exhaustKms > 0 && dryMassT > 0 && propMassT > 0
      ? model.exhaustKms * Math.log((dryMassT + propMassT) / dryMassT)
      : 0;

  const effectiveAccelG = model.accelMg / 1000;
  const landingAccelG = model.landingAccelMg / 1000;
  let ceresStickneyDays: number | null = null;
  if (model.hasDrive && model.accelMg > 0) {
    // Constant brachistochrone flip: t = 2 * sqrt(d / a)
    const accelMps2 = (model.accelMg / 1000) * 9.80665;
    const distanceM = CERES_PHOBOS_AU * 149_597_870_700;
    const seconds = 2 * Math.sqrt(distanceM / accelMps2);
    ceresStickneyDays = seconds / 86_400;
  }

  return {
    hasDrive: model.hasDrive,
    dryMassT,
    propellantMassT: propMassT,
    wetMassT,
    wetDryRatio,
    loadedDeltaVKms,
    emptyDeltaVKms,
    effectiveAccelG,
    landingAccelG,
    ceresStickneyDays,
  };
}

export function validateUnitShipModel(model: UnitShipModel): UnitShipValidationIssue[] {
  const issues: UnitShipValidationIssue[] = [];
  const secIds = new Set<string>();

  if (model.sections.length === 0) {
    issues.push({
      severity: "error",
      code: "no_sections",
      message: "Unit must declare at least one structural section.",
    });
  }

  const secById = new Map<string, UnitSectionModel>();
  for (const sec of model.sections) {
    if (sec.id && secIds.has(sec.id)) {
      issues.push({
        severity: "error",
        code: "duplicate_section_id",
        message: `Section id "${sec.id}" is declared more than once.`,
      });
    } else if (sec.id) {
      secIds.add(sec.id);
      secById.set(sec.id, sec);
    }
    if (sec.facets.length === 0 && !sec.struckThrough) {
      issues.push({
        severity: "error",
        code: "missing_struck_through",
        message: `Section "${sec.id}" has no facets and must declare struck_through.`,
      });
    }
    for (const facet of sec.facets) {
      if (facet.armor < 1) {
        issues.push({
          severity: "error",
          code: "invalid_facet_armor",
          message: `Section "${sec.id}" facet "${facet.id}" has ${facet.armor} armor; the loader needs at least 1.`,
        });
      }
    }
    if (sec.internals < 1) {
      issues.push({
        severity: "error",
        code: "invalid_internals",
        message: `Section "${sec.id}" has ${sec.internals} internals; the loader needs at least 1.`,
      });
    }
  }

  for (const sec of model.sections) {
    if (sec.struckThrough) {
      const host = secById.get(sec.struckThrough.section);
      const hasFacet = host?.facets.some((f) => f.id === sec.struckThrough?.facet) ?? false;
      if (!host || !hasFacet) {
        issues.push({
          severity: "error",
          code: "broken_struck_through",
          message: `Section "${sec.id}" struck_through "${sec.struckThrough.section}.${sec.struckThrough.facet}" does not exist.`,
        });
      }
    }
  }

  if (model.facetBands.length === 0) {
    issues.push({
      severity: "error",
      code: "missing_facets",
      message: "Unit must declare at least one facet hit-attribution band.",
    });
  }

  const seenBands = new Set<string>();
  for (const band of model.facetBands) {
    if (band.band && seenBands.has(band.band)) {
      issues.push({
        severity: "error",
        code: "duplicate_facet_band",
        message: `Facet band "${band.band}" is declared more than once.`,
      });
    } else if (band.band) {
      seenBands.add(band.band);
    }
    if (band.weights.length === 0 || band.totalWeight <= 0) {
      issues.push({
        severity: "error",
        code: "bad_hit_weights",
        message: `Facet band "${band.band}" weights sum to ${band.totalWeight} (loader requires positive total weight).`,
      });
    }
    for (const w of band.weights) {
      if (!secIds.has(w.section)) {
        issues.push({
          severity: "error",
          code: "dangling_weight_section",
          message: `Facet band "${band.band}" references unknown section "${w.section}".`,
        });
      }
    }
  }

  if (model.facetBands.length > 0 && model.silhouettes.length !== model.facetBands.length) {
    issues.push({
      severity: "error",
      code: "silhouette_band_mismatch",
      message: `Unit declares ${model.facetBands.length} facet band(s) but ${model.silhouettes.length} silhouette(s).`,
    });
  }
  for (const sil of model.silhouettes) {
    if (seenBands.size > 0 && !seenBands.has(sil.band)) {
      issues.push({
        severity: "error",
        code: "silhouette_band_mismatch",
        message: `Silhouette "${sil.band}" names a band not declared in facets.`,
      });
    }
    if (sil.widthCm <= 0 || sil.heightCm <= 0) {
      issues.push({
        severity: "error",
        code: "invalid_silhouette_size",
        message: `Silhouette "${sil.band}" dimensions (${sil.widthCm}x${sil.heightCm} cm) must be positive.`,
      });
    }
  }

  if (model.mobilityKind === "none") {
    issues.push({
      severity: "error",
      code: "no_mobility_mode",
      message: "Unit must declare at least one mobility mode (tracked, wheeled, or legged).",
    });
  }

  if (model.sensorHeightCm <= 0) {
    issues.push({
      severity: "error",
      code: "invalid_sensor_height",
      message: `sensor_height_cm (${model.sensorHeightCm}) must be positive.`,
    });
  }

  let hasHeatWeapon = false;
  let coreCount = 0;
  const seenCompIds = new Set<string>();
  for (const comp of model.components) {
    if (comp.id) {
      if (seenCompIds.has(comp.id)) {
        issues.push({
          severity: "error",
          code: "duplicate_component_id",
          message: `Component id "${comp.id}" is declared more than once.`,
        });
      } else {
        seenCompIds.add(comp.id);
      }
    }
    if (!secIds.has(comp.section)) {
      issues.push({
        severity: "error",
        code: "dangling_component_section",
        message: `Component "${comp.id}" is mounted on unknown section "${comp.section}".`,
      });
    }
    if (comp.roleKind === "core") {
      coreCount += 1;
    }
    if (comp.roleKind === "sensor" && (comp.refId.includes("ecm") || comp.refId.includes("eccm"))) {
      issues.push({
        severity: "error",
        code: "pod_mounted_as_sight",
        message: `Component "${comp.id}" mounts pod "${comp.refId}" with role "sensor"; use "ecm" or "eccm" so it does not shadow the sight.`,
      });
    }
    if (comp.roleKind === "weapon" && comp.refId === "tacsim.weapon.laser_mk1") {
      hasHeatWeapon = true;
    }
  }

  if (coreCount > 1) {
    issues.push({
      severity: "error",
      code: "multiple_cores",
      message: `Unit declares ${coreCount} core components (loader allows at most 1).`,
    });
  }

  const hasHeatMax = model.heatMax !== null && model.heatMax > 0;
  const hasHeatDiss = model.heatDissipationPerS !== null && model.heatDissipationPerS > 0;
  if (hasHeatMax !== hasHeatDiss) {
    issues.push({
      severity: "error",
      code: "mismatched_heat_pair",
      message: "Unit must declare heat_max and heat_dissipation_per_s together or neither.",
    });
  }

  if (hasHeatWeapon && (!hasHeatMax || !hasHeatDiss)) {
    issues.push({
      severity: "error",
      code: "missing_heat_sink",
      message: "Units mounting laser_mk1 must set heat_max and heat_dissipation_per_s.",
    });
  }

  if (
    !model.hasLogistics &&
    (model.hasInterior || model.unitClass === "hauler" || model.unitClass === "vehicle")
  ) {
    issues.push({
      severity: "error",
      code: "missing_logistics",
      message: "Haulers, vehicles, and units with an interior must declare a logistics block.",
    });
  }

  if (model.hasLogistics) {
    if (model.dryMassT <= 0) {
      issues.push({
        severity: "error",
        code: "invalid_logistics",
        message: "Logistics dry_mass_t must be positive.",
      });
    }
    if (model.berths < 1 || model.berths > 16) {
      issues.push({
        severity: "error",
        code: "invalid_logistics",
        message: `Logistics berths (${model.berths}) must lie in 1..16.`,
      });
    }
    if (model.occupantAllowanceKg < 1 || model.occupantAllowanceKg > 1000) {
      issues.push({
        severity: "error",
        code: "invalid_logistics",
        message: `Logistics occupant_allowance_kg (${model.occupantAllowanceKg}) must lie in 1..1000.`,
      });
    }
    if (model.stowage.length === 0) {
      issues.push({
        severity: "error",
        code: "invalid_logistics",
        message: "Logistics must declare at least one stowage bay.",
      });
    }
  }

  // Ship interior loader & connectivity checks
  if (model.hasInterior) {
    const walkable = model.interiorRooms.filter((r) => r.kind === "walkable");
    const stores = model.interiorRooms.filter((r) => r.kind === "store");
    if (stores.length !== 1) {
      issues.push({
        severity: "error",
        code: "invalid_interior_store",
        message: `Ship interior must declare exactly 1 store compartment (found ${stores.length}).`,
      });
    }
    if (!walkable.some((r) => r.id === model.interiorSpace)) {
      issues.push({
        severity: "error",
        code: "invalid_interior_space",
        message: `Interior entry space "${model.interiorSpace}" must name a walkable compartment.`,
      });
    }
    const roomSet = new Set<string>(model.interiorRooms.map((r) => r.id));
    const walkableSet = new Set<string>(walkable.map((r) => r.id));
    const adj = new Map<string, Set<string>>();
    for (const r of model.interiorRooms) adj.set(r.id, new Set<string>());
    for (const ex of model.interiorExits) {
      if (!roomSet.has(ex.from) || !roomSet.has(ex.to)) {
        issues.push({
          severity: "error",
          code: "dangling_interior_exit",
          message: `Interior exit ${ex.from} -> ${ex.to} references a missing compartment.`,
        });
        continue;
      }
      if (ex.from === ex.to || !walkableSet.has(ex.from) || !walkableSet.has(ex.to)) {
        issues.push({
          severity: "error",
          code: "invalid_interior_exit",
          message: `Interior exit ${ex.from} -> ${ex.to} must link two distinct walkable compartments.`,
        });
      }
      if (ex.names.length !== 2) {
        issues.push({
          severity: "error",
          code: "invalid_interior_exit",
          message: `Interior exit ${ex.from} -> ${ex.to} must declare 2 bidirectional names (found ${ex.names.length}).`,
        });
      }
      adj.get(ex.from)?.add(ex.to);
      adj.get(ex.to)?.add(ex.from);
    }
    if (model.interiorRooms.length > 1) {
      const start = roomSet.has(model.interiorSpace)
        ? model.interiorSpace
        : walkable[0]?.id ?? model.interiorRooms[0]!.id;
      const seen = new Set<string>([start]);
      const q: string[] = [start];
      while (q.length > 0) {
        const cur = q.shift()!;
        for (const nxt of adj.get(cur) ?? []) {
          if (!seen.has(nxt)) {
            seen.add(nxt);
            q.push(nxt);
          }
        }
      }
      for (const r of walkable) {
        if (!seen.has(r.id)) {
          issues.push({
            severity: "warning",
            code: "unreachable_compartment",
            message: `Walkable compartment "${r.name}" (${r.id}) is disconnected from ${start}.`,
          });
        }
      }
    }
  }

  return issues;
}

// ---------------------------------------------------------------------------
// Immutable Unit & Ship Mutations
// ---------------------------------------------------------------------------

export function updateUnitIdentity(
  doc: JsonValue,
  patch: {
    label?: string;
    unitClass?: string;
    sensorHeightCm?: number;
    heatMax?: number | null;
    heatDissipationPerS?: number | null;
    note?: string;
  },
): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found) return doc;
  const { def } = found;
  if (patch.label !== undefined) def.label = patch.label;
  if (patch.unitClass !== undefined) def.class = patch.unitClass;
  if (patch.sensorHeightCm !== undefined && Number.isFinite(patch.sensorHeightCm)) {
    def.sensor_height_cm = Math.max(10, Math.round(patch.sensorHeightCm));
  }
  if (patch.heatMax !== undefined) {
    if (patch.heatMax === null || (Number.isFinite(patch.heatMax) && patch.heatMax <= 0)) {
      delete def.heat_max;
    } else if (Number.isFinite(patch.heatMax)) {
      def.heat_max = Math.round(patch.heatMax);
    }
  }
  if (patch.heatDissipationPerS !== undefined) {
    if (
      patch.heatDissipationPerS === null ||
      (Number.isFinite(patch.heatDissipationPerS) && patch.heatDissipationPerS <= 0)
    ) {
      delete def.heat_dissipation_per_s;
    } else if (Number.isFinite(patch.heatDissipationPerS)) {
      def.heat_dissipation_per_s = Math.round(patch.heatDissipationPerS);
    }
  }
  if (patch.note !== undefined) def.note = patch.note;
  return next as JsonValue;
}

export function updateSectionArmor(
  doc: JsonValue,
  sectionId: string,
  facetId: string,
  armor: number,
): JsonValue {
  if (!Number.isFinite(armor)) return doc;
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found || !Array.isArray(found.def.sections)) return doc;
  for (const rawSec of found.def.sections) {
    const sec = asObj(rawSec);
    if (asStr(sec?.id) !== sectionId) continue;
    const facets = Array.isArray(sec?.facets) ? sec.facets : [];
    for (const rawF of facets) {
      const f = asObj(rawF);
      if (asStr(f?.id) === facetId) {
        f!.armor = Math.max(1, Math.round(armor));
        return next as JsonValue;
      }
    }
  }
  return doc;
}

export function updateSectionInternals(
  doc: JsonValue,
  sectionId: string,
  internals: number,
): JsonValue {
  if (!Number.isFinite(internals)) return doc;
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found || !Array.isArray(found.def.sections)) return doc;
  for (const rawSec of found.def.sections) {
    const sec = asObj(rawSec);
    if (asStr(sec?.id) === sectionId) {
      sec!.internals = Math.max(1, Math.round(internals));
      return next as JsonValue;
    }
  }
  return doc;
}

export type UnitComponentRoleKind = "weapon" | "sensor" | "ecm" | "eccm" | "core" | "power";

/**
 * A sensor role. A thermal sight carries the thermal channel that every shipped unit with that sight
 * carries. Without this block the server reads no thermal signature (`ComponentRole::Sensor` in
 * crates/tacsim/src/definitions/unit.rs).
 */
export function sensorRole(sensor: string): Record<string, unknown> {
  const role: Record<string, unknown> = { kind: "sensor", sensor };
  if (sensor === "tacsim.sensor.thermal_mk1") role.thermal = { powered_permille: 650, cold_permille: 120 };
  return role;
}

/** A power role with every field the loader needs (`ComponentRole::Power` has no defaults). */
export function powerRole(plant: string): Record<string, unknown> {
  return {
    kind: "power",
    plant,
    capability: "tacsim.power",
    states: ["off", "starting", "online"],
    initial: "off",
  };
}

export function addUnitComponent(
  doc: JsonValue,
  params: {
    id: string;
    section: string;
    roleKind: UnitComponentRoleKind;
    refId: string;
    coaxial?: boolean;
  },
): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found) return doc;
  const comps = Array.isArray(found.def.components)
    ? [...(found.def.components as Array<Record<string, unknown>>)]
    : [];

  // Auto-promote jamming/filter pods out of `sensor` so they never shadow the unit's sight (unit.rs:486-517)
  let effectiveRole: UnitComponentRoleKind = params.roleKind;
  if (effectiveRole === "sensor") {
    const refLower = params.refId.toLowerCase();
    if (refLower.includes("eccm")) effectiveRole = "eccm";
    else if (refLower.includes("ecm")) effectiveRole = "ecm";
  }

  let role: Record<string, unknown>;
  if (effectiveRole === "weapon") {
    role = { kind: "weapon", weapon: params.refId, coaxial: params.coaxial === true };
  } else if (effectiveRole === "sensor") {
    role = sensorRole(params.refId);
  } else if (effectiveRole === "ecm") {
    role = { kind: "ecm", sensor: params.refId };
  } else if (effectiveRole === "eccm") {
    role = { kind: "eccm", sensor: params.refId };
  } else if (effectiveRole === "core") {
    role = { kind: "core", core: params.refId };
  } else {
    role = powerRole(params.refId);
  }

  let compId = params.id.trim() || `${effectiveRole}_${comps.length + 1}`;
  let suffix = 2;
  while (comps.some((c) => asStr(c.id) === compId)) {
    compId = `${params.id.trim() || effectiveRole}_${suffix}`;
    suffix++;
  }

  comps.push({
    id: compId,
    section: params.section,
    role,
  });
  found.def.components = comps;

  if (params.roleKind === "weapon") ensureHeatSink(found.def, params.refId);

  return next as JsonValue;
}

/** A laser needs a heat ceiling and cooling: the loader refuses a unit that has one without them. */
function ensureHeatSink(def: Record<string, unknown>, gun: string): void {
  if (gun !== "tacsim.weapon.laser_mk1") return;
  if (typeof def.heat_max !== "number" || def.heat_max <= 0) def.heat_max = 100;
  if (typeof def.heat_dissipation_per_s !== "number" || def.heat_dissipation_per_s <= 0) {
    def.heat_dissipation_per_s = 10;
  }
}

/** The field of a component's role that names its part. */
const PART_FIELDS: Readonly<Record<UnitComponentRoleKind, string>> = {
  weapon: "weapon",
  sensor: "sensor",
  ecm: "sensor",
  eccm: "sensor",
  core: "core",
  power: "plant",
};

/** Put another part in a component's place. Its id, its section and the rest of its role stay. */
export function refitUnitComponent(doc: JsonValue, index: number, part: string): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  const comps = found?.def.components;
  const comp = asObj(Array.isArray(comps) ? comps[index] : null);
  const role = asObj(comp?.role);
  const kind = asStr(role?.kind) as UnitComponentRoleKind;
  const field = PART_FIELDS[kind];
  if (!found || !comp || !role || !field || !part || role[field] === part) return doc;
  role[field] = part;
  if (kind === "sensor") {
    // The thermal channel comes and goes with the sight (B-176).
    delete role.thermal;
    Object.assign(role, sensorRole(part));
  }
  if (kind === "weapon") ensureHeatSink(found.def, part);
  return next as JsonValue;
}

/** Set the version of a pack. A published design never changes, so a change to it needs the next one. */
export function setPackVersion(doc: JsonValue, version: number): JsonValue {
  const next = cloneDoc(doc);
  const manifest = asObj(next.manifest);
  if (!manifest || !Number.isFinite(version)) return doc;
  manifest.version = Math.max(1, Math.round(version));
  return next as JsonValue;
}

export function removeUnitComponent(doc: JsonValue, index: number): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found || !Array.isArray(found.def.components)) return doc;
  if (index < 0 || index >= found.def.components.length) return doc;
  found.def.components.splice(index, 1);
  return next as JsonValue;
}

export function updateUnitMobility(
  doc: JsonValue,
  patch: { maxSpeedCms?: number; accelCms2?: number; brakeCms2?: number; turnRateMdegS?: number },
): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  const mobObj = asObj(found?.def.mobility);
  if (!mobObj) return doc;
  const firstKey = Object.keys(mobObj)[0];
  if (!firstKey) return doc;
  const m = asObj(mobObj[firstKey]);
  if (!m) return doc;
  if (patch.maxSpeedCms !== undefined && Number.isFinite(patch.maxSpeedCms)) {
    m.max_speed_cms = Math.max(0, Math.round(patch.maxSpeedCms));
  }
  if (patch.accelCms2 !== undefined && Number.isFinite(patch.accelCms2)) {
    m.accel_cms2 = Math.max(1, Math.round(patch.accelCms2));
  }
  if (patch.brakeCms2 !== undefined && Number.isFinite(patch.brakeCms2)) {
    m.brake_cms2 = Math.max(1, Math.round(patch.brakeCms2));
  }
  if (patch.turnRateMdegS !== undefined && Number.isFinite(patch.turnRateMdegS)) {
    m.turn_rate_mdeg_s = Math.max(100, Math.round(patch.turnRateMdegS));
  }
  return next as JsonValue;
}

/** The most berths a hull may have (`LogisticsDef::check` in crates/tacsim/src/definitions/logistics.rs). */
export const MAX_BERTHS = 16;

/** Set a hull's berths, and the interior's berths slot, which `InteriorDef::check` wants equal. */
export function setUnitBerths(def: Record<string, unknown>, berths: number): void {
  const logistics = asObj(def.logistics);
  if (!logistics) return;
  logistics.berths = Math.min(MAX_BERTHS, Math.max(1, Math.round(berths)));
  const slot = asObj(asObj(def.interior)?.berths_slot);
  if (slot) slot.maximum_items = logistics.berths;
}

export function updateShipLogistics(
  doc: JsonValue,
  patch: {
    dryMassT?: number;
    berths?: number;
    payloadCeilingKg?: number;
    accelMg?: number;
    exhaustKms?: number;
    landingAccelMg?: number;
  },
): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found) return doc;
  const logObj = asObj(found.def.logistics);
  // Refuse creating an incomplete logistics block on ground combat units lacking logistics (B-76).
  if (!logObj) return doc;
  if (patch.dryMassT !== undefined && Number.isFinite(patch.dryMassT)) {
    logObj.dry_mass_t = Math.max(1, Math.round(patch.dryMassT));
  }
  if (patch.berths !== undefined && Number.isFinite(patch.berths)) {
    setUnitBerths(found.def, patch.berths);
  }
  if (patch.payloadCeilingKg !== undefined && Number.isFinite(patch.payloadCeilingKg)) {
    logObj.payload_ceiling_kg = Math.max(0, Math.round(patch.payloadCeilingKg));
  }

  if (
    (patch.accelMg !== undefined && Number.isFinite(patch.accelMg)) ||
    (patch.exhaustKms !== undefined && Number.isFinite(patch.exhaustKms)) ||
    (patch.landingAccelMg !== undefined && Number.isFinite(patch.landingAccelMg))
  ) {
    const existingDrive = asObj(logObj.drive);
    if (!existingDrive || asObj(asObj(existingDrive.law)?.coast)) {
      // These are a flip drive's figures: a stowage-only ground vehicle has no drive, and a drive has one law
      return next as JsonValue;
    }
    const law = (asObj(existingDrive.law) ?? {}) as Record<string, unknown>;
    const flip = (asObj(law.flip) ?? {}) as Record<string, unknown>;
    if (patch.accelMg !== undefined && Number.isFinite(patch.accelMg)) {
      flip.accel_mg = Math.max(1, Math.round(patch.accelMg));
    } else if (typeof flip.accel_mg !== "number" || flip.accel_mg < 1) {
      flip.accel_mg = 1000;
    }
    if (patch.exhaustKms !== undefined && Number.isFinite(patch.exhaustKms)) {
      flip.exhaust_kms = Math.max(100, Math.round(patch.exhaustKms));
    } else if (typeof flip.exhaust_kms !== "number" || flip.exhaust_kms < 1) {
      flip.exhaust_kms = 26833;
    }
    if (patch.landingAccelMg !== undefined && Number.isFinite(patch.landingAccelMg)) {
      flip.landing_accel_mg = Math.max(1, Math.round(patch.landingAccelMg));
    }
    law.flip = flip;
    existingDrive.law = law;
    logObj.drive = existingDrive;
  }
  return next as JsonValue;
}

export function updateShipStowageBay(
  doc: JsonValue,
  bayId: string,
  patch: { maxMassKg?: number; maxVolumeL?: number },
): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  const bay = asObj(asObj(asObj(found?.def.logistics)?.stowage)?.[bayId]);
  if (!bay) return doc;
  const limits = (asObj(bay.limits) ?? {}) as Record<string, unknown>;
  if (patch.maxMassKg !== undefined && Number.isFinite(patch.maxMassKg)) {
    limits["si.mass_kg"] = Math.max(0, Math.round(patch.maxMassKg));
  }
  if (patch.maxVolumeL !== undefined && Number.isFinite(patch.maxVolumeL)) {
    limits["si.volume_l"] = Math.max(0, Math.round(patch.maxVolumeL));
  }
  bay.limits = limits;
  return next as JsonValue;
}

export function addShipInteriorRoom(
  doc: JsonValue,
  params: { name: string; kind?: string; shortDesc?: string; connectFrom?: string },
): { doc: JsonValue; roomId: string } {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found) return { doc, roomId: "" };
  const intObj = asObj(found.def.interior);
  // Refuse scaffolding a partial interior on ground units that lack logistics/interior (B-76).
  if (!intObj || !asObj(found.def.logistics)) return { doc, roomId: "" };

  const rooms = Array.isArray(intObj.rooms)
    ? [...(intObj.rooms as Array<Record<string, unknown>>)]
    : [];
  const baseSlug =
    params.name
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, "_")
      .replace(/^_+|_+$/g, "") || "compartment";
  let roomId = baseSlug;
  let suffix = 2;
  while (rooms.some((r) => asStr(r.id) === roomId)) {
    roomId = `${baseSlug}_${suffix}`;
    suffix++;
  }

  rooms.push({
    id: roomId,
    name: params.name.trim() || "New Compartment",
    kind: params.kind || "walkable",
    short_desc: params.shortDesc?.trim() || "A compact shipboard compartment with grab-rails.",
    desc: "Welded ribs, cable runs, and bulkhead gauges frame this shipboard compartment.",
    details: {},
  });
  intObj.rooms = rooms;

  if (params.connectFrom && rooms.some((r) => asStr(r.id) === params.connectFrom)) {
    const exits = Array.isArray(intObj.exits)
      ? [...(intObj.exits as Array<Record<string, unknown>>)]
      : [];
    exits.push({
      from: params.connectFrom,
      to: roomId,
      names: [
        `${params.name.trim() || roomId} <${roomId.slice(0, 1).toUpperCase()}>;${roomId}`,
        `${params.connectFrom} <O>;o;${params.connectFrom}`,
      ],
    });
    intObj.exits = exits;
  }

  return { doc: next as JsonValue, roomId };
}

export function removeShipInteriorRoom(doc: JsonValue, roomId: string): JsonValue {
  const rawRoot = asObj(doc);
  const rawFound = rawRoot ? findPrimaryUnitEntry(rawRoot) : null;
  const rawInt = asObj(rawFound?.def.interior);
  if (!rawInt || !Array.isArray(rawInt.rooms)) return doc;
  const hasRoom = rawInt.rooms.some((r) => asStr(asObj(r)?.id) === roomId);
  const hasExit =
    Array.isArray(rawInt.exits) &&
    rawInt.exits.some((ex) => asStr(asObj(ex)?.from) === roomId || asStr(asObj(ex)?.to) === roomId);
  const rawGauges = asObj(rawInt.gauges);
  const hasGauge =
    rawGauges !== null &&
    Object.values(rawGauges).some(
      (list) => Array.isArray(list) && list.some((r) => asStr(r) === roomId),
    );
  if (!hasRoom && !hasExit && !hasGauge) return doc;

  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  const intObj = asObj(found?.def.interior);
  if (!intObj || !Array.isArray(intObj.rooms)) return doc;
  intObj.rooms = (intObj.rooms as Array<Record<string, unknown>>).filter(
    (r) => asStr(r.id) !== roomId,
  );
  if (Array.isArray(intObj.exits)) {
    intObj.exits = (intObj.exits as Array<Record<string, unknown>>).filter(
      (ex) => asStr(ex.from) !== roomId && asStr(ex.to) !== roomId,
    );
  }
  const gauges = asObj(intObj.gauges);
  if (gauges) {
    for (const [gKey, rawList] of Object.entries(gauges)) {
      if (Array.isArray(rawList)) {
        gauges[gKey] = rawList.filter((r) => asStr(r) !== roomId);
      }
    }
  }
  return next as JsonValue;
}

/** Allocate a collision-free component ID (`<prefix>_N`) inside a unit's `components[]`. */
export function nextUniqueComponentId(doc: JsonValue | null, basePrefix: string): string {
  const root = asObj(doc);
  const found = root ? findPrimaryUnitEntry(root) : null;
  const comps = Array.isArray(found?.def.components) ? found.def.components : [];
  const existing = new Set(comps.map((c) => asStr(asObj(c)?.id)));
  const clean =
    basePrefix
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9_]+/g, "_")
      .replace(/^_+|_+$/g, "") || "mount";
  let idx = 1;
  while (existing.has(`${clean}_${idx}`)) {
    idx++;
  }
  return `${clean}_${idx}`;
}

/** Scale all facet armor values across every section proportionally (e.g. `1.1` = +10%, `0.9` = -10%). */
export function scaleUnitArmor(doc: JsonValue, factor: number): JsonValue {
  if (!Number.isFinite(factor) || factor <= 0) return doc;
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found || !Array.isArray(found.def.sections)) return doc;
  let changed = false;
  for (const rawSec of found.def.sections) {
    const sec = asObj(rawSec);
    if (!sec || !Array.isArray(sec.facets)) continue;
    for (const rawFacet of sec.facets) {
      const f = asObj(rawFacet);
      if (!f) continue;
      const cur = Math.max(0, asNum(f.armor, 0));
      const scaled = Math.max(1, Math.round(cur * factor));
      if (scaled !== cur) {
        f.armor = scaled;
        changed = true;
      }
    }
  }
  return changed ? (next as JsonValue) : doc;
}

/** Balance `left`/`right` facets on every section and twin `left_*`/`right_*` sections to their rounded mean. */
export function mirrorSymmetricArmor(doc: JsonValue): JsonValue {
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found || !Array.isArray(found.def.sections)) return doc;
  const sections = found.def.sections
    .map((s) => asObj(s))
    .filter((s): s is Record<string, unknown> => s !== null);
  let changed = false;

  // 1. Balance left/right facets within each section
  for (const sec of sections) {
    if (!Array.isArray(sec.facets)) continue;
    const facets = sec.facets
      .map((f) => asObj(f))
      .filter((f): f is Record<string, unknown> => f !== null);
    const leftF = facets.find((f) => asStr(f.id) === "left");
    const rightF = facets.find((f) => asStr(f.id) === "right");
    if (leftF && rightF) {
      const la = Math.max(0, asNum(leftF.armor, 0));
      const ra = Math.max(0, asNum(rightF.armor, 0));
      const mean = Math.max(1, Math.round((la + ra) / 2));
      if (la !== mean || ra !== mean) {
        leftF.armor = mean;
        rightF.armor = mean;
        changed = true;
      }
    }
  }

  // 2. Balance twin left_<part> / right_<part> sections (internals & matching facets)
  const byId = new Map<string, Record<string, unknown>>();
  for (const sec of sections) byId.set(asStr(sec.id), sec);
  for (const sec of sections) {
    const id = asStr(sec.id);
    if (!id.startsWith("left_")) continue;
    const twin = byId.get(`right_${id.slice(5)}`);
    if (!twin) continue;
    const li = Math.max(1, asNum(sec.internals, 1));
    const ri = Math.max(1, asNum(twin.internals, 1));
    const meanInt = Math.max(1, Math.round((li + ri) / 2));
    if (li !== meanInt || ri !== meanInt) {
      sec.internals = meanInt;
      twin.internals = meanInt;
      changed = true;
    }
    if (Array.isArray(sec.facets) && Array.isArray(twin.facets)) {
      const lFacets = sec.facets
        .map((f) => asObj(f))
        .filter((f): f is Record<string, unknown> => f !== null);
      const rFacets = twin.facets
        .map((f) => asObj(f))
        .filter((f): f is Record<string, unknown> => f !== null);
      for (const lf of lFacets) {
        const fid = asStr(lf.id);
        const targetId = fid === "left" ? "right" : fid === "right" ? "left" : fid;
        const rf = rFacets.find((f) => asStr(f.id) === targetId);
        if (!rf) continue;
        const la = Math.max(0, asNum(lf.armor, 0));
        const ra = Math.max(0, asNum(rf.armor, 0));
        const mean = Math.max(1, Math.round((la + ra) / 2));
        if (la !== mean || ra !== mean) {
          lf.armor = mean;
          rf.armor = mean;
          changed = true;
        }
      }
    }
  }

  return changed ? (next as JsonValue) : doc;
}

export interface UnitLoadoutPresetComponent {
  id: string;
  sectionPreference: "turret" | "hull";
  roleKind: UnitComponentRoleKind;
  refId: string;
  coaxial?: boolean;
}

export interface UnitLoadoutPreset {
  id: string;
  label: string;
  summary: string;
  components: UnitLoadoutPresetComponent[];
}

/** Each preset carries one sight: the server reads only a unit's first sensor component. */
export const UNIT_LOADOUT_PRESETS: ReadonlyArray<UnitLoadoutPreset> = [
  {
    id: "line_brawler",
    label: "Line Brawler (105mm + Coax)",
    summary: "Balanced main cannon, coaxial MG, visual sight, line core & vehicle plant.",
    components: [
      { id: "main_gun", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.cannon_105" },
      { id: "coax_mg", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.mg_coax", coaxial: true },
      { id: "optics_vis", sectionPreference: "turret", roleKind: "sensor", refId: "tacsim.sensor.visual_mk1" },
      { id: "core_main", sectionPreference: "hull", roleKind: "core", refId: "tacsim.core.line" },
      { id: "plant_main", sectionPreference: "hull", roleKind: "power", refId: "tacsim.plant.vehicle_mk1" },
    ],
  },
  {
    id: "aa_escort",
    label: "Autocannon Escort (Twin 30mm + ECCM)",
    summary: "High-cadence twin 30mm autocannons with ECCM filter & thermal sights.",
    components: [
      { id: "ac_port", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.autocannon_30" },
      { id: "ac_stbd", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.autocannon_30" },
      { id: "optics_ir", sectionPreference: "turret", roleKind: "sensor", refId: "tacsim.sensor.thermal_mk1" },
      { id: "eccm_pod", sectionPreference: "hull", roleKind: "eccm", refId: "tacsim.sensor.eccm_mk1" },
      { id: "core_main", sectionPreference: "hull", roleKind: "core", refId: "tacsim.core.line" },
      { id: "plant_main", sectionPreference: "hull", roleKind: "power", refId: "tacsim.plant.vehicle_mk1" },
    ],
  },
  {
    id: "ew_recon",
    label: "EW Recon Scout (ECM + ECCM + 30mm)",
    summary: "Electronic warfare jammer/filter suite with light autocannon and command core.",
    components: [
      { id: "ac_main", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.autocannon_30" },
      { id: "optics_vis", sectionPreference: "turret", roleKind: "sensor", refId: "tacsim.sensor.visual_mk1" },
      { id: "ecm_jammer", sectionPreference: "hull", roleKind: "ecm", refId: "tacsim.sensor.ecm_mk1" },
      { id: "eccm_filter", sectionPreference: "hull", roleKind: "eccm", refId: "tacsim.sensor.eccm_mk1" },
      { id: "core_cmd", sectionPreference: "hull", roleKind: "core", refId: "tacsim.core.command" },
      { id: "plant_lt", sectionPreference: "hull", roleKind: "power", refId: "tacsim.plant.light_mk1" },
    ],
  },
  {
    id: "beam_skirmisher",
    label: "Pulse Laser Skirmisher (Twin Laser)",
    summary: "Ammo-free twin pulse lasers with thermal optics and walker power plant.",
    components: [
      { id: "laser_l", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.laser_mk1" },
      { id: "laser_r", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.laser_mk1" },
      { id: "optics_ir", sectionPreference: "turret", roleKind: "sensor", refId: "tacsim.sensor.thermal_mk1" },
      { id: "core_main", sectionPreference: "hull", roleKind: "core", refId: "tacsim.core.line" },
      { id: "plant_wlk", sectionPreference: "hull", roleKind: "power", refId: "tacsim.plant.walker_mk1" },
    ],
  },
  {
    id: "missile_support",
    label: "Long-Range Missile Support (LRM + Coax)",
    summary: "Stand-off 3km missile launcher backed by coax MG, thermal sight & ECCM.",
    components: [
      { id: "lrm_rack", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.missile_lr" },
      { id: "coax_mg", sectionPreference: "turret", roleKind: "weapon", refId: "tacsim.weapon.mg_coax", coaxial: true },
      { id: "optics_ir", sectionPreference: "turret", roleKind: "sensor", refId: "tacsim.sensor.thermal_mk1" },
      { id: "eccm_pod", sectionPreference: "hull", roleKind: "eccm", refId: "tacsim.sensor.eccm_mk1" },
      { id: "core_main", sectionPreference: "hull", roleKind: "core", refId: "tacsim.core.line" },
      { id: "plant_main", sectionPreference: "hull", roleKind: "power", refId: "tacsim.plant.vehicle_mk1" },
    ],
  },
];

/** Replace a unit's hardpoint rack with a canonical tactical loadout preset mapped onto its existing sections. */
export function applyUnitLoadoutPreset(doc: JsonValue, presetId: string): JsonValue {
  const preset = UNIT_LOADOUT_PRESETS.find((p) => p.id === presetId);
  if (!preset) return doc;
  const model = extractUnitShipModel(doc);
  if (!model || model.sections.length === 0 || !takesGroundLoadout(model)) return doc;

  const hullSec =
    model.sections.find((s) => s.id === "hull" || s.id === "torso" || s.id === "chassis")?.id ??
    model.sections[0]!.id;
  const turretSec =
    model.sections.find((s) => s.id === "turret" || s.id === "head" || s.id === "upper")?.id ??
    hullSec;

  const cleared = cloneDoc(doc);
  const found = findPrimaryUnitEntry(cleared);
  if (!found) return doc;
  found.def.components = [];

  let cur: JsonValue = cleared as JsonValue;
  for (const spec of preset.components) {
    cur = addUnitComponent(cur, {
      id: spec.id,
      section: spec.sectionPreference === "turret" ? turretSec : hullSec,
      roleKind: spec.roleKind,
      refId: spec.refId,
      coaxial: spec.coaxial === true,
    });
  }
  return cur;
}

export type ArmorProfilePresetId =
  | "frontal_assault"
  | "balanced_line"
  | "flank_escort"
  | "all_round_brawler";

export interface ArmorProfilePreset {
  id: ArmorProfilePresetId;
  shortLabel: string;
  summary: string;
  weights: Readonly<Record<string, number>>;
}

export const ARMOR_DISTRIBUTION_PROFILES: readonly ArmorProfilePreset[] = [
  {
    id: "frontal_assault",
    shortLabel: "Frontal Assault",
    summary: "Concentrates ~45% of each section's armor on the front arc for spearhead duels.",
    weights: { front: 45, left: 17, right: 17, rear: 11, top: 10, bottom: 10 },
  },
  {
    id: "balanced_line",
    shortLabel: "Balanced Line",
    summary: "Standard line-tank weighting (32% front, 20% flanks, 16% rear, 12% roof).",
    weights: { front: 32, left: 20, right: 20, rear: 16, top: 12, bottom: 12 },
  },
  {
    id: "flank_escort",
    shortLabel: "Flank Escort",
    summary: "Reinforces left/right flank arcs equally with the glacis for convoy screening.",
    weights: { front: 24, left: 26, right: 26, rear: 14, top: 10, bottom: 10 },
  },
  {
    id: "all_round_brawler",
    shortLabel: "All-Round Brawler",
    summary: "Equal 360-degree armor protection across front, flanks, and rear for urban brawls.",
    weights: { front: 25, left: 25, right: 25, rear: 25, top: 15, bottom: 15 },
  },
];

/**
 * Redistribute each section's armor budget across its existing facets according to
 * a tactical armor profile using exact integer Largest-Remainder allocation so total
 * section & hull armor is 100% conserved.
 */
export function applyArmorDistributionProfile(
  doc: JsonValue,
  profileId: ArmorProfilePresetId | string,
): JsonValue {
  const preset = ARMOR_DISTRIBUTION_PROFILES.find((p) => p.id === profileId);
  if (!preset) return doc;
  const next = cloneDoc(doc);
  const found = findPrimaryUnitEntry(next);
  if (!found || !Array.isArray(found.def.sections)) return doc;

  let changed = false;
  for (const rawSec of found.def.sections) {
    const sec = asObj(rawSec);
    if (!sec || !Array.isArray(sec.facets) || sec.facets.length === 0) continue;
    const facets = sec.facets
      .map((f) => asObj(f))
      .filter((f): f is Record<string, unknown> => f !== null);
    if (facets.length === 0) continue;

    let total = 0;
    const weights: number[] = [];
    let weightSum = 0;
    for (const f of facets) {
      total += Math.max(0, Math.round(asNum(f.armor, 0)));
      const fid = asStr(f.id).toLowerCase();
      const w = preset.weights[fid] ?? 15;
      weights.push(w);
      weightSum += w;
    }
    // The loader refuses a facet below 1, so a budget too small for that is left as it is.
    if (total < facets.length || weightSum <= 0) continue;

    const alloc = new Array<number>(facets.length).fill(0);
    const rems: Array<{ idx: number; rem: number }> = [];
    let assigned = 0;
    for (let i = 0; i < facets.length; i++) {
      const prod = total * weights[i]!;
      const base = Math.floor(prod / weightSum);
      alloc[i] = base;
      assigned += base;
      rems.push({ idx: i, rem: prod % weightSum });
    }
    rems.sort((a, b) => (b.rem !== a.rem ? b.rem - a.rem : a.idx - b.idx));
    let leftover = total - assigned;
    for (let k = 0; k < leftover && k < rems.length; k++) {
      alloc[rems[k]!.idx] = alloc[rems[k]!.idx]! + 1;
    }

    // Preserve exact left/right armor symmetry when both flanks share equal profile weight
    const leftIdx = facets.findIndex((f) => asStr(f.id).toLowerCase() === "left");
    const rightIdx = facets.findIndex((f) => asStr(f.id).toLowerCase() === "right");
    if (
      leftIdx >= 0 &&
      rightIdx >= 0 &&
      weights[leftIdx] === weights[rightIdx] &&
      alloc[leftIdx] === alloc[rightIdx]! + 1
    ) {
      const sinkIdx =
        facets.findIndex((f) => asStr(f.id).toLowerCase() === "front") >= 0
          ? facets.findIndex((f) => asStr(f.id).toLowerCase() === "front")
          : facets.findIndex((_, idx) => idx !== leftIdx && idx !== rightIdx);
      if (sinkIdx >= 0) {
        alloc[leftIdx] = alloc[leftIdx]! - 1;
        alloc[sinkIdx] = alloc[sinkIdx]! + 1;
      }
    }

    // Give each empty facet 1 from the thickest one.
    for (let i = 0; i < alloc.length; i++) {
      if (alloc[i]! >= 1) continue;
      alloc[alloc.indexOf(Math.max(...alloc))]! -= 1;
      alloc[i] = 1;
    }

    for (let i = 0; i < facets.length; i++) {
      const cur = Math.max(0, Math.round(asNum(facets[i]!.armor, 0)));
      if (cur !== alloc[i]) {
        facets[i]!.armor = alloc[i]!;
        changed = true;
      }
    }
  }
  return changed ? (next as JsonValue) : doc;
}
