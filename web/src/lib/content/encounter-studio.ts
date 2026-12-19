// Visual Combat Scenarios (`proving/scenarios.json`), Frontier Raiders
// (`field/raiders.json`), and Space Picket Cast (`space/picket_cast.json`)
// Studio model, geometry/intercept calculators, validators, and patchers (PR 24).
import type { JsonValue } from "../proto";

export const RAMP_REACH_CELLS = 4;

export interface RaiderUnitDraft {
  unit: string;
  name: string;
  headingMdeg: number;
  crew: string;
  resolvePermille: number | null;
}

export interface RaiderPartySummary {
  index: number;
  id: string;
  label: string;
  leader: string;
  organization: string;
  site: string;
  resolvePermille: number;
  carrierUnit: string;
  carrierName: string;
  carrierCell: [number, number];
  rampCell: [number, number];
  carrierHeadingMdeg: number;
  rampChebyshevDist: number;
  rampValid: boolean;
  units: RaiderUnitDraft[];
  director: {
    presenceFlights: number;
    oreKg: number;
    cooldownIcS: number;
    threat: number;
  };
  warnings: string[];
}

export interface RaidersReport {
  schema: number;
  parties: RaiderPartySummary[];
  warnings: string[];
}

export interface ProvingScenarioSummary {
  index: number;
  name: string;
  mode: "skirmish" | "hold";
  red: Array<[number, number]>;
  blue: Array<[number, number]>;
  engagementDistanceM: number;
  symmetryDelta: number;
}

export interface ProvingScenariosReport {
  ground: string;
  chassis: { I: string; II: string; III: string };
  scenarios: ProvingScenarioSummary[];
  warnings: string[];
}

export interface PicketActorSummary {
  key: "corvette" | "raider" | "interdictor";
  commander: string;
  organization: string;
  hullName: string;
  unit: string;
  overlay: string;
  doctrine: string;
  doctrineSha256: string;
  digestValid: boolean;
  posM: [number, number, number];
  velMmps: [number, number, number];
  speedMs: number;
}

export interface PicketInterceptMetrics {
  initialRangeKm: number;
  closingSpeedMs: number;
  timeToClosestApproachS: number;
  closestApproachKm: number;
}

export interface PicketCastReport {
  actors: PicketActorSummary[];
  droneDoctrine: string;
  droneSha256: string;
  droneDigestValid: boolean;
  intercept: PicketInterceptMetrics | null;
  warnings: string[];
}

const HEX64_RE = /^[0-9a-f]{64}$/;

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function readPair(v: unknown, fb: [number, number] = [0, 0]): [number, number] {
  if (!Array.isArray(v) || v.length < 2) return fb;
  return [
    typeof v[0] === "number" ? Math.round(v[0]) : fb[0],
    typeof v[1] === "number" ? Math.round(v[1]) : fb[1],
  ];
}

function readTriple(v: unknown): [number, number, number] {
  if (!Array.isArray(v) || v.length < 3) return [0, 0, 0];
  return [
    typeof v[0] === "number" ? Math.round(v[0]) : 0,
    typeof v[1] === "number" ? Math.round(v[1]) : 0,
    typeof v[2] === "number" ? Math.round(v[2]) : 0,
  ];
}

/** Parse and audit `field/raiders.json` (schema 5, ramp Chebyshev distance <= 4 cells). */
export function analyzeRaidersDoc(doc: JsonValue | null): RaidersReport {
  if (!isRecord(doc)) {
    return { schema: 0, parties: [], warnings: ["Document is not a JSON object."] };
  }
  const schema = Number(doc.schema ?? 0);
  const rawList = Array.isArray(doc.raiders) ? doc.raiders : [];
  const warnings: string[] = [];
  if (schema !== 5) warnings.push(`Expected schema 5, found ${schema}.`);

  const parties: RaiderPartySummary[] = rawList.map((raw, index) => {
    const r = isRecord(raw) ? raw : {};
    const carrier = isRecord(r.carrier) ? r.carrier : {};
    const dir = isRecord(r.director) ? r.director : {};
    const cCell = readPair(carrier.cell, [20, 0]);
    const rCell = readPair(carrier.ramp, [22, 0]);
    const rampDist = Math.max(Math.abs(rCell[0] - cCell[0]), Math.abs(rCell[1] - cCell[1]));
    const rampValid = rampDist >= 1 && rampDist <= RAMP_REACH_CELLS;

    const rawUnits = Array.isArray(r.units) ? r.units : [];
    const units: RaiderUnitDraft[] = rawUnits.map((u) => {
      const uo = isRecord(u) ? u : {};
      return {
        unit: String(uo.unit ?? "tacsim.unit.line_tank"),
        name: String(uo.name ?? "Raider Hull"),
        headingMdeg: Number(uo.heading_mdeg ?? 0),
        crew: typeof uo.crew === "string" ? uo.crew : "",
        resolvePermille: typeof uo.resolve_permille === "number" ? uo.resolve_permille : null,
      };
    });

    const pWarns: string[] = [];
    if (!rampValid) {
      pWarns.push(
        `Ramp Chebyshev distance (${rampDist} cells) must be between 1 and ${RAMP_REACH_CELLS} cells from carrier.`,
      );
    }
    if (units.length === 0 || units.length > 22) {
      pWarns.push(`Raider party must field 1 to 22 hulls (found ${units.length}).`);
    }
    const resolve = Number(r.resolve_permille ?? 500);
    if (resolve < 0 || resolve > 1000) {
      pWarns.push(`Resolve permille (${resolve}) must lie within 0..=1000.`);
    }

    return {
      index,
      id: String(r.id ?? `raider_${index}`),
      label: String(r.label ?? ""),
      leader: String(r.leader ?? ""),
      organization: String(r.organization ?? ""),
      site: String(r.site ?? ""),
      resolvePermille: resolve,
      carrierUnit: String(carrier.unit ?? "tacsim.unit.dray"),
      carrierName: String(carrier.name ?? "Raider Barge"),
      carrierCell: cCell,
      rampCell: rCell,
      carrierHeadingMdeg: Number(carrier.heading_mdeg ?? 0),
      rampChebyshevDist: rampDist,
      rampValid,
      units,
      director: {
        presenceFlights: Number(dir.presence_flights ?? 3),
        oreKg: Number(dir.ore_kg ?? 1000),
        cooldownIcS: Number(dir.cooldown_ic_s ?? 43200),
        threat: Number(dir.threat ?? 2),
      },
      warnings: pWarns,
    };
  });

  return { schema, parties, warnings };
}

/** Update fields on a raider party inside `field/raiders.json`. */
export function updateRaiderParty(
  doc: JsonValue,
  partyIndex: number,
  patch: {
    label?: string;
    leader?: string;
    organization?: string;
    site?: string;
    resolve_permille?: number;
    carrierCell?: [number, number];
    rampCell?: [number, number];
    director?: Partial<{
      presence_flights: number;
      ore_kg: number;
      cooldown_ic_s: number;
      threat: number;
    }>;
  },
): JsonValue {
  if (!isRecord(doc) || !Array.isArray(doc.raiders)) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = clone.raiders as Array<Record<string, unknown>>;
  const party = list[partyIndex];
  if (!party) return doc;

  if (patch.label !== undefined) party.label = patch.label;
  if (patch.leader !== undefined) party.leader = patch.leader;
  if (patch.organization !== undefined) party.organization = patch.organization;
  if (patch.site !== undefined) party.site = patch.site;
  if (patch.resolve_permille !== undefined) {
    party.resolve_permille = Math.max(0, Math.min(1000, Math.round(patch.resolve_permille)));
  }
  if (patch.carrierCell || patch.rampCell) {
    const carrier = isRecord(party.carrier) ? { ...party.carrier } : {};
    if (patch.carrierCell) carrier.cell = [patch.carrierCell[0], patch.carrierCell[1]];
    if (patch.rampCell) carrier.ramp = [patch.rampCell[0], patch.rampCell[1]];
    party.carrier = carrier;
  }
  if (patch.director) {
    const dir = isRecord(party.director) ? { ...party.director } : {};
    Object.assign(dir, patch.director);
    party.director = dir;
  }
  return clone as JsonValue;
}

/** Add or remove a hull unit on a frontier raider party. */
export function mutateRaiderUnits(
  doc: JsonValue,
  partyIndex: number,
  action:
    | { type: "add"; unit: string; name: string }
    | { type: "remove"; unitIndex: number },
): JsonValue {
  if (!isRecord(doc) || !Array.isArray(doc.raiders)) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const party = (clone.raiders as Array<Record<string, unknown>>)[partyIndex];
  if (!party) return doc;
  const units = Array.isArray(party.units) ? [...(party.units as Array<Record<string, unknown>>)] : [];
  if (action.type === "add") {
    const heading = isRecord(party.carrier) ? Number(party.carrier.heading_mdeg ?? 0) : 0;
    units.push({ unit: action.unit, name: action.name, heading_mdeg: heading });
  } else if (action.type === "remove" && units.length > 1) {
    units.splice(action.unitIndex, 1);
  }
  party.units = units;
  return clone as JsonValue;
}

/** Analyze `proving/scenarios.json` spawn balance and engagement distance (10 m / cell). */
export function analyzeProvingScenarios(doc: JsonValue | null): ProvingScenariosReport {
  if (!isRecord(doc)) {
    return {
      ground: "",
      chassis: { I: "", II: "", III: "" },
      scenarios: [],
      warnings: ["Document is not a JSON object."],
    };
  }
  const ground = String(doc.ground ?? "");
  const chObj = isRecord(doc.chassis) ? doc.chassis : {};
  const chassis = {
    I: String(chObj.I ?? "tacsim.unit.line_tank"),
    II: String(chObj.II ?? "tacsim.unit.line_tank"),
    III: String(chObj.III ?? "tacsim.unit.heavy_mk1"),
  };
  const rawSc = Array.isArray(doc.scenarios) ? doc.scenarios : [];
  const warnings: string[] = [];

  const scenarios: ProvingScenarioSummary[] = rawSc.map((raw, index) => {
    const s = isRecord(raw) ? raw : {};
    const red = Array.isArray(s.red) ? s.red.map((p) => readPair(p)) : [];
    const blue = Array.isArray(s.blue) ? s.blue.map((p) => readPair(p)) : [];
    let engagementDistanceM = 0;
    if (red.length > 0 && blue.length > 0) {
      const rx = red.reduce((acc, p) => acc + p[0], 0) / red.length;
      const ry = red.reduce((acc, p) => acc + p[1], 0) / red.length;
      const bx = blue.reduce((acc, p) => acc + p[0], 0) / blue.length;
      const by = blue.reduce((acc, p) => acc + p[1], 0) / blue.length;
      engagementDistanceM = Math.round(Math.hypot(bx - rx, by - ry) * 10);
    }
    const symmetryDelta = Math.abs(red.length - blue.length);
    if (symmetryDelta > 0) {
      warnings.push(`Scenario "${String(s.name ?? index)}" has asymmetric spawn count (Red ${red.length} vs Blue ${blue.length}).`);
    }
    return {
      index,
      name: String(s.name ?? `scenario_${index}`),
      mode: s.mode === "hold" ? "hold" : "skirmish",
      red,
      blue,
      engagementDistanceM,
      symmetryDelta,
    };
  });

  return { ground, chassis, scenarios, warnings };
}

/** Add or remove a Red/Blue spawn cell on a proving ground scenario. */
export function mutateScenarioSpawn(
  doc: JsonValue,
  scenarioIndex: number,
  side: "red" | "blue",
  action: { type: "add"; cell: [number, number] } | { type: "remove"; cellIndex: number },
): JsonValue {
  if (!isRecord(doc) || !Array.isArray(doc.scenarios)) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const sc = (clone.scenarios as Array<Record<string, unknown>>)[scenarioIndex];
  if (!sc) return doc;
  const cells = Array.isArray(sc[side]) ? [...(sc[side] as unknown[])] : [];
  if (action.type === "add") {
    cells.push([Math.round(action.cell[0]), Math.round(action.cell[1])]);
  } else if (action.type === "remove") {
    cells.splice(action.cellIndex, 1);
  }
  sc[side] = cells;
  return clone as JsonValue;
}

/** Analyze `space/picket_cast.json`, validating 64-hex doctrine digests and computing orbital closest approach. */
export function analyzePicketCast(doc: JsonValue | null): PicketCastReport {
  if (!isRecord(doc)) {
    return {
      actors: [],
      droneDoctrine: "",
      droneSha256: "",
      droneDigestValid: false,
      intercept: null,
      warnings: ["Document is not a JSON object."],
    };
  }
  const warnings: string[] = [];
  const actors: PicketActorSummary[] = [];
  for (const key of ["corvette", "raider", "interdictor"] as const) {
    const raw = isRecord(doc[key]) ? (doc[key] as Record<string, unknown>) : null;
    if (!raw) continue;
    const posM = readTriple(raw.pos_m);
    const velMmps = readTriple(raw.vel_mmps);
    const sha = String(raw.doctrine_sha256 ?? "");
    const digestValid = HEX64_RE.test(sha);
    if (!digestValid) {
      warnings.push(`${key}: doctrine_sha256 is not 64 lowercase hex characters.`);
    }
    const speedMs = Math.round(
      Math.hypot(velMmps[0] / 1000, velMmps[1] / 1000, velMmps[2] / 1000) * 10,
    ) / 10;
    actors.push({
      key,
      commander: String(raw.commander ?? ""),
      organization: typeof raw.organization === "string" ? raw.organization : "",
      hullName: String(raw.hull_name ?? ""),
      unit: String(raw.unit ?? ""),
      overlay: String(raw.overlay ?? ""),
      doctrine: String(raw.doctrine ?? ""),
      doctrineSha256: sha,
      digestValid,
      posM,
      velMmps,
      speedMs,
    });
  }

  const drone = isRecord(doc.drone) ? doc.drone : {};
  const droneDoctrine = String(drone.doctrine ?? "");
  const droneSha256 = String(drone.doctrine_sha256 ?? "");
  const droneDigestValid = HEX64_RE.test(droneSha256);
  if (!droneDigestValid) {
    warnings.push("drone: doctrine_sha256 is not 64 lowercase hex characters.");
  }

  let intercept: PicketInterceptMetrics | null = null;
  const corvette = actors.find((a) => a.key === "corvette");
  const raider = actors.find((a) => a.key === "raider");
  if (corvette && raider) {
    const dx = raider.posM[0] - corvette.posM[0];
    const dy = raider.posM[1] - corvette.posM[1];
    const dz = raider.posM[2] - corvette.posM[2];
    const vx = (raider.velMmps[0] - corvette.velMmps[0]) / 1000;
    const vy = (raider.velMmps[1] - corvette.velMmps[1]) / 1000;
    const vz = (raider.velMmps[2] - corvette.velMmps[2]) / 1000;
    const initDist = Math.hypot(dx, dy, dz);
    const vSq = vx * vx + vy * vy + vz * vz;
    const dot = dx * vx + dy * vy + dz * vz;
    const tca = vSq > 1e-6 ? Math.max(0, -dot / vSq) : 0;
    const cx = dx + vx * tca;
    const cy = dy + vy * tca;
    const cz = dz + vz * tca;
    const closestM = Math.hypot(cx, cy, cz);
    const closingSpeedMs = initDist > 1e-6 ? -(dot / initDist) : 0;
    intercept = {
      initialRangeKm: Math.round((initDist / 1000) * 10) / 10,
      closingSpeedMs: Math.round(closingSpeedMs * 10) / 10,
      timeToClosestApproachS: Math.round(tca),
      closestApproachKm: Math.round((closestM / 1000) * 100) / 100,
    };
  }

  return {
    actors,
    droneDoctrine,
    droneSha256,
    droneDigestValid,
    intercept,
    warnings,
  };
}

/** Update fields on a space picket actor inside `space/picket_cast.json`. */
export function updatePicketActor(
  doc: JsonValue,
  actorKey: "corvette" | "raider" | "interdictor",
  patch: Partial<{
    commander: string;
    organization: string | null;
    hull_name: string;
    unit: string;
    doctrine: string;
    doctrine_sha256: string;
    pos_m: [number, number, number];
    vel_mmps: [number, number, number];
  }>,
): JsonValue {
  if (!isRecord(doc) || !isRecord(doc[actorKey])) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const actor = clone[actorKey] as Record<string, unknown>;
  Object.assign(actor, patch);
  return clone as JsonValue;
}
