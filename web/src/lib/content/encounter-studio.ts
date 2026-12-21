// Visual Combat Scenarios (`proving/scenarios.json`), Frontier Raiders
// (`field/raiders.json`), and Space Picket Cast (`space/picket_cast.json`)
// Studio model, geometry/intercept calculators, validators, and patchers (PR 24).
import type { JsonValue } from "../proto";
import { sha256HexUtf8 } from "./mind-envelope-studio";
import type { CatalogData } from "./store";

export const RAMP_REACH_CELLS = 4;
// Matches `crates/tacsim/src/minds/bulk/scenarios.rs:273-280`: non-empty red/blue deployments must have 6 cells.
export const PROVING_DEPLOYMENT_CELLS = 6;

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
  interdictorIntercept: PicketInterceptMetrics | null;
  warnings: string[];
}

const HEX64_RE = /^[0-9a-f]{64}$/;
const HEX64_ANYCASE_RE = /^[0-9a-fA-F]{64}$/;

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

function nextUniqueEncounterKey(existing: Iterable<string>, base: string): string {
  const seen = new Set(existing);
  const clean = base.trim() || "item";
  const first = `${clean}_copy`;
  if (!seen.has(first)) return first;
  let n = 2;
  while (seen.has(`${first}_${n}`)) n += 1;
  return `${first}_${n}`;
}

/** Duplicate a frontier raider party with a collision-free ID. */
export function duplicateRaiderParty(
  doc: JsonValue,
  partyIndex: number,
): { doc: JsonValue; partyIndex: number; partyId: string } {
  if (!isRecord(doc) || !Array.isArray(doc.raiders)) {
    return { doc, partyIndex: -1, partyId: "" };
  }
  const rawList = doc.raiders as Array<Record<string, unknown>>;
  if (partyIndex < 0 || partyIndex >= rawList.length) {
    return { doc, partyIndex: -1, partyId: "" };
  }
  const existingIds = rawList.map((r, i) => String(isRecord(r) ? (r.id ?? `raider_${i}`) : `raider_${i}`));
  const src = isRecord(rawList[partyIndex]) ? rawList[partyIndex] : {};
  const newId = nextUniqueEncounterKey(existingIds, String(src.id ?? `raider_${partyIndex}`));
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = clone.raiders as Array<Record<string, unknown>>;
  const copy = JSON.parse(JSON.stringify(list[partyIndex])) as Record<string, unknown>;
  copy.id = newId;
  if (typeof copy.label === "string" && copy.label.trim().length > 0) {
    copy.label = `${copy.label.trim()} (Copy)`;
  }
  list.splice(partyIndex + 1, 0, copy);
  return { doc: clone as JsonValue, partyIndex: partyIndex + 1, partyId: newId };
}

/** Remove a frontier raider party (preserves at least 1 party). */
export function removeRaiderParty(
  doc: JsonValue,
  partyIndex: number,
): { doc: JsonValue; removed: boolean; nextIndex: number } {
  if (!isRecord(doc) || !Array.isArray(doc.raiders)) {
    return { doc, removed: false, nextIndex: 0 };
  }
  const rawList = doc.raiders;
  if (rawList.length <= 1 || partyIndex < 0 || partyIndex >= rawList.length) {
    return { doc, removed: false, nextIndex: Math.max(0, Math.min(partyIndex, rawList.length - 1)) };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = clone.raiders as unknown[];
  list.splice(partyIndex, 1);
  return {
    doc: clone as JsonValue,
    removed: true,
    nextIndex: Math.min(partyIndex, list.length - 1),
  };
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
    if (
      (red.length > 0 && red.length !== PROVING_DEPLOYMENT_CELLS) ||
      (blue.length > 0 && blue.length !== PROVING_DEPLOYMENT_CELLS)
    ) {
      warnings.push(
        `Scenario "${String(s.name ?? index)}" non-empty deployments must have exactly ${PROVING_DEPLOYMENT_CELLS} cells per side (found Red ${red.length}, Blue ${blue.length}).`,
      );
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
    if (cells.length >= PROVING_DEPLOYMENT_CELLS) return doc;
    cells.push([
      Math.max(0, Math.min(255, Math.round(action.cell[0]))),
      Math.max(0, Math.min(255, Math.round(action.cell[1]))),
    ]);
  } else if (action.type === "remove") {
    if (action.cellIndex < 0 || action.cellIndex >= cells.length) {
      return doc;
    }
    cells.splice(action.cellIndex, 1);
  }
  sc[side] = cells;
  return clone as JsonValue;
}

/** Update coordinates of a specific Red/Blue spawn cell in `proving/scenarios.json`. */
export function updateScenarioSpawnCell(
  doc: JsonValue,
  scenarioIndex: number,
  side: "red" | "blue",
  cellIndex: number,
  cell: [number, number],
): JsonValue {
  if (!isRecord(doc) || !Array.isArray(doc.scenarios)) return doc;
  const rawSc = doc.scenarios[scenarioIndex];
  if (!isRecord(rawSc) || !Array.isArray(rawSc[side])) return doc;
  if (cellIndex < 0 || cellIndex >= (rawSc[side] as unknown[]).length) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const sc = (clone.scenarios as Array<Record<string, unknown>>)[scenarioIndex]!;
  const cells = [...(sc[side] as unknown[])];
  cells[cellIndex] = [
    Math.max(0, Math.min(255, Math.round(cell[0]))),
    Math.max(0, Math.min(255, Math.round(cell[1]))),
  ];
  sc[side] = cells;
  return clone as JsonValue;
}

/** Update top-level metadata (`name`, `mode`) on a proving ground scenario. */
export function updateProvingScenarioMeta(
  doc: JsonValue,
  scenarioIndex: number,
  patch: { name?: string; mode?: "skirmish" | "hold" },
): JsonValue {
  if (!isRecord(doc) || !Array.isArray(doc.scenarios)) return doc;
  if (scenarioIndex < 0 || scenarioIndex >= doc.scenarios.length) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const sc = (clone.scenarios as Array<Record<string, unknown>>)[scenarioIndex];
  if (!isRecord(sc)) return doc;
  if (patch.name !== undefined) sc.name = patch.name;
  if (patch.mode === "skirmish" || patch.mode === "hold") sc.mode = patch.mode;
  return clone as JsonValue;
}

/** Duplicate a proving ground scenario with a collision-free name. */
export function duplicateProvingScenario(
  doc: JsonValue,
  scenarioIndex: number,
): { doc: JsonValue; scenarioIndex: number; scenarioName: string } {
  if (!isRecord(doc) || !Array.isArray(doc.scenarios)) {
    return { doc, scenarioIndex: -1, scenarioName: "" };
  }
  const rawList = doc.scenarios as Array<Record<string, unknown>>;
  if (scenarioIndex < 0 || scenarioIndex >= rawList.length) {
    return { doc, scenarioIndex: -1, scenarioName: "" };
  }
  const existingNames = rawList.map((s, i) => String(isRecord(s) ? (s.name ?? `scenario_${i}`) : `scenario_${i}`));
  const src = isRecord(rawList[scenarioIndex]) ? rawList[scenarioIndex] : {};
  const newName = nextUniqueEncounterKey(existingNames, String(src.name ?? `scenario_${scenarioIndex}`));
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = clone.scenarios as Array<Record<string, unknown>>;
  const copy = JSON.parse(JSON.stringify(list[scenarioIndex])) as Record<string, unknown>;
  copy.name = newName;
  list.splice(scenarioIndex + 1, 0, copy);
  return { doc: clone as JsonValue, scenarioIndex: scenarioIndex + 1, scenarioName: newName };
}

/** Remove a proving ground scenario (preserves at least 1 scenario). */
export function removeProvingScenario(
  doc: JsonValue,
  scenarioIndex: number,
): { doc: JsonValue; removed: boolean; nextIndex: number } {
  if (!isRecord(doc) || !Array.isArray(doc.scenarios)) {
    return { doc, removed: false, nextIndex: 0 };
  }
  const rawList = doc.scenarios;
  if (rawList.length <= 1 || scenarioIndex < 0 || scenarioIndex >= rawList.length) {
    return { doc, removed: false, nextIndex: Math.max(0, Math.min(scenarioIndex, rawList.length - 1)) };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = clone.scenarios as unknown[];
  list.splice(scenarioIndex, 1);
  return {
    doc: clone as JsonValue,
    removed: true,
    nextIndex: Math.min(scenarioIndex, list.length - 1),
  };
}

function computePairIntercept(
  a: PicketActorSummary,
  b: PicketActorSummary,
): PicketInterceptMetrics {
  const dx = b.posM[0] - a.posM[0];
  const dy = b.posM[1] - a.posM[1];
  const dz = b.posM[2] - a.posM[2];
  const vx = (b.velMmps[0] - a.velMmps[0]) / 1000;
  const vy = (b.velMmps[1] - a.velMmps[1]) / 1000;
  const vz = (b.velMmps[2] - a.velMmps[2]) / 1000;
  const initDist = Math.hypot(dx, dy, dz);
  const vSq = vx * vx + vy * vy + vz * vz;
  const dot = dx * vx + dy * vy + dz * vz;
  const tca = vSq > 1e-6 ? Math.max(0, -dot / vSq) : 0;
  const cx = dx + vx * tca;
  const cy = dy + vy * tca;
  const cz = dz + vz * tca;
  const closestM = Math.hypot(cx, cy, cz);
  const closingSpeedMs = initDist > 1e-6 ? -(dot / initDist) : 0;
  return {
    initialRangeKm: Math.round((initDist / 1000) * 10) / 10,
    closingSpeedMs: Math.round(closingSpeedMs * 10) / 10,
    timeToClosestApproachS: Math.round(tca),
    closestApproachKm: Math.round((closestM / 1000) * 100) / 100,
  };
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
      interdictorIntercept: null,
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

  const corvette = actors.find((a) => a.key === "corvette");
  const raider = actors.find((a) => a.key === "raider");
  const interdictor = actors.find((a) => a.key === "interdictor");
  const intercept = corvette && raider ? computePairIntercept(corvette, raider) : null;
  const interdictorIntercept =
    corvette && interdictor ? computePairIntercept(corvette, interdictor) : null;

  return {
    actors,
    droneDoctrine,
    droneSha256,
    droneDigestValid,
    intercept,
    interdictorIntercept,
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

export type EncounterAuditFindingCode =
  | "INVALID_RAIDER_SCHEMA"
  | "DUPLICATE_RAIDER_ID"
  | "UNKNOWN_RAIDER_SITE"
  | "UNKNOWN_CARRIER_UNIT"
  | "UNKNOWN_RAIDER_UNIT"
  | "RAMP_OUT_OF_REACH"
  | "INVALID_RESOLVE"
  | "THREAT_EXCEEDS_HULLS"
  | "INVALID_COOLDOWN"
  | "INVALID_DIRECTOR_THRESHOLD"
  | "INVALID_UNIT_COUNT"
  | "INVALID_SCENARIOS_FORMAT"
  | "MISSING_GROUND_ARENA"
  | "MISSING_CHASSIS_TIER"
  | "NO_SCENARIOS"
  | "EMPTY_SCENARIO_NAME"
  | "DUPLICATE_SCENARIO_NAME"
  | "INVALID_SCENARIO_MODE"
  | "UNKNOWN_CHASSIS_UNIT"
  | "ASYMMETRIC_SPAWN_COUNT"
  | "INVALID_DEPLOYMENT_SIZE"
  | "DUPLICATE_SPAWN_CELL"
  | "OUT_OF_BOUNDS_SPAWN"
  | "UNKNOWN_PICKET_UNIT"
  | "INVALID_DOCTRINE_SHA256"
  | "STALE_DOCTRINE_SHA256"
  | "DIVERGING_INTERCEPT_VECTOR"
  | "WIDE_MISS_CPA";

export interface EncounterAuditFinding {
  severity: "error" | "warning";
  code: EncounterAuditFindingCode;
  subject: string;
  message: string;
}

export interface EncounterAuditReport {
  errorCount: number;
  warningCount: number;
  encounterScore: number;
  findings: EncounterAuditFinding[];
}

function finalizeEncounterAudit(findings: EncounterAuditFinding[]): EncounterAuditReport {
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const encounterScore = Math.max(0, 100 - errorCount * 18 - warningCount * 8);
  return { errorCount, warningCount, encounterScore, findings };
}

/** Cross-pack audit of `field/raiders.json` against live catalog ports & units. */
export function auditRaidersEncounter(
  doc: JsonValue | null,
  catalog: CatalogData | null = null,
): EncounterAuditReport {
  const report = analyzeRaidersDoc(doc);
  const findings: EncounterAuditFinding[] = [];
  const knownPorts = new Set((catalog?.ports ?? []).map((p) => p.id));
  const knownUnits = new Set((catalog?.units ?? []).map((u) => u.unit_id));

  if (report.schema !== 5) {
    findings.push({
      severity: "error",
      code: "INVALID_RAIDER_SCHEMA",
      subject: "schema",
      message: `Raiders table schema must be 5 (found ${report.schema}).`,
    });
  }

  const seenIds = new Set<string>();
  for (const p of report.parties) {
    if (seenIds.has(p.id)) {
      findings.push({
        severity: "error",
        code: "DUPLICATE_RAIDER_ID",
        subject: p.id,
        message: `Duplicate raider party id "${p.id}".`,
      });
    } else {
      seenIds.add(p.id);
    }
    if (knownPorts.size > 0 && p.site && !knownPorts.has(p.site)) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_RAIDER_SITE",
        subject: p.id,
        message: `Raider "${p.label}" targets unknown port site "${p.site}".`,
      });
    }
    if (knownUnits.size > 0 && p.carrierUnit && !knownUnits.has(p.carrierUnit)) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_CARRIER_UNIT",
        subject: p.id,
        message: `Raider "${p.label}" carrier uses unknown unit "${p.carrierUnit}".`,
      });
    }
    if (knownUnits.size > 0) {
      for (const u of p.units) {
        if (!knownUnits.has(u.unit)) {
          findings.push({
            severity: "error",
            code: "UNKNOWN_RAIDER_UNIT",
            subject: p.id,
            message: `Raider hull "${u.name}" uses unknown unit "${u.unit}".`,
          });
        }
      }
    }
    if (!p.rampValid) {
      findings.push({
        severity: "error",
        code: "RAMP_OUT_OF_REACH",
        subject: p.id,
        message: `Raider "${p.label}" ramp is ${p.rampChebyshevDist} cells from carrier (must be 1..=${RAMP_REACH_CELLS}).`,
      });
    }
    if (p.resolvePermille < 0 || p.resolvePermille > 1000) {
      findings.push({
        severity: "error",
        code: "INVALID_RESOLVE",
        subject: p.id,
        message: `Raider "${p.label}" resolve_permille (${p.resolvePermille}) outside 0..=1000.`,
      });
    }
    for (const u of p.units) {
      if (
        u.resolvePermille !== null &&
        (u.resolvePermille < 0 || u.resolvePermille > 1000)
      ) {
        findings.push({
          severity: "error",
          code: "INVALID_RESOLVE",
          subject: p.id,
          message: `Raider hull "${u.name}" resolve_permille (${u.resolvePermille}) outside 0..=1000.`,
        });
      }
    }
    if (p.units.length === 0 || p.units.length > 22) {
      findings.push({
        severity: "error",
        code: "INVALID_UNIT_COUNT",
        subject: p.id,
        message: `Raider "${p.label}" fields ${p.units.length} hulls (must be 1..=22).`,
      });
    }
    if (p.director.threat > Math.max(1, p.units.length) || p.director.threat <= 0) {
      findings.push({
        severity: "warning",
        code: "THREAT_EXCEEDS_HULLS",
        subject: p.id,
        message: `Raider "${p.label}" director threat (${p.director.threat}) must lie within 1..=${Math.max(1, p.units.length)}.`,
      });
    }
    if (p.director.cooldownIcS <= 0) {
      findings.push({
        severity: "warning",
        code: "INVALID_COOLDOWN",
        subject: p.id,
        message: `Raider "${p.label}" director cooldown_ic_s (${p.director.cooldownIcS}) must be positive.`,
      });
    }
    if (p.director.presenceFlights <= 0 || p.director.oreKg < 0) {
      findings.push({
        severity: "warning",
        code: "INVALID_DIRECTOR_THRESHOLD",
        subject: p.id,
        message: `Raider "${p.label}" director thresholds (presence_flights=${p.director.presenceFlights}, ore_kg=${p.director.oreKg}) are out of range.`,
      });
    }
  }
  return finalizeEncounterAudit(findings);
}

/** 1-click normalizer snapping out-of-reach raider ramps, Schema 5 resolve bounds, carrier/unit headings, threat caps, and cooldowns. */
export function repairRaidersEncounter(doc: JsonValue): { doc: JsonValue; fixedCount: number } {
  if (!isRecord(doc) || !Array.isArray(doc.raiders)) return { doc, fixedCount: 0 };
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const raiders = next.raiders as Array<Record<string, unknown>>;
  let fixedCount = 0;

  if (Number(next.schema ?? 0) !== 5) {
    next.schema = 5;
    fixedCount++;
  }

  const seenIds = new Set<string>();
  for (let i = 0; i < raiders.length; i++) {
    const r = raiders[i];
    if (!isRecord(r)) continue;
    const baseId = String(r.id ?? `raider_${i}`).trim() || `raider_${i}`;
    let uniqueId = baseId;
    let suffix = 2;
    while (seenIds.has(uniqueId)) {
      uniqueId = `${baseId}_${suffix++}`;
    }
    if (uniqueId !== r.id) {
      r.id = uniqueId;
      fixedCount++;
    }
    seenIds.add(uniqueId);

    const carrier = isRecord(r.carrier) ? r.carrier : {};
    r.carrier = carrier;
    const cCell = readPair(carrier.cell, [20, 0]);
    const rCell = readPair(carrier.ramp, [cCell[0] + 3, cCell[1]]);
    const dist = Math.max(Math.abs(rCell[0] - cCell[0]), Math.abs(rCell[1] - cCell[1]));
    if (dist < 1 || dist > RAMP_REACH_CELLS) {
      carrier.ramp = [cCell[0] + 3, cCell[1]];
      fixedCount++;
    }
    const cHdg = Number(carrier.heading_mdeg ?? 0);
    if (!Number.isFinite(cHdg) || cHdg < 0 || cHdg >= 360000) {
      carrier.heading_mdeg = ((Math.round(cHdg || 0) % 360000) + 360000) % 360000;
      fixedCount++;
    }
    const rawRes = Number(r.resolve_permille ?? 500);
    if (!Number.isFinite(rawRes) || rawRes < 0 || rawRes > 1000) {
      r.resolve_permille = Math.max(0, Math.min(1000, Math.round(rawRes || 500)));
      fixedCount++;
    }
    const units = Array.isArray(r.units) ? (r.units as Array<Record<string, unknown>>) : [];
    const hullCount = Math.max(1, units.length);
    const dir = isRecord(r.director) ? r.director : {};
    r.director = dir;
    const threat = Number(dir.threat ?? hullCount);
    if (!Number.isFinite(threat) || threat <= 0 || threat > hullCount) {
      dir.threat = hullCount;
      fixedCount++;
    }
    const cd = Number(dir.cooldown_ic_s ?? 43200);
    if (!Number.isFinite(cd) || cd <= 0) {
      dir.cooldown_ic_s = 43200;
      fixedCount++;
    }
    const pf = Number(dir.presence_flights ?? 3);
    if (!Number.isFinite(pf) || pf <= 0) {
      dir.presence_flights = 3;
      fixedCount++;
    }
    const oreKg = Number(dir.ore_kg ?? 1000);
    if (!Number.isFinite(oreKg) || oreKg < 0) {
      dir.ore_kg = 1000;
      fixedCount++;
    }
    for (const u of units) {
      if (!isRecord(u)) continue;
      const hdg = Number(u.heading_mdeg ?? 0);
      if (!Number.isFinite(hdg) || hdg < 0 || hdg >= 360000) {
        u.heading_mdeg = ((Math.round(hdg || 0) % 360000) + 360000) % 360000;
        fixedCount++;
      }
      if (typeof u.resolve_permille === "number" && (u.resolve_permille < 0 || u.resolve_permille > 1000)) {
        u.resolve_permille = Math.max(0, Math.min(1000, Math.round(u.resolve_permille)));
        fixedCount++;
      }
    }
  }
  return { doc: fixedCount > 0 ? (next as JsonValue) : doc, fixedCount };
}

/** Cross-pack audit of `proving/scenarios.json` format, chassis tiers/refs, scenario names/modes, and Red/Blue spawn geometry. */
export function auditProvingScenarios(
  doc: JsonValue | null,
  catalog: CatalogData | null = null,
): EncounterAuditReport {
  const report = analyzeProvingScenarios(doc);
  const findings: EncounterAuditFinding[] = [];
  const knownUnits = new Set((catalog?.units ?? []).map((u) => u.unit_id));

  if (isRecord(doc)) {
    const fmt = Number(doc.format ?? 0);
    if (fmt !== 1) {
      findings.push({
        severity: "error",
        code: "INVALID_SCENARIOS_FORMAT",
        subject: "format",
        message: `Proving scenarios format must be 1 (found ${fmt}).`,
      });
    }
    if (!String(doc.ground ?? "").trim()) {
      findings.push({
        severity: "error",
        code: "MISSING_GROUND_ARENA",
        subject: "ground",
        message: "Proving scenarios requires a non-empty ground arena id.",
      });
    }
    if (isRecord(doc.chassis)) {
      for (const tier of ["I", "II", "III"] as const) {
        const uid = typeof doc.chassis[tier] === "string" ? doc.chassis[tier].trim() : "";
        if (!uid) {
          findings.push({
            severity: "error",
            code: "MISSING_CHASSIS_TIER",
            subject: `chassis.${tier}`,
            message: `Proving chassis tier ${tier} must name a unit id.`,
          });
        }
      }
    }
  }

  if (knownUnits.size > 0) {
    for (const [tier, uid] of Object.entries(report.chassis)) {
      if (uid && !knownUnits.has(uid)) {
        findings.push({
          severity: "error",
          code: "UNKNOWN_CHASSIS_UNIT",
          subject: `chassis.${tier}`,
          message: `Proving tier ${tier} references unknown unit "${uid}".`,
        });
      }
    }
  }

  const rawScenarios = isRecord(doc) && Array.isArray(doc.scenarios) ? doc.scenarios : [];
  if (rawScenarios.length === 0) {
    findings.push({
      severity: "error",
      code: "NO_SCENARIOS",
      subject: "scenarios",
      message: "Proving scenarios table must author at least one scenario.",
    });
  }
  const seenScenarioNames = new Set<string>();
  for (let i = 0; i < rawScenarios.length; i++) {
    const raw = rawScenarios[i];
    if (!isRecord(raw)) continue;
    const rawName = String(raw.name ?? "").trim();
    const label = rawName || `scenario_${i}`;
    if (!rawName) {
      findings.push({
        severity: "error",
        code: "EMPTY_SCENARIO_NAME",
        subject: label,
        message: `Scenario #${i} requires a non-empty name.`,
      });
    } else if (seenScenarioNames.has(rawName)) {
      findings.push({
        severity: "error",
        code: "DUPLICATE_SCENARIO_NAME",
        subject: rawName,
        message: `Duplicate proving scenario name "${rawName}".`,
      });
    } else {
      seenScenarioNames.add(rawName);
    }
    const mode = String(raw.mode ?? "").trim();
    if (mode !== "skirmish" && mode !== "hold") {
      findings.push({
        severity: "error",
        code: "INVALID_SCENARIO_MODE",
        subject: label,
        message: `Scenario "${label}" mode "${mode || "(empty)"}" must be "skirmish" or "hold".`,
      });
    }
  }

  for (const sc of report.scenarios) {
    if (sc.symmetryDelta > 0) {
      findings.push({
        severity: "warning",
        code: "ASYMMETRIC_SPAWN_COUNT",
        subject: sc.name,
        message: `Scenario "${sc.name}" has asymmetric spawn count (Red ${sc.red.length} vs Blue ${sc.blue.length}).`,
      });
    }
    if (
      (sc.red.length > 0 && sc.red.length !== PROVING_DEPLOYMENT_CELLS) ||
      (sc.blue.length > 0 && sc.blue.length !== PROVING_DEPLOYMENT_CELLS)
    ) {
      findings.push({
        severity: "error",
        code: "INVALID_DEPLOYMENT_SIZE",
        subject: sc.name,
        message: `Scenario "${sc.name}" non-empty red/blue deployments must have exactly ${PROVING_DEPLOYMENT_CELLS} cells (found Red ${sc.red.length}, Blue ${sc.blue.length}).`,
      });
    }
    const seen = new Set<string>();
    for (const [x, y] of [...sc.red, ...sc.blue]) {
      if (x < 0 || x > 255 || y < 0 || y > 255) {
        findings.push({
          severity: "error",
          code: "OUT_OF_BOUNDS_SPAWN",
          subject: sc.name,
          message: `Scenario "${sc.name}" has spawn cell [${x}, ${y}] outside 0..=255.`,
        });
      }
      const key = `${x},${y}`;
      if (seen.has(key)) {
        findings.push({
          severity: "error",
          code: "DUPLICATE_SPAWN_CELL",
          subject: sc.name,
          message: `Scenario "${sc.name}" places multiple hulls on cell [${x}, ${y}].`,
        });
      } else {
        seen.add(key);
      }
    }
  }
  return finalizeEncounterAudit(findings);
}

function pickFreeCell(
  prefX: number,
  prefY: number,
  occupied: Set<string>,
): [number, number] {
  const x0 = Math.max(0, Math.min(255, prefX));
  const y0 = Math.max(0, Math.min(255, prefY));
  if (!occupied.has(`${x0},${y0}`)) {
    occupied.add(`${x0},${y0}`);
    return [x0, y0];
  }
  for (let d = 1; d <= 255; d++) {
    const right = x0 + d;
    if (right <= 255 && !occupied.has(`${right},${y0}`)) {
      occupied.add(`${right},${y0}`);
      return [right, y0];
    }
    const left = x0 - d;
    if (left >= 0 && !occupied.has(`${left},${y0}`)) {
      occupied.add(`${left},${y0}`);
      return [left, y0];
    }
  }
  return [x0, y0];
}

/** 1-click normalizer fixing format, missing chassis tiers, blank/duplicate scenario names, modes, spawn bounds, collisions, and Red/Blue symmetry. */
export function repairProvingScenarios(doc: JsonValue): { doc: JsonValue; fixedCount: number } {
  if (!isRecord(doc) || !Array.isArray(doc.scenarios)) return { doc, fixedCount: 0 };
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const scenarios = next.scenarios as Array<Record<string, unknown>>;
  let fixedCount = 0;

  if (Number(next.format ?? 0) !== 1) {
    next.format = 1;
    fixedCount++;
  }
  if (!String(next.ground ?? "").trim()) {
    next.ground = "tacsim.arena.proving_ground";
    fixedCount++;
  }
  if (isRecord(next.chassis)) {
    const defaults: Record<string, string> = {
      I: "tacsim.unit.line_tank",
      II: "tacsim.unit.line_tank",
      III: "tacsim.unit.heavy_mk1",
    };
    for (const tier of ["I", "II", "III"] as const) {
      if (!String(next.chassis[tier] ?? "").trim()) {
        next.chassis[tier] = defaults[tier];
        fixedCount++;
      }
    }
  }

  const seenNames = new Set<string>();
  for (let i = 0; i < scenarios.length; i++) {
    const sc = scenarios[i];
    if (!isRecord(sc)) continue;
    const baseName = String(sc.name ?? "").trim() || `scenario_${i + 1}`;
    let uniqueName = baseName;
    let suffix = 2;
    while (seenNames.has(uniqueName)) {
      uniqueName = `${baseName}_${suffix++}`;
    }
    if (uniqueName !== sc.name) {
      sc.name = uniqueName;
      fixedCount++;
    }
    seenNames.add(uniqueName);

    const mode = String(sc.mode ?? "").trim();
    const normalizedMode = mode === "skirmish" || mode === "hold" ? mode : "skirmish";
    if (sc.mode !== normalizedMode) {
      sc.mode = normalizedMode;
      fixedCount++;
    }

    const rawRed = Array.isArray(sc.red) ? sc.red.map((p) => readPair(p)) : [];
    const rawBlue = Array.isArray(sc.blue) ? sc.blue.map((p) => readPair(p)) : [];

    const dedupClamp = (list: Array<[number, number]>): Array<[number, number]> => {
      const out: Array<[number, number]> = [];
      const seen = new Set<string>();
      for (const [rx, ry] of list) {
        const cx = Math.max(0, Math.min(255, rx));
        const cy = Math.max(0, Math.min(255, ry));
        if (cx !== rx || cy !== ry) fixedCount++;
        const k = `${cx},${cy}`;
        if (seen.has(k)) {
          fixedCount++;
          continue;
        }
        seen.add(k);
        out.push([cx, cy]);
      }
      return out;
    };

    let red = dedupClamp(rawRed);
    let blue = dedupClamp(rawBlue);
    if (red.length === 0 && blue.length > 0) {
      const occupied = new Set(blue.map(([x, y]) => `${x},${y}`));
      red = blue.map(([bx, by]) => pickFreeCell(256 - bx, by, occupied));
      fixedCount++;
    }
    if (red.length > 0) {
      if (red.length > PROVING_DEPLOYMENT_CELLS) {
        red = red.slice(0, PROVING_DEPLOYMENT_CELLS);
        fixedCount++;
      } else if (red.length < PROVING_DEPLOYMENT_CELLS) {
        const occupied = new Set(red.map(([x, y]) => `${x},${y}`));
        const anchor = red[red.length - 1] ?? [100, 97];
        let step = 1;
        while (red.length < PROVING_DEPLOYMENT_CELLS) {
          red.push(pickFreeCell(anchor[0], anchor[1] + step, occupied));
          step++;
        }
        fixedCount++;
      }
      const occupied = new Set(red.map(([x, y]) => `${x},${y}`));
      if (blue.length !== PROVING_DEPLOYMENT_CELLS) {
        blue = red.map(([rx, ry]) => pickFreeCell(256 - rx, ry, occupied));
        fixedCount++;
      } else {
        let collided = false;
        const resolvedBlue: Array<[number, number]> = [];
        for (const [bx, by] of blue) {
          if (occupied.has(`${bx},${by}`)) {
            collided = true;
            resolvedBlue.push(pickFreeCell(256 - bx, by, occupied));
          } else {
            occupied.add(`${bx},${by}`);
            resolvedBlue.push([bx, by]);
          }
        }
        if (collided) {
          blue = resolvedBlue;
          fixedCount++;
        }
      }
    } else {
      blue = [];
    }
    sc.red = red;
    sc.blue = blue;
  }
  return { doc: fixedCount > 0 ? (next as JsonValue) : doc, fixedCount };
}

/** Cross-pack audit of `space/picket_cast.json` unit refs, 64-hex doctrine hashes, and orbital intercept closure. */
export function auditPicketCast(
  doc: JsonValue | null,
  catalog: CatalogData | null = null,
  doctrineSources?: Readonly<Record<string, string>>,
): EncounterAuditReport {
  const report = analyzePicketCast(doc);
  const findings: EncounterAuditFinding[] = [];
  const knownUnits = new Set((catalog?.units ?? []).map((u) => u.unit_id));

  for (const a of report.actors) {
    if (knownUnits.size > 0 && a.unit && !knownUnits.has(a.unit)) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_PICKET_UNIT",
        subject: a.key,
        message: `Picket actor "${a.key}" references unknown unit "${a.unit}".`,
      });
    }
    if (!a.digestValid) {
      findings.push({
        severity: "error",
        code: "INVALID_DOCTRINE_SHA256",
        subject: a.key,
        message: `Picket actor "${a.key}" doctrine_sha256 must be 64 lowercase hex characters.`,
      });
    } else if (doctrineSources && a.doctrine && a.doctrine in doctrineSources) {
      const expected = sha256HexUtf8(doctrineSources[a.doctrine]!);
      if (a.doctrineSha256 !== expected) {
        findings.push({
          severity: "error",
          code: "STALE_DOCTRINE_SHA256",
          subject: a.key,
          message: `Picket actor "${a.key}" pins stale doctrine_sha256 for "${a.doctrine}" (expected ${expected.slice(0, 12)}…).`,
        });
      }
    }
  }
  if (!report.droneDigestValid) {
    findings.push({
      severity: "error",
      code: "INVALID_DOCTRINE_SHA256",
      subject: "drone",
      message: "Drone doctrine_sha256 must be 64 lowercase hex characters.",
    });
  } else if (doctrineSources && report.droneDoctrine && report.droneDoctrine in doctrineSources) {
    const expected = sha256HexUtf8(doctrineSources[report.droneDoctrine]!);
    if (report.droneSha256 !== expected) {
      findings.push({
        severity: "error",
        code: "STALE_DOCTRINE_SHA256",
        subject: "drone",
        message: `Drone pins stale doctrine_sha256 for "${report.droneDoctrine}" (expected ${expected.slice(0, 12)}…).`,
      });
    }
  }
  if (report.intercept) {
    if (report.intercept.closingSpeedMs <= 0) {
      findings.push({
        severity: "warning",
        code: "DIVERGING_INTERCEPT_VECTOR",
        subject: "raider",
        message: `Raider and corvette are diverging (closing speed ${report.intercept.closingSpeedMs} m/s).`,
      });
    } else if (report.intercept.closestApproachKm > 50) {
      findings.push({
        severity: "warning",
        code: "WIDE_MISS_CPA",
        subject: "raider",
        message: `Closest approach (${report.intercept.closestApproachKm} km) exceeds 50 km picket engagement envelope.`,
      });
    }
  }
  if (report.interdictorIntercept) {
    if (report.interdictorIntercept.closingSpeedMs <= 0) {
      findings.push({
        severity: "warning",
        code: "DIVERGING_INTERCEPT_VECTOR",
        subject: "interdictor",
        message: `Interdictor and corvette are diverging (closing speed ${report.interdictorIntercept.closingSpeedMs} m/s).`,
      });
    } else if (report.interdictorIntercept.closestApproachKm > 50) {
      findings.push({
        severity: "warning",
        code: "WIDE_MISS_CPA",
        subject: "interdictor",
        message: `Interdictor closest approach (${report.interdictorIntercept.closestApproachKm} km) exceeds 50 km picket engagement envelope.`,
      });
    }
  }
  return finalizeEncounterAudit(findings);
}

function alignTargetToCorvette(
  corv: Record<string, unknown>,
  target: Record<string, unknown>,
): boolean {
  const cPos = readTriple(corv.pos_m);
  const cVel = readTriple(corv.vel_mmps);
  const tPos = readTriple(target.pos_m);
  const tVel = readTriple(target.vel_mmps);

  const dx = cPos[0] - tPos[0];
  const dy = cPos[1] - tPos[1];
  const dz = cPos[2] - tPos[2];
  const dist = Math.hypot(dx, dy, dz);
  if (dist < 1) return false;

  const curSpeedMmps = Math.hypot(tVel[0], tVel[1], tVel[2]);
  const closingSpeedMmps = Math.max(10000, curSpeedMmps >= 5000 ? curSpeedMmps : 20000);
  const newVel: [number, number, number] = [
    Math.round(cVel[0] + (dx / dist) * closingSpeedMmps),
    Math.round(cVel[1] + (dy / dist) * closingSpeedMmps),
    Math.round(cVel[2] + (dz / dist) * closingSpeedMmps),
  ];
  if (newVel[0] !== tVel[0] || newVel[1] !== tVel[1] || newVel[2] !== tVel[2]) {
    target.vel_mmps = newVel;
    return true;
  }
  return false;
}

/**
 * 1-click orbital intercept aligner setting the raider (and any diverging or
 * wide-miss interdictor) onto a true relative-velocity collision course against
 * the moving corvette (guaranteed CPA = 0 km) and normalizing any uppercase
 * 64-hex doctrine_sha256 digests to lowercase.
 */
export function alignPicketInterceptVector(
  doc: JsonValue,
  doctrineSources?: Readonly<Record<string, string>>,
): { doc: JsonValue; fixedCount: number } {
  if (!isRecord(doc)) {
    return { doc, fixedCount: 0 };
  }
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  let fixedCount = 0;

  for (const key of ["corvette", "raider", "interdictor", "drone"] as const) {
    const node = next[key];
    if (!isRecord(node)) continue;
    const doctrineName = typeof node.doctrine === "string" ? node.doctrine.trim() : "";
    if (doctrineSources && doctrineName && doctrineName in doctrineSources) {
      const expected = sha256HexUtf8(doctrineSources[doctrineName]!);
      if (node.doctrine_sha256 !== expected) {
        node.doctrine_sha256 = expected;
        fixedCount++;
        continue;
      }
    }
    if (typeof node.doctrine_sha256 !== "string") continue;
    const trimmed = node.doctrine_sha256.trim();
    if (HEX64_ANYCASE_RE.test(trimmed) && trimmed !== trimmed.toLowerCase()) {
      node.doctrine_sha256 = trimmed.toLowerCase();
      fixedCount++;
    }
  }

  if (isRecord(next.corvette) && isRecord(next.raider)) {
    if (alignTargetToCorvette(next.corvette, next.raider)) {
      fixedCount++;
    }
  }
  if (isRecord(next.corvette) && isRecord(next.interdictor)) {
    const current = analyzePicketCast(next as JsonValue);
    if (
      current.interdictorIntercept &&
      (current.interdictorIntercept.closingSpeedMs <= 0 ||
        current.interdictorIntercept.closestApproachKm > 50)
    ) {
      if (alignTargetToCorvette(next.corvette, next.interdictor)) {
        fixedCount++;
      }
    }
  }
  return { doc: fixedCount > 0 ? (next as JsonValue) : doc, fixedCount };
}

export type RaiderWavePresetId =
  | "scout_probe"
  | "armored_picket"
  | "convoy_ambush"
  | "heavy_siege_line";

export interface RaiderWavePresetInfo {
  id: RaiderWavePresetId;
  label: string;
  description: string;
}

export const RAIDER_WAVE_PRESETS: readonly RaiderWavePresetInfo[] = [
  {
    id: "scout_probe",
    label: "Scout Probe (2 hulls)",
    description: "Light 2-tank probe wave with low resolve and fast cooldown.",
  },
  {
    id: "armored_picket",
    label: "Armored Picket (4 hulls)",
    description: "Mixed picket force (3 line tanks + 1 heavy) for mid-tier pressure.",
  },
  {
    id: "convoy_ambush",
    label: "Convoy Ambush (5 hulls)",
    description: "High-threat ambush wing (4 line tanks + 1 heavy) targeting ore haulers.",
  },
  {
    id: "heavy_siege_line",
    label: "Heavy Siege Line (6 hulls)",
    description: "Extreme-tier assault spearhead (3 heavy + 3 line tanks, high resolve).",
  },
];

export type RaiderDifficultyTier = "low" | "moderate" | "high" | "extreme";

export interface RaiderPartyBudgetReport {
  hullCount: number;
  heavyHullCount: number;
  estimatedTotalArmor: number;
  estimatedTotalInternals: number;
  moraleFactorPct: number;
  threatBudgetScore: number;
  difficultyTier: RaiderDifficultyTier;
  recommendedDirectorThreat: number;
}

/** Compute deterministic armor, internals, morale, and threat budget score for a frontier raider party. */
export function evaluateRaiderPartyBudget(
  party: Pick<RaiderPartySummary, "units" | "resolvePermille">,
  catalog: CatalogData | null = null,
): RaiderPartyBudgetReport {
  const unitMap = new Map(
    (catalog?.units ?? []).map((u) => [u.unit_id, u]),
  );
  let heavyHullCount = 0;
  let estimatedTotalArmor = 0;
  let estimatedTotalInternals = 0;

  for (const u of party.units) {
    const uid = u.unit ?? "";
    const cat = unitMap.get(uid);
    const idHeavy = uid.toLowerCase().includes("heavy");
    if (cat && cat.total_armor > 0) {
      estimatedTotalArmor += cat.total_armor;
      estimatedTotalInternals += Math.max(0, cat.total_internals);
      if (idHeavy || cat.total_armor >= 1200) heavyHullCount += 1;
    } else {
      if (idHeavy) heavyHullCount += 1;
      estimatedTotalArmor += idHeavy ? 1600 : 800;
      estimatedTotalInternals += idHeavy ? 320 : 180;
    }
  }

  const clampedResolve = Math.max(0, Math.min(1000, Math.round(party.resolvePermille)));
  const moraleFactorPct = Math.round(clampedResolve / 10);
  const baseCombat = estimatedTotalArmor * 0.45 + estimatedTotalInternals * 1.2;
  const moraleMult = 0.5 + clampedResolve / 2000;
  const threatBudgetScore = Math.round(baseCombat * moraleMult);
  const difficultyTier: RaiderDifficultyTier =
    threatBudgetScore < 1200
      ? "low"
      : threatBudgetScore < 2500
        ? "moderate"
        : threatBudgetScore < 4500
          ? "high"
          : "extreme";
  const hullCount = party.units.length;
  return {
    hullCount,
    heavyHullCount,
    estimatedTotalArmor,
    estimatedTotalInternals,
    moraleFactorPct,
    threatBudgetScore,
    difficultyTier,
    recommendedDirectorThreat: Math.max(1, Math.min(22, hullCount)),
  };
}

function nextUniquePresetKey(existing: Iterable<string>, desired: string): string {
  const seen = new Set(existing);
  if (!seen.has(desired)) return desired;
  let n = 2;
  while (seen.has(`${desired}_${n}`)) n += 1;
  return `${desired}_${n}`;
}

/** Append a canonical Schema-5 frontier raider wave preset with 100% audit health. */
export function addRaiderWaveFromPreset(
  doc: JsonValue,
  presetId: RaiderWavePresetId,
  catalog: CatalogData | null = null,
): { doc: JsonValue; partyIndex: number; partyId: string } {
  if (!isRecord(doc)) return { doc, partyIndex: -1, partyId: "" };
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  if (!Array.isArray(clone.raiders)) clone.raiders = [];
  if (Number(clone.schema ?? 0) !== 5) clone.schema = 5;

  const list = clone.raiders as Array<Record<string, unknown>>;
  const existingIds = list.map((r, i) => String(isRecord(r) ? (r.id ?? `raider_${i}`) : `raider_${i}`));
  const site = (catalog?.ports?.[0]?.id && catalog.ports[0].id.trim()) || "ahuna_port";

  const templates: Record<
    RaiderWavePresetId,
    {
      label: string;
      leader: string;
      organization: string;
      resolve: number;
      carrierName: string;
      cell: [number, number];
      ramp: [number, number];
      heading: number;
      hulls: Array<{ unit: string; name: string }>;
      presenceFlights: number;
      oreKg: number;
      cooldownIcS: number;
    }
  > = {
    scout_probe: {
      label: "Scout Probe",
      leader: "Dario Kest",
      organization: "Belt Outriders",
      resolve: 450,
      carrierName: "Outrider Skiff",
      cell: [26, -4],
      ramp: [29, -4],
      heading: 90000,
      hulls: [
        { unit: "tacsim.unit.line_tank", name: "Outrider One" },
        { unit: "tacsim.unit.line_tank", name: "Outrider Two" },
      ],
      presenceFlights: 2,
      oreKg: 600,
      cooldownIcS: 28800,
    },
    armored_picket: {
      label: "Armored Picket",
      leader: "Sora Lind",
      organization: "Iron Picket Guild",
      resolve: 650,
      carrierName: "Picket Barge",
      cell: [34, 8],
      ramp: [37, 8],
      heading: 270000,
      hulls: [
        { unit: "tacsim.unit.line_tank", name: "Picket One" },
        { unit: "tacsim.unit.line_tank", name: "Picket Two" },
        { unit: "tacsim.unit.line_tank", name: "Picket Three" },
        { unit: "tacsim.unit.heavy_mk1", name: "Picket Hammer" },
      ],
      presenceFlights: 3,
      oreKg: 1200,
      cooldownIcS: 43200,
    },
    convoy_ambush: {
      label: "Convoy Ambush",
      leader: "Maren Voss",
      organization: "Kirkwood Corsairs",
      resolve: 700,
      carrierName: "Corsair Lander",
      cell: [-28, 12],
      ramp: [-25, 12],
      heading: 90000,
      hulls: [
        { unit: "tacsim.unit.line_tank", name: "Ambush One" },
        { unit: "tacsim.unit.line_tank", name: "Ambush Two" },
        { unit: "tacsim.unit.line_tank", name: "Ambush Three" },
        { unit: "tacsim.unit.line_tank", name: "Ambush Four" },
        { unit: "tacsim.unit.heavy_mk1", name: "Ambush Anvil" },
      ],
      presenceFlights: 4,
      oreKg: 1800,
      cooldownIcS: 36000,
    },
    heavy_siege_line: {
      label: "Heavy Siege Line",
      leader: "Vex Korin",
      organization: "Red Bastion Reavers",
      resolve: 900,
      carrierName: "Bastion Heavy Barge",
      cell: [42, -14],
      ramp: [39, -14],
      heading: 270000,
      hulls: [
        { unit: "tacsim.unit.heavy_mk1", name: "Bastion One" },
        { unit: "tacsim.unit.heavy_mk1", name: "Bastion Two" },
        { unit: "tacsim.unit.heavy_mk1", name: "Bastion Three" },
        { unit: "tacsim.unit.line_tank", name: "Escort One" },
        { unit: "tacsim.unit.line_tank", name: "Escort Two" },
        { unit: "tacsim.unit.line_tank", name: "Escort Three" },
      ],
      presenceFlights: 5,
      oreKg: 2500,
      cooldownIcS: 57600,
    },
  };

  const t = templates[presetId] ?? templates.scout_probe;
  const partyId = nextUniquePresetKey(existingIds, `tacsim.raider.${presetId}`);
  list.push({
    id: partyId,
    label: t.label,
    leader: t.leader,
    organization: t.organization,
    resolve_permille: t.resolve,
    site,
    carrier: {
      unit: "tacsim.unit.dray",
      name: t.carrierName,
      cell: [...t.cell],
      heading_mdeg: t.heading,
      ramp: [...t.ramp],
    },
    units: t.hulls.map((h) => ({
      unit: h.unit,
      name: h.name,
      heading_mdeg: t.heading,
    })),
    director: {
      presence_flights: t.presenceFlights,
      ore_kg: t.oreKg,
      cooldown_ic_s: t.cooldownIcS,
      threat: t.hulls.length,
    },
  });
  return { doc: clone as JsonValue, partyIndex: list.length - 1, partyId };
}

export type ProvingFormationPresetId =
  | "line_abreast"
  | "echelon_flank"
  | "ridge_hold"
  | "close_brawl";

export interface ProvingFormationPresetInfo {
  id: ProvingFormationPresetId;
  label: string;
  mode: "skirmish" | "hold";
}

export const PROVING_FORMATION_PRESETS: readonly ProvingFormationPresetInfo[] = [
  { id: "line_abreast", label: "Line Abreast (6v6 Skirmish · 490 m)", mode: "skirmish" },
  { id: "echelon_flank", label: "Echelon Flank (6v6 Skirmish · 580 m)", mode: "skirmish" },
  { id: "ridge_hold", label: "Central Ridge Hold (6v6 Hold · 560 m)", mode: "hold" },
  { id: "close_brawl", label: "Close Quarters Brawl (6v6 Skirmish · 260 m)", mode: "skirmish" },
];

/** Append a symmetric 6v6 proving ground formation scenario with 100% audit health. */
export function addProvingScenarioFromPreset(
  doc: JsonValue,
  presetId: ProvingFormationPresetId,
): { doc: JsonValue; scenarioIndex: number; scenarioName: string } {
  if (!isRecord(doc)) return { doc, scenarioIndex: -1, scenarioName: "" };
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  if (!Array.isArray(clone.scenarios)) clone.scenarios = [];
  if (Number(clone.format ?? 0) !== 1) clone.format = 1;
  if (typeof clone.ground !== "string" || !clone.ground.trim()) {
    clone.ground = "tacsim.arena.proving_ground";
  }

  const list = clone.scenarios as Array<Record<string, unknown>>;
  const existingNames = list.map((s, i) => String(isRecord(s) ? (s.name ?? `scenario_${i}`) : `scenario_${i}`));

  const templates: Record<
    ProvingFormationPresetId,
    { mode: "skirmish" | "hold"; red: Array<[number, number]>; blue: Array<[number, number]> }
  > = {
    line_abreast: {
      mode: "skirmish",
      red: [[104, 96], [104, 97], [104, 98], [103, 96], [103, 97], [103, 98]],
      blue: [[152, 96], [152, 97], [152, 98], [153, 96], [153, 97], [153, 98]],
    },
    echelon_flank: {
      mode: "skirmish",
      red: [[94, 90], [96, 94], [98, 98], [100, 102], [102, 106], [104, 110]],
      blue: [[162, 110], [160, 106], [158, 102], [156, 98], [154, 94], [152, 90]],
    },
    ridge_hold: {
      mode: "hold",
      red: [[98, 122], [100, 125], [102, 127], [102, 129], [100, 131], [98, 134]],
      blue: [[158, 122], [156, 125], [154, 127], [154, 129], [156, 131], [158, 134]],
    },
    close_brawl: {
      mode: "skirmish",
      red: [[116, 124], [116, 128], [116, 132], [114, 125], [114, 128], [114, 131]],
      blue: [[140, 124], [140, 128], [140, 132], [142, 125], [142, 128], [142, 131]],
    },
  };

  const t = templates[presetId] ?? templates.line_abreast;
  const scenarioName = nextUniquePresetKey(existingNames, presetId);
  list.push({
    name: scenarioName,
    mode: t.mode,
    red: t.red.map(([x, y]) => [x, y]),
    blue: t.blue.map(([x, y]) => [x, y]),
  });
  return { doc: clone as JsonValue, scenarioIndex: list.length - 1, scenarioName };
}

export type PicketEngagementPresetId =
  | "close_patrol"
  | "long_intercept"
  | "escort_screen";

export interface PicketEngagementPreset {
  id: PicketEngagementPresetId;
  shortLabel: string;
  summary: string;
  corvettePosM: [number, number, number];
  corvetteVelMmps: [number, number, number];
  raiderPosM: [number, number, number];
  raiderVelMmps: [number, number, number];
  interdictorPosM: [number, number, number];
  interdictorVelMmps: [number, number, number];
}

export const PICKET_ENGAGEMENT_PRESETS: readonly PicketEngagementPreset[] = [
  {
    id: "close_patrol",
    shortLabel: "Close Patrol",
    summary: "Shipped Kirkwood customs intercept (126 km closing to 0.4 km PD merge).",
    corvettePosM: [-6000, 400, 0],
    corvetteVelMmps: [13800, 0, 0],
    raiderPosM: [120000, 0, 0],
    raiderVelMmps: [-20000, 0, 0],
    interdictorPosM: [18000, 0, 0],
    interdictorVelMmps: [-20000, 0, 0],
  },
  {
    id: "long_intercept",
    shortLabel: "Long Intercept",
    summary: "Long-range torpedo opener (300.2 km) closing into 12 km laser brawl.",
    corvettePosM: [-40000, 12000, 0],
    corvetteVelMmps: [18000, 0, 0],
    raiderPosM: [260000, 0, 0],
    raiderVelMmps: [-22000, 0, 0],
    interdictorPosM: [120000, 6000, 0],
    interdictorVelMmps: [-16000, 0, 0],
  },
  {
    id: "escort_screen",
    shortLabel: "Escort Screen",
    summary: "Flanking torpedo-range contact (201.4 km) closing to 24 km screen pass.",
    corvettePosM: [-20000, -10000, 0],
    corvetteVelMmps: [15000, 3000, 0],
    raiderPosM: [180000, 14000, 0],
    raiderVelMmps: [-25000, 3000, 0],
    interdictorPosM: [60000, -10000, 0],
    interdictorVelMmps: [-15000, 3000, 0],
  },
];

/** Apply a canonical zero-warning orbital engagement vector preset to `space/picket_cast.json`. */
export function applyPicketEngagementPreset(
  doc: JsonValue,
  presetId: PicketEngagementPresetId | string,
): JsonValue {
  const preset = PICKET_ENGAGEMENT_PRESETS.find((p) => p.id === presetId);
  if (!preset || !isRecord(doc)) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  if (isRecord(clone.corvette)) {
    clone.corvette.pos_m = [...preset.corvettePosM];
    clone.corvette.vel_mmps = [...preset.corvetteVelMmps];
  }
  if (isRecord(clone.raider)) {
    clone.raider.pos_m = [...preset.raiderPosM];
    clone.raider.vel_mmps = [...preset.raiderVelMmps];
  }
  if (isRecord(clone.interdictor)) {
    clone.interdictor.pos_m = [...preset.interdictorPosM];
    clone.interdictor.vel_mmps = [...preset.interdictorVelMmps];
  }
  return clone as JsonValue;
}

export type PicketEngagementVerdict =
  | "point_blank_merge"
  | "laser_brawl"
  | "torpedo_duel"
  | "no_intercept";

export interface PicketEngagementSimReport {
  targetKey: "raider" | "interdictor";
  initialRangeKm: number;
  closingSpeedMs: number;
  closestApproachKm: number;
  timeToClosestApproachS: number;
  entersTorpedoRange: boolean;
  timeToTorpedoS: number;
  entersLaserRange: boolean;
  timeToLaserS: number;
  entersPdRange: boolean;
  timeToPdS: number;
  verdict: PicketEngagementVerdict;
}

const PICKET_TORPEDO_RANGE_M = 250_000;
const PICKET_LASER_RANGE_M = 150_000;
const PICKET_PD_RANGE_M = 4_000;

function roundAwayFromZeroPicket(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Compute exact closed-form kinematic entry times into Doc 49 orbital weapon envelopes
 * (250 km torpedo, 150 km laser, 4 km point-defense) between `corvette` and `targetKey`.
 */
export function simulatePicketEngagement(
  doc: JsonValue | null,
  targetKey: "raider" | "interdictor" = "raider",
): PicketEngagementSimReport {
  const fallback: PicketEngagementSimReport = {
    targetKey,
    initialRangeKm: 0,
    closingSpeedMs: 0,
    closestApproachKm: 0,
    timeToClosestApproachS: 0,
    entersTorpedoRange: false,
    timeToTorpedoS: -1,
    entersLaserRange: false,
    timeToLaserS: -1,
    entersPdRange: false,
    timeToPdS: -1,
    verdict: "no_intercept",
  };
  if (!isRecord(doc) || !isRecord(doc.corvette) || !isRecord(doc[targetKey])) {
    return fallback;
  }
  const cPos = readTriple(doc.corvette.pos_m);
  const cVel = readTriple(doc.corvette.vel_mmps);
  const tObj = doc[targetKey] as Record<string, unknown>;
  const tPos = readTriple(tObj.pos_m);
  const tVel = readTriple(tObj.vel_mmps);

  const dx = tPos[0] - cPos[0];
  const dy = tPos[1] - cPos[1];
  const dz = tPos[2] - cPos[2];
  const vx = (tVel[0] - cVel[0]) / 1000;
  const vy = (tVel[1] - cVel[1]) / 1000;
  const vz = (tVel[2] - cVel[2]) / 1000;

  const a = vx * vx + vy * vy + vz * vz;
  const b = dx * vx + dy * vy + dz * vz;
  const c = dx * dx + dy * dy + dz * dz;
  const initialDistM = Math.sqrt(c);

  const initialRangeKm = roundAwayFromZeroPicket((initialDistM / 1000) * 10) / 10;
  const closingSpeedMs =
    initialDistM > 1e-6 ? roundAwayFromZeroPicket((-b / initialDistM) * 10) / 10 : 0;
  const tCpa = a > 1e-9 && b < 0 ? -b / a : 0;
  const cpaM = Math.sqrt(Math.max(0, c + 2 * b * tCpa + a * tCpa * tCpa));
  const closestApproachKm = roundAwayFromZeroPicket((cpaM / 1000) * 100) / 100;
  const timeToClosestApproachS = roundAwayFromZeroPicket(tCpa);

  const solveEntryS = (rangeM: number): number => {
    const r2 = rangeM * rangeM;
    if (c <= r2) return 0;
    if (a <= 1e-9 || b >= 0) return -1;
    const disc = b * b - a * (c - r2);
    if (disc < 0) return -1;
    const t = (-b - Math.sqrt(disc)) / a;
    if (t < 0) return -1;
    return roundAwayFromZeroPicket(t * 10) / 10;
  };

  const timeToTorpedoS = solveEntryS(PICKET_TORPEDO_RANGE_M);
  const timeToLaserS = solveEntryS(PICKET_LASER_RANGE_M);
  const timeToPdS = solveEntryS(PICKET_PD_RANGE_M);
  const entersTorpedoRange = timeToTorpedoS >= 0;
  const entersLaserRange = timeToLaserS >= 0;
  const entersPdRange = timeToPdS >= 0;

  const verdict: PicketEngagementVerdict = entersPdRange
    ? "point_blank_merge"
    : entersLaserRange
      ? "laser_brawl"
      : entersTorpedoRange
        ? "torpedo_duel"
        : "no_intercept";

  return {
    targetKey,
    initialRangeKm,
    closingSpeedMs,
    closestApproachKm,
    timeToClosestApproachS,
    entersTorpedoRange,
    timeToTorpedoS,
    entersLaserRange,
    timeToLaserS,
    entersPdRange,
    timeToPdS,
    verdict,
  };
}

export type RaiderCampaignFindingCode =
  | "INVERTED_THREAT_GATE"
  | "DIFFICULTY_SPIKE"
  | "COOLDOWN_STARVATION"
  | "DUPLICATE_DIRECTOR_GATE";

export interface RaiderCampaignWavePoint {
  partyIndex: number;
  id: string;
  label: string;
  site: string;
  hullCount: number;
  threatBudgetScore: number;
  difficultyTier: RaiderDifficultyTier;
  presenceFlights: number;
  oreKg: number;
  cooldownIcS: number;
  directorThreat: number;
  stepRatio: number;
}

export interface RaiderCampaignFinding {
  severity: "error" | "warning";
  code: RaiderCampaignFindingCode;
  partyId: string;
  message: string;
}

export interface RaiderCampaignCurveReport {
  waveCount: number;
  minBudgetScore: number;
  maxBudgetScore: number;
  maxStepRatio: number;
  invertedGateCount: number;
  spikeCount: number;
  cooldownWarningCount: number;
  duplicateGateCount: number;
  campaignCurveScore: number;
  curveGrade: "A" | "B" | "C" | "D";
  orderedWaves: RaiderCampaignWavePoint[];
  findings: RaiderCampaignFinding[];
}

const HEAVY_WAVE_MIN_COOLDOWN_S = 28800;

/**
 * Analyze multi-wave Frontier Raider progression in director unlock order
 * (`presence_flights`, `ore_kg`, `threat`), flagging inverted power gates,
 * >2.2x difficulty spikes, cooldown starvation on heavy waves, and same-site
 * duplicate director trigger gates.
 */
export function analyzeRaiderCampaignCurve(
  doc: JsonValue | null,
  catalog: CatalogData | null = null,
): RaiderCampaignCurveReport {
  const raiders = analyzeRaidersDoc(doc);
  if (raiders.parties.length === 0) {
    return {
      waveCount: 0,
      minBudgetScore: 0,
      maxBudgetScore: 0,
      maxStepRatio: 0,
      invertedGateCount: 0,
      spikeCount: 0,
      cooldownWarningCount: 0,
      duplicateGateCount: 0,
      campaignCurveScore: 100,
      curveGrade: "A",
      orderedWaves: [],
      findings: [],
    };
  }

  const orderedWaves: RaiderCampaignWavePoint[] = raiders.parties.map((p) => {
    const budget = evaluateRaiderPartyBudget(p, catalog);
    return {
      partyIndex: p.index,
      id: p.id,
      label: p.label || p.id,
      site: p.site,
      hullCount: budget.hullCount,
      threatBudgetScore: budget.threatBudgetScore,
      difficultyTier: budget.difficultyTier,
      presenceFlights: p.director.presenceFlights,
      oreKg: p.director.oreKg,
      cooldownIcS: p.director.cooldownIcS,
      directorThreat: p.director.threat,
      stepRatio: 1,
    };
  });

  orderedWaves.sort(
    (a, b) =>
      a.presenceFlights - b.presenceFlights ||
      a.oreKg - b.oreKg ||
      a.directorThreat - b.directorThreat ||
      a.partyIndex - b.partyIndex,
  );

  let minBudgetScore = orderedWaves[0]!.threatBudgetScore;
  let maxBudgetScore = orderedWaves[0]!.threatBudgetScore;
  let maxStepRatio = orderedWaves.length === 1 ? 1 : 0;
  let invertedGateCount = 0;
  let spikeCount = 0;
  let cooldownWarningCount = 0;
  let duplicateGateCount = 0;
  const findings: RaiderCampaignFinding[] = [];
  const seenSiteGates = new Map<string, string>();

  for (let i = 0; i < orderedWaves.length; i++) {
    const w = orderedWaves[i]!;
    if (w.threatBudgetScore < minBudgetScore) minBudgetScore = w.threatBudgetScore;
    if (w.threatBudgetScore > maxBudgetScore) maxBudgetScore = w.threatBudgetScore;

    const gateKey = `${w.site.trim().toLowerCase()}|${w.presenceFlights}|${w.oreKg}`;
    const existingWaveId = seenSiteGates.get(gateKey);
    if (existingWaveId !== undefined) {
      duplicateGateCount += 1;
      findings.push({
        severity: "warning",
        code: "DUPLICATE_DIRECTOR_GATE",
        partyId: w.id,
        message: `Wave "${w.id}" shares director gate (${w.presenceFlights} flights, ${w.oreKg} kg) on "${w.site || "any"}" with "${existingWaveId}".`,
      });
    } else {
      seenSiteGates.set(gateKey, w.id);
    }

    if (
      (w.threatBudgetScore >= 2000 || w.hullCount >= 4) &&
      w.cooldownIcS < HEAVY_WAVE_MIN_COOLDOWN_S
    ) {
      cooldownWarningCount += 1;
      findings.push({
        severity: "warning",
        code: "COOLDOWN_STARVATION",
        partyId: w.id,
        message: `Heavy wave "${w.id}" cooldown (${w.cooldownIcS}s) is below ${HEAVY_WAVE_MIN_COOLDOWN_S}s minimum respite.`,
      });
    }

    if (i > 0) {
      const prev = orderedWaves[i - 1]!;
      const ratio =
        prev.threatBudgetScore > 0
          ? roundAwayFromZeroPicket((w.threatBudgetScore / prev.threatBudgetScore) * 100) / 100
          : 1;
      w.stepRatio = ratio;
      if (ratio > maxStepRatio) maxStepRatio = ratio;

      if (w.threatBudgetScore < prev.threatBudgetScore) {
        invertedGateCount += 1;
        findings.push({
          severity: "error",
          code: "INVERTED_THREAT_GATE",
          partyId: w.id,
          message: `Wave "${w.id}" (budget ${w.threatBudgetScore}) unlocks after stronger wave "${prev.id}" (budget ${prev.threatBudgetScore}).`,
        });
      } else if (
        prev.threatBudgetScore > 0 &&
        w.threatBudgetScore * 10 > prev.threatBudgetScore * 22
      ) {
        spikeCount += 1;
        findings.push({
          severity: "warning",
          code: "DIFFICULTY_SPIKE",
          partyId: w.id,
          message: `Wave "${w.id}" spikes ${ratio}x above "${prev.id}" (> 2.2x step threshold).`,
        });
      }
    }
  }

  const errorCount = invertedGateCount;
  const warningCount = spikeCount + cooldownWarningCount + duplicateGateCount;
  const campaignCurveScore = Math.max(0, 100 - errorCount * 22 - warningCount * 10);
  const curveGrade: "A" | "B" | "C" | "D" =
    campaignCurveScore >= 90
      ? "A"
      : campaignCurveScore >= 75
        ? "B"
        : campaignCurveScore >= 55
          ? "C"
          : "D";

  return {
    waveCount: orderedWaves.length,
    minBudgetScore,
    maxBudgetScore,
    maxStepRatio,
    invertedGateCount,
    spikeCount,
    cooldownWarningCount,
    duplicateGateCount,
    campaignCurveScore,
    curveGrade,
    orderedWaves,
    findings,
  };
}

/**
 * 1-click director pacing auto-tuner: ranks all raider parties from weakest to
 * strongest by combat threat budget and assigns monotonically escalating
 * `presence_flights`, `ore_kg`, `cooldown_ic_s`, and hull-bounded `threat`.
 */
export function autoTuneRaiderEscalation(
  doc: JsonValue,
  catalog: CatalogData | null = null,
): { doc: JsonValue; tunedPartyCount: number } {
  if (!isRecord(doc) || !Array.isArray(doc.raiders) || doc.raiders.length === 0) {
    return { doc, tunedPartyCount: 0 };
  }
  const parsed = analyzeRaidersDoc(doc);
  if (parsed.parties.length === 0) return { doc, tunedPartyCount: 0 };

  const ranked = parsed.parties
    .map((p) => {
      const b = evaluateRaiderPartyBudget(p, catalog);
      return {
        partyIndex: p.index,
        budgetScore: b.threatBudgetScore,
        recommendedThreat: b.recommendedDirectorThreat,
      };
    })
    .sort((a, b) => a.budgetScore - b.budgetScore || a.partyIndex - b.partyIndex);

  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const rawList = clone.raiders as Array<Record<string, unknown>>;
  let tunedPartyCount = 0;

  for (let rank = 0; rank < ranked.length; rank++) {
    const item = ranked[rank]!;
    const rawParty = rawList[item.partyIndex];
    if (!isRecord(rawParty)) continue;

    const dir = isRecord(rawParty.director) ? rawParty.director : {};
    const targetPresence = 2 + rank;
    const targetOreKg = 600 + rank * 600;
    const targetCooldownIcS = HEAVY_WAVE_MIN_COOLDOWN_S + rank * 7200;
    const targetThreat = item.recommendedThreat;

    const curPresence = Number(dir.presence_flights ?? -1);
    const curOreKg = Number(dir.ore_kg ?? -1);
    const curCooldownIcS = Number(dir.cooldown_ic_s ?? -1);
    const curThreat = Number(dir.threat ?? -1);

    if (
      curPresence !== targetPresence ||
      curOreKg !== targetOreKg ||
      curCooldownIcS !== targetCooldownIcS ||
      curThreat !== targetThreat
    ) {
      dir.presence_flights = targetPresence;
      dir.ore_kg = targetOreKg;
      dir.cooldown_ic_s = targetCooldownIcS;
      dir.threat = targetThreat;
      rawParty.director = dir;
      tunedPartyCount += 1;
    }
  }

  return {
    doc: tunedPartyCount > 0 ? (clone as JsonValue) : doc,
    tunedPartyCount,
  };
}

// =========================================================================
// Unified Encounter Suite Readiness Scorecard & 1-Click 3-Mode Healer
// (`field/raiders.json`, `proving/scenarios.json`, `space/picket_cast.json`)
// (PR 209 / Engine #91)
// =========================================================================

export type EncounterSuiteKind = "raiders_table" | "proving_scenarios" | "picket_cast" | "unknown";
export type EncounterSuiteReadinessGrade = "A" | "B" | "C" | "D" | "F";

export type EncounterSuiteReadinessFindingCode =
  | EncounterAuditFindingCode
  | RaiderCampaignFindingCode
  | "EMPTY_RAIDER_TABLE"
  | "MISSING_CHASSIS_TABLE"
  | "MISSING_SKIRMISH_SCENARIO"
  | "MISSING_HOLD_SCENARIO"
  | "MISSING_PICKET_CORVETTE"
  | "MISSING_PICKET_RAIDER"
  | "MISSING_PICKET_DRONE";

export interface EncounterSuiteReadinessFinding {
  severity: "error" | "warning";
  code: EncounterSuiteReadinessFindingCode;
  subject: string;
  message: string;
}

export interface EncounterSuiteReadinessReport {
  suiteKind: EncounterSuiteKind;
  itemCount: number;
  auditErrorCount: number;
  auditWarningCount: number;
  campaignCurveScore: number;
  picketEngagementVerdict: string;
  coveredModes: string[];
  missingModes: string[];
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: EncounterSuiteReadinessGrade;
  readyForRelease: boolean;
  findings: EncounterSuiteReadinessFinding[];
}

export interface EncounterSuiteHealResult {
  doc: JsonValue;
  changed: boolean;
  repairedSchemaFields: number;
  tunedCampaignParties: number;
  synthesizedItems: number;
  alignedVectorsAndDigests: number;
  totalActions: number;
  beforeReadiness: EncounterSuiteReadinessReport;
  afterReadiness: EncounterSuiteReadinessReport;
}

const CANONICAL_PROVING_MODES = ["skirmish", "hold"] as const;

function encounterSuiteGrade(score: number): EncounterSuiteReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function isPicketDigestAutoFixable(
  doc: JsonValue | null,
  subject: string,
  doctrineSources?: Readonly<Record<string, string>>,
): boolean {
  if (!isRecord(doc)) return false;
  const node = doc[subject];
  if (!isRecord(node)) return true;
  const docName = typeof node.doctrine === "string" ? node.doctrine.trim() : "";
  if (doctrineSources && docName && docName in doctrineSources) return true;
  const rawSha = typeof node.doctrine_sha256 === "string" ? node.doctrine_sha256.trim() : "";
  return HEX64_ANYCASE_RE.test(rawSha);
}

/**
 * Unified release-readiness scorecard spanning all 3 TacSim encounter formats:
 * - `raiders_table`: cross-pack audit + multi-wave campaign escalation curve
 * - `proving_scenarios`: schema/symmetry audit + chassis table + skirmish/hold mode coverage
 * - `picket_cast`: actor presence + doctrine SHA-256 + orbital intercept kinematic envelope
 */
export function analyzeEncounterSuiteReadiness(
  doc: JsonValue | null,
  suiteKind: EncounterSuiteKind,
  catalog: CatalogData | null = null,
  doctrineSources?: Readonly<Record<string, string>>,
): EncounterSuiteReadinessReport {
  const findings: EncounterSuiteReadinessFinding[] = [];
  let itemCount = 0;
  let auditErrorCount = 0;
  let auditWarningCount = 0;
  let campaignCurveScore = 100;
  let picketEngagementVerdict = "";
  const coveredModes: string[] = [];
  const missingModes: string[] = [];
  let penalty = 0;
  let autoFixableCount = 0;

  if (suiteKind === "raiders_table") {
    const rep = analyzeRaidersDoc(doc);
    const audit = auditRaidersEncounter(doc, catalog);
    const curve = analyzeRaiderCampaignCurve(doc, catalog);
    itemCount = rep.parties.length;
    auditErrorCount = audit.errorCount;
    auditWarningCount = audit.warningCount;
    campaignCurveScore = curve.campaignCurveScore;

    for (const f of audit.findings) {
      findings.push(f);
      penalty += f.severity === "error" ? 16 : 7;
      autoFixableCount++;
    }
    if (rep.parties.length === 0) {
      findings.push({
        severity: "error",
        code: "EMPTY_RAIDER_TABLE",
        subject: "raiders",
        message: "Raiders table has no frontier raider parties authored.",
      });
      penalty += 40;
      autoFixableCount++;
    }
    for (const cf of curve.findings) {
      findings.push({
        severity: cf.severity,
        code: cf.code,
        subject: cf.partyId,
        message: cf.message,
      });
      penalty += cf.severity === "error" ? 18 : 8;
      if (cf.code !== "DIFFICULTY_SPIKE") {
        autoFixableCount++;
      }
    }
  } else if (suiteKind === "proving_scenarios") {
    const rep = analyzeProvingScenarios(doc);
    const audit = auditProvingScenarios(doc, catalog);
    itemCount = rep.scenarios.length;
    auditErrorCount = audit.errorCount;
    auditWarningCount = audit.warningCount;

    for (const f of audit.findings) {
      findings.push(f);
      penalty += f.severity === "error" ? 16 : 7;
      autoFixableCount++;
    }
    if (!isRecord(doc) || !isRecord(doc.chassis)) {
      findings.push({
        severity: "error",
        code: "MISSING_CHASSIS_TABLE",
        subject: "chassis",
        message: "Proving scenarios pack is missing the I/II/III chassis table.",
      });
      penalty += 20;
      autoFixableCount++;
    }
    const modeSeen = new Set<string>();
    for (const sc of rep.scenarios) {
      if (sc.mode === "skirmish" || sc.mode === "hold") modeSeen.add(sc.mode);
    }
    for (const m of CANONICAL_PROVING_MODES) {
      if (modeSeen.has(m)) {
        coveredModes.push(m);
      } else if (rep.scenarios.length > 0) {
        missingModes.push(m);
        findings.push({
          severity: "warning",
          code: m === "skirmish" ? "MISSING_SKIRMISH_SCENARIO" : "MISSING_HOLD_SCENARIO",
          subject: "scenarios",
          message: `Proving scenarios pack has no "${m}" mode scenario authored.`,
        });
        penalty += 8;
        autoFixableCount++;
      }
    }
  } else if (suiteKind === "picket_cast") {
    const rep = analyzePicketCast(doc);
    const audit = auditPicketCast(doc, catalog, doctrineSources);
    const sim = simulatePicketEngagement(doc, "raider");
    itemCount = rep.actors.length;
    auditErrorCount = audit.errorCount;
    auditWarningCount = audit.warningCount;
    picketEngagementVerdict = sim.verdict;

    if (!isRecord(doc) || !isRecord(doc.corvette)) {
      findings.push({
        severity: "error",
        code: "MISSING_PICKET_CORVETTE",
        subject: "corvette",
        message: "Picket cast is missing the required corvette defender actor.",
      });
      penalty += 25;
      autoFixableCount++;
    }
    if (!isRecord(doc) || !isRecord(doc.raider)) {
      findings.push({
        severity: "error",
        code: "MISSING_PICKET_RAIDER",
        subject: "raider",
        message: "Picket cast is missing the required raider attacker actor.",
      });
      penalty += 25;
      autoFixableCount++;
    }
    if (!isRecord(doc) || !isRecord(doc.drone)) {
      findings.push({
        severity: "warning",
        code: "MISSING_PICKET_DRONE",
        subject: "drone",
        message: "Picket cast is missing the drone doctrine anchor.",
      });
      penalty += 10;
      autoFixableCount++;
    }
    for (const f of audit.findings) {
      findings.push(f);
      penalty += f.severity === "error" ? 16 : 8;
      if (f.code === "INVALID_DOCTRINE_SHA256") {
        if (isPicketDigestAutoFixable(doc, f.subject, doctrineSources)) {
          autoFixableCount++;
        }
      } else {
        autoFixableCount++;
      }
    }
  }

  const totalErrors = findings.filter((f) => f.severity === "error").length;
  const totalWarnings = findings.filter((f) => f.severity === "warning").length;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const grade = encounterSuiteGrade(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 85;

  return {
    suiteKind,
    itemCount,
    auditErrorCount,
    auditWarningCount,
    campaignCurveScore,
    picketEngagementVerdict,
    coveredModes,
    missingModes,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
  };
}

/**
 * 1-Click 3-Mode Encounter Suite Healer across `raiders_table`, `proving_scenarios`,
 * and `picket_cast`: repairs schema/cross-pack issues, synthesizes missing waves/modes/actors,
 * auto-tunes raider campaign escalation gates, and aligns picket intercept vectors & digests.
 */
export function healEncounterSuite(
  doc: JsonValue,
  suiteKind: EncounterSuiteKind,
  catalog: CatalogData | null = null,
  doctrineSources?: Readonly<Record<string, string>>,
): EncounterSuiteHealResult {
  const beforeReadiness = analyzeEncounterSuiteReadiness(doc, suiteKind, catalog, doctrineSources);
  if (beforeReadiness.autoFixableCount === 0 || suiteKind === "unknown") {
    return {
      doc: JSON.parse(JSON.stringify(doc)) as JsonValue,
      changed: false,
      repairedSchemaFields: 0,
      tunedCampaignParties: 0,
      synthesizedItems: 0,
      alignedVectorsAndDigests: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
    };
  }

  let workingDoc: JsonValue = isRecord(doc)
    ? (JSON.parse(JSON.stringify(doc)) as JsonValue)
    : ({} as JsonValue);
  let repairedSchemaFields = 0;
  let tunedCampaignParties = 0;
  let synthesizedItems = 0;
  let alignedVectorsAndDigests = 0;

  const knownPortIds = new Set((catalog?.ports ?? []).map((p) => p.id));
  const knownUnits = catalog?.units ?? [];
  const knownUnitIds = new Set(knownUnits.map((u) => u.unit_id));
  const defaultPortId = catalog?.ports?.[0]?.id || "ahuna_port";
  const defaultGroundUnit =
    knownUnitIds.size === 0 || knownUnitIds.has("tacsim.unit.line_tank")
      ? "tacsim.unit.line_tank"
      : (knownUnits.find((u) => !u.is_ship)?.unit_id ?? knownUnits[0]!.unit_id);
  const defaultHeavyUnit =
    knownUnitIds.size === 0 || knownUnitIds.has("tacsim.unit.heavy_mk1")
      ? "tacsim.unit.heavy_mk1"
      : defaultGroundUnit;
  const defaultCarrierUnit =
    knownUnitIds.size === 0 || knownUnitIds.has("tacsim.unit.dray")
      ? "tacsim.unit.dray"
      : (knownUnits.find((u) => u.is_ship)?.unit_id ?? knownUnits[0]!.unit_id);
  const defaultCorvetteUnit =
    knownUnitIds.size === 0 || knownUnitIds.has("tacsim.unit.corvette")
      ? "tacsim.unit.corvette"
      : defaultCarrierUnit;
  const defaultRaiderShipUnit =
    knownUnitIds.size === 0 || knownUnitIds.has("tacsim.unit.raider_heavy")
      ? "tacsim.unit.raider_heavy"
      : defaultCorvetteUnit;

  if (suiteKind === "raiders_table") {
    const root = workingDoc as Record<string, unknown>;
    if (!Array.isArray(root.raiders)) root.raiders = [];
    if ((root.raiders as unknown[]).length === 0) {
      const added = addRaiderWaveFromPreset(workingDoc, "scout_probe", catalog);
      workingDoc = added.doc;
      synthesizedItems++;
    }

    const rRoot = workingDoc as Record<string, unknown>;
    const raiders = rRoot.raiders as Array<Record<string, unknown>>;
    for (let i = 0; i < raiders.length; i++) {
      const party = raiders[i];
      if (!isRecord(party)) continue;
      const site = typeof party.site === "string" ? party.site.trim() : "";
      if (!site || (knownPortIds.size > 0 && !knownPortIds.has(site))) {
        party.site = defaultPortId;
        repairedSchemaFields++;
      }
      const carrier = isRecord(party.carrier) ? party.carrier : {};
      party.carrier = carrier;
      const cUnit = typeof carrier.unit === "string" ? carrier.unit.trim() : "";
      if (!cUnit || (knownUnitIds.size > 0 && !knownUnitIds.has(cUnit))) {
        carrier.unit = defaultCarrierUnit;
        repairedSchemaFields++;
      }
      if (!Array.isArray(party.units)) party.units = [];
      const units = party.units as Array<Record<string, unknown>>;
      if (units.length === 0) {
        units.push({ unit: defaultGroundUnit, name: "Raider One", heading_mdeg: 90000 });
        repairedSchemaFields++;
      } else if (units.length > 22) {
        party.units = units.slice(0, 22);
        repairedSchemaFields++;
      }
      for (const u of party.units as Array<Record<string, unknown>>) {
        if (!isRecord(u)) continue;
        const uid = typeof u.unit === "string" ? u.unit.trim() : "";
        if (!uid || (knownUnitIds.size > 0 && !knownUnitIds.has(uid))) {
          u.unit = defaultGroundUnit;
          repairedSchemaFields++;
        }
      }
    }

    const repRes = repairRaidersEncounter(workingDoc);
    if (repRes.fixedCount > 0) {
      workingDoc = repRes.doc;
      repairedSchemaFields += repRes.fixedCount;
    }

    const curve = analyzeRaiderCampaignCurve(workingDoc, catalog);
    if (curve.invertedGateCount > 0 || curve.cooldownWarningCount > 0 || curve.duplicateGateCount > 0) {
      const tuned = autoTuneRaiderEscalation(workingDoc, catalog);
      if (tuned.tunedPartyCount > 0) {
        workingDoc = tuned.doc;
        tunedCampaignParties += tuned.tunedPartyCount;
      }
    }
  } else if (suiteKind === "proving_scenarios") {
    const root = workingDoc as Record<string, unknown>;
    if (!Array.isArray(root.scenarios)) root.scenarios = [];
    if (!isRecord(root.chassis)) {
      root.chassis = {
        I: defaultGroundUnit,
        II: defaultGroundUnit,
        III: defaultHeavyUnit,
      };
      repairedSchemaFields++;
    } else if (knownUnitIds.size > 0) {
      const ch = root.chassis as Record<string, unknown>;
      for (const tier of ["I", "II", "III"] as const) {
        const uid = typeof ch[tier] === "string" ? ch[tier].trim() : "";
        if (uid && !knownUnitIds.has(uid)) {
          ch[tier] = tier === "III" ? defaultHeavyUnit : defaultGroundUnit;
          repairedSchemaFields++;
        }
      }
    }

    const repRes = repairProvingScenarios(workingDoc);
    if (repRes.fixedCount > 0) {
      workingDoc = repRes.doc;
      repairedSchemaFields += repRes.fixedCount;
    }

    const midRep = analyzeProvingScenarios(workingDoc);
    if (midRep.scenarios.length === 0) {
      workingDoc = addProvingScenarioFromPreset(workingDoc, "line_abreast").doc;
      workingDoc = addProvingScenarioFromPreset(workingDoc, "ridge_hold").doc;
      synthesizedItems += 2;
    } else {
      const hasSkirmish = midRep.scenarios.some((s) => s.mode === "skirmish");
      const hasHold = midRep.scenarios.some((s) => s.mode === "hold");
      if (!hasSkirmish) {
        workingDoc = addProvingScenarioFromPreset(workingDoc, "line_abreast").doc;
        synthesizedItems++;
      }
      if (!hasHold) {
        workingDoc = addProvingScenarioFromPreset(workingDoc, "ridge_hold").doc;
        synthesizedItems++;
      }
    }
  } else if (suiteKind === "picket_cast") {
    const root = workingDoc as Record<string, unknown>;
    if (!isRecord(root.corvette)) {
      root.corvette = {
        commander: "Customs Picket Commander",
        organization: "Republic Customs",
        hull_name: "Republic Customs Corvette",
        unit: defaultCorvetteUnit,
        overlay: defaultCorvetteUnit,
        doctrine: "kirkwood_picket",
        doctrine_sha256: "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e",
        pos_m: [-6000, 400, 0],
        vel_mmps: [13800, 0, 0],
      };
      synthesizedItems++;
    }
    if (!isRecord(root.raider)) {
      root.raider = {
        commander: "Kaelen Vane",
        organization: "Kirkwood Corsairs",
        hull_name: "Belt Raider",
        unit: defaultRaiderShipUnit,
        overlay: defaultRaiderShipUnit,
        doctrine: "belt_raider",
        doctrine_sha256: "47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4",
        pos_m: [120000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      };
      synthesizedItems++;
    }
    if (!isRecord(root.drone)) {
      root.drone = {
        doctrine: "drone_mining",
        doctrine_sha256: "f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04",
      };
      synthesizedItems++;
    }

    if (knownUnitIds.size > 0) {
      for (const key of ["corvette", "raider", "interdictor"] as const) {
        const actor = root[key];
        if (!isRecord(actor)) continue;
        const uid = typeof actor.unit === "string" ? actor.unit.trim() : "";
        if (!uid || !knownUnitIds.has(uid)) {
          actor.unit = key === "raider" ? defaultRaiderShipUnit : defaultCorvetteUnit;
          repairedSchemaFields++;
        }
      }
    }

    // Only align vectors/digests if an intercept or digest issue actually exists
    const midAudit = auditPicketCast(workingDoc, catalog, doctrineSources);
    const needsAlign = midAudit.findings.some(
      (f) =>
        f.code === "DIVERGING_INTERCEPT_VECTOR" ||
        f.code === "WIDE_MISS_CPA" ||
        f.code === "STALE_DOCTRINE_SHA256" ||
        (f.code === "INVALID_DOCTRINE_SHA256" &&
          isPicketDigestAutoFixable(workingDoc, f.subject, doctrineSources)),
    );
    if (needsAlign) {
      const aligned = alignPicketInterceptVector(workingDoc, doctrineSources);
      if (aligned.fixedCount > 0) {
        workingDoc = aligned.doc;
        alignedVectorsAndDigests += aligned.fixedCount;
      }
    }
  }

  const afterReadiness = analyzeEncounterSuiteReadiness(workingDoc, suiteKind, catalog, doctrineSources);
  const totalActions =
    repairedSchemaFields + tunedCampaignParties + synthesizedItems + alignedVectorsAndDigests;

  return {
    doc: workingDoc,
    changed: totalActions > 0,
    repairedSchemaFields,
    tunedCampaignParties,
    synthesizedItems,
    alignedVectorsAndDigests,
    totalActions,
    beforeReadiness,
    afterReadiness,
  };
}

// =========================================================================
// Multi-Pack Frontier Encounter Portfolio & Escalation Diversity Matrix
// (PR 265 / Engine #147)
// =========================================================================

export type EncounterCatalogPillar =
  | "raiders_table"
  | "proving_scenarios"
  | "picket_cast";

export type EncounterCatalogFindingCode =
  | "EMPTY_ENCOUNTER_PORTFOLIO"
  | "ENCOUNTER_PACK_NOT_READY"
  | "DUPLICATE_RAIDER_PARTY_ID"
  | "DUPLICATE_SCENARIO_NAME"
  | "MISSING_ENCOUNTER_PILLAR"
  | "NARROW_RAIDER_DIFFICULTY_BAND"
  | "NARROW_OPFOR_HULL_ROSTER";

export interface EncounterCatalogPackInput {
  packId: string;
  doc: JsonValue;
  suiteKind?: EncounterSuiteKind;
}

export interface EncounterCatalogFinding {
  severity: "error" | "warning";
  code: EncounterCatalogFindingCode;
  targetId: string;
  message: string;
}

export interface EncounterCatalogPackEntry {
  packId: string;
  suiteKind: EncounterCatalogPillar;
  itemCount: number;
  distinctHullCount: number;
  readinessScore: number;
  grade: EncounterSuiteReadinessGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
}

export interface EncounterCatalogMatrixReport {
  totalPacks: number;
  readyPackCount: number;
  blockedPackCount: number;
  totalRaiderParties: number;
  totalProvingScenarios: number;
  totalPicketActors: number;
  kindCounts: Record<EncounterCatalogPillar, number>;
  coveredKinds: EncounterCatalogPillar[];
  missingKinds: EncounterCatalogPillar[];
  distinctSites: string[];
  distinctUnitHulls: string[];
  distinctDifficultyTiers: RaiderDifficultyTier[];
  distinctProvingModes: string[];
  distinctDoctrines: string[];
  averageReadinessScore: number;
  errorCount: number;
  warningCount: number;
  portfolioScore: number;
  grade: EncounterSuiteReadinessGrade;
  packs: EncounterCatalogPackEntry[];
  findings: EncounterCatalogFinding[];
  summary: string;
  markdownReport: string;
}

const ALL_ENCOUNTER_PILLARS: readonly EncounterCatalogPillar[] = [
  "raiders_table",
  "proving_scenarios",
  "picket_cast",
];

const DIFFICULTY_TIER_ORDER: readonly RaiderDifficultyTier[] = [
  "low",
  "moderate",
  "high",
  "extreme",
];

function cmpOrdinalEncounter(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** Detects whether a JSON document is a raiders, proving scenarios, or picket cast pack. */
export function detectEncounterSuiteKind(
  doc: JsonValue | null | undefined,
): EncounterSuiteKind {
  if (!isRecord(doc)) return "unknown";
  if (Array.isArray(doc.raiders)) return "raiders_table";
  if (Array.isArray(doc.scenarios)) return "proving_scenarios";
  if (!isRecord(doc.entries) && (isRecord(doc.corvette) || isRecord(doc.raider))) {
    return "picket_cast";
  }
  return "unknown";
}

function pillarDisplayLabel(kind: EncounterCatalogPillar): string {
  if (kind === "raiders_table") return "Frontier Raiders";
  if (kind === "proving_scenarios") return "Proving Scenarios";
  return "Space Picket Cast";
}

/**
 * Audits a multi-pack portfolio of encounter files (`field/raiders.json`,
 * `proving/scenarios.json`, `space/picket_cast.json`) across pillar coverage,
 * escalation difficulty tiers, unit hull variety, cross-pack ID collisions,
 * and per-pack release readiness.
 */
export function auditEncounterCatalogMatrix(
  inputs: readonly EncounterCatalogPackInput[],
  catalog?: CatalogData | null,
): EncounterCatalogMatrixReport {
  const packs: EncounterCatalogPackEntry[] = [];
  const kindCounts: Record<EncounterCatalogPillar, number> = {
    raiders_table: 0,
    proving_scenarios: 0,
    picket_cast: 0,
  };

  let totalRaiderParties = 0;
  let totalProvingScenarios = 0;
  let totalPicketActors = 0;

  const allSites = new Set<string>();
  const allHulls = new Set<string>();
  const seenDifficultyTiers = new Set<RaiderDifficultyTier>();
  const allProvingModes = new Set<string>();
  const allDoctrines = new Set<string>();

  const raiderIdOwners = new Map<string, string[]>();
  const scenarioNameOwners = new Map<string, string[]>();

  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !input.doc) continue;
    const rawKind =
      input.suiteKind === "raiders_table" ||
      input.suiteKind === "proving_scenarios" ||
      input.suiteKind === "picket_cast"
        ? input.suiteKind
        : detectEncounterSuiteKind(input.doc);
    if (rawKind === "unknown") continue;

    const suiteKind: EncounterCatalogPillar = rawKind;
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || `${suiteKind}_${i + 1}`;
    const readiness = analyzeEncounterSuiteReadiness(input.doc, suiteKind, catalog);
    const packHulls = new Set<string>();

    let itemCount = readiness.itemCount;
    if (suiteKind === "raiders_table") {
      const rep = analyzeRaidersDoc(input.doc);
      itemCount = rep.parties.length;
      totalRaiderParties += rep.parties.length;
      for (const p of rep.parties) {
        const pid = p.id.trim();
        if (pid) {
          const owners = raiderIdOwners.get(pid) ?? [];
          owners.push(packId);
          raiderIdOwners.set(pid, owners);
        }
        const site = p.site.trim().toLowerCase();
        if (site) allSites.add(site);
        const carrierU = p.carrierUnit.trim();
        if (carrierU) {
          packHulls.add(carrierU);
          allHulls.add(carrierU);
        }
        for (const u of p.units) {
          const uid = u.unit.trim();
          if (uid) {
            packHulls.add(uid);
            allHulls.add(uid);
          }
        }
        const budget = evaluateRaiderPartyBudget(p, catalog);
        seenDifficultyTiers.add(budget.difficultyTier);
      }
    } else if (suiteKind === "proving_scenarios") {
      const rep = analyzeProvingScenarios(input.doc);
      itemCount = rep.scenarios.length;
      totalProvingScenarios += rep.scenarios.length;
      for (const s of rep.scenarios) {
        const sName = s.name.trim();
        if (sName) {
          const owners = scenarioNameOwners.get(sName) ?? [];
          owners.push(packId);
          scenarioNameOwners.set(sName, owners);
        }
        const mode = s.mode.trim();
        if (mode) allProvingModes.add(mode);
      }
      if (isRecord(input.doc) && isRecord(input.doc.chassis)) {
        const ch = input.doc.chassis;
        for (const tier of ["I", "II", "III"] as const) {
          const uid = typeof ch[tier] === "string" ? ch[tier].trim() : "";
          if (uid) {
            packHulls.add(uid);
            allHulls.add(uid);
          }
        }
      }
    } else if (suiteKind === "picket_cast") {
      const rep = analyzePicketCast(input.doc);
      itemCount = rep.actors.length;
      totalPicketActors += rep.actors.length;
      if (isRecord(input.doc)) {
        for (const key of ["corvette", "raider", "interdictor"] as const) {
          const actor = input.doc[key];
          if (!isRecord(actor)) continue;
          const uid = typeof actor.unit === "string" ? actor.unit.trim() : "";
          if (uid) {
            packHulls.add(uid);
            allHulls.add(uid);
          }
          const docName = typeof actor.doctrine === "string" ? actor.doctrine.trim() : "";
          if (docName) allDoctrines.add(docName);
        }
        if (isRecord(input.doc.drone)) {
          const droneDoc =
            typeof input.doc.drone.doctrine === "string" ? input.doc.drone.doctrine.trim() : "";
          if (droneDoc) allDoctrines.add(droneDoc);
        }
      }
    }

    kindCounts[suiteKind] += 1;

    packs.push({
      packId,
      suiteKind,
      itemCount,
      distinctHullCount: packHulls.size,
      readinessScore: readiness.readinessScore,
      grade: readiness.grade,
      readyForRelease: readiness.readyForRelease,
      errorCount: readiness.totalErrors,
      warningCount: readiness.totalWarnings,
      autoFixableCount: readiness.autoFixableCount,
    });
  }

  // Sort weakest-first deterministically
  packs.sort(
    (a, b) =>
      a.readinessScore - b.readinessScore ||
      b.errorCount - a.errorCount ||
      cmpOrdinalEncounter(a.suiteKind, b.suiteKind) ||
      cmpOrdinalEncounter(a.packId, b.packId),
  );

  const coveredKinds = ALL_ENCOUNTER_PILLARS.filter((k) => kindCounts[k] > 0);
  const missingKinds = ALL_ENCOUNTER_PILLARS.filter((k) => kindCounts[k] === 0);
  const distinctSites = Array.from(allSites).sort(cmpOrdinalEncounter);
  const distinctUnitHulls = Array.from(allHulls).sort(cmpOrdinalEncounter);
  const distinctDifficultyTiers = DIFFICULTY_TIER_ORDER.filter((t) =>
    seenDifficultyTiers.has(t),
  );
  const distinctProvingModes = Array.from(allProvingModes).sort(cmpOrdinalEncounter);
  const distinctDoctrines = Array.from(allDoctrines).sort(cmpOrdinalEncounter);

  const findings: EncounterCatalogFinding[] = [];
  if (packs.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_ENCOUNTER_PORTFOLIO",
      targetId: "portfolio",
      message:
        "No valid encounter packs (raiders, proving scenarios, or picket casts) were supplied to audit.",
    });
  } else {
    for (const p of packs) {
      if (!p.readyForRelease) {
        findings.push({
          severity: "error",
          code: "ENCOUNTER_PACK_NOT_READY",
          targetId: p.packId,
          message: `Encounter pack '${p.packId}' (${p.suiteKind}) is not release-ready (Grade ${p.grade} ${p.readinessScore}%, ${p.errorCount}e/${p.warningCount}w).`,
        });
      }
    }

    const sortedRaiderIds = Array.from(raiderIdOwners.keys()).sort(cmpOrdinalEncounter);
    for (const rid of sortedRaiderIds) {
      const owners = raiderIdOwners.get(rid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinalEncounter);
        findings.push({
          severity: "error",
          code: "DUPLICATE_RAIDER_PARTY_ID",
          targetId: rid,
          message: `Duplicate raider party '${rid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const sortedScenNames = Array.from(scenarioNameOwners.keys()).sort(cmpOrdinalEncounter);
    for (const sn of sortedScenNames) {
      const owners = scenarioNameOwners.get(sn)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinalEncounter);
        findings.push({
          severity: "warning",
          code: "DUPLICATE_SCENARIO_NAME",
          targetId: sn,
          message: `Duplicate proving scenario '${sn}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    for (const mk of missingKinds) {
      findings.push({
        severity: "warning",
        code: "MISSING_ENCOUNTER_PILLAR",
        targetId: mk,
        message: `Encounter portfolio has zero '${mk}' pack(s); author all 3 encounter pillars (raiders, proving scenarios, picket cast).`,
      });
    }

    if (totalRaiderParties >= 2 && distinctDifficultyTiers.length < 2) {
      const tierTxt =
        distinctDifficultyTiers.length > 0 ? distinctDifficultyTiers.join(", ") : "none";
      findings.push({
        severity: "warning",
        code: "NARROW_RAIDER_DIFFICULTY_BAND",
        targetId: "portfolio",
        message: `Raider parties cluster into only ${distinctDifficultyTiers.length} difficulty tier (${tierTxt}); spread encounters across low, moderate, and high/extreme threats.`,
      });
    }

    if (distinctUnitHulls.length < 3) {
      findings.push({
        severity: "warning",
        code: "NARROW_OPFOR_HULL_ROSTER",
        targetId: "portfolio",
        message: `Encounter portfolio fields only ${distinctUnitHulls.length} distinct unit hull(s); mix ground armor, scouts, carriers, and space hulls.`,
      });
    }
  }

  let readyPackCount = 0;
  let sumReadiness = 0;
  for (const p of packs) {
    if (p.readyForRelease) readyPackCount += 1;
    sumReadiness += p.readinessScore;
  }

  const totalPacks = packs.length;
  const blockedPackCount = totalPacks - readyPackCount;
  const averageReadinessScore =
    totalPacks === 0 ? 0 : roundAwayFromZeroPicket(sumReadiness / totalPacks);
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const portfolioScore =
    totalPacks === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 6));
  const grade = encounterSuiteGrade(portfolioScore);

  const summary = `Encounter Portfolio Grade ${grade} (${portfolioScore}%) · ${totalPacks} pack(s) · ${readyPackCount}/${totalPacks} ready · ${coveredKinds.length}/3 pillars · ${totalRaiderParties} raider(s) · ${totalProvingScenarios} scenario(s) · ${totalPicketActors} picket(s) · ${distinctUnitHulls.length} hull(s) · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Frontier Encounter Portfolio & Escalation Diversity Matrix",
    "",
    `- **Score:** Grade ${grade} (${portfolioScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Portfolio:** ${totalPacks} pack(s) (${readyPackCount}/${totalPacks} release-ready) · avg readiness ${averageReadinessScore}%`,
    `- **Pillar Coverage:** ${coveredKinds.length}/3 (${coveredKinds.length > 0 ? coveredKinds.join(", ") : "none"})`,
    `- **Force Footprint:** ${totalRaiderParties} raider party(ies) · ${totalProvingScenarios} proving scenario(s) · ${totalPicketActors} picket actor(s) · ${distinctUnitHulls.length} distinct hull(s)`,
    `- **Escalation & Modes:** difficulty tiers [${distinctDifficultyTiers.length > 0 ? distinctDifficultyTiers.join(", ") : "none"}] · proving modes [${distinctProvingModes.length > 0 ? distinctProvingModes.join(", ") : "none"}] · sites [${distinctSites.length > 0 ? distinctSites.join(", ") : "none"}]`,
    "",
    "### Pillar Coverage",
    "",
    "| Pillar | Key | Packs | Status |",
    "| :--- | :---: | :---: | :---: |",
  ];

  for (const pillar of ALL_ENCOUNTER_PILLARS) {
    const cnt = kindCounts[pillar];
    mdLines.push(
      `| ${pillarDisplayLabel(pillar)} | \`${pillar}\` | ${cnt} | ${cnt > 0 ? "Covered" : "Missing"} |`,
    );
  }

  if (packs.length > 0) {
    mdLines.push(
      "",
      "### Encounter Packs (Weakest First)",
      "",
      "| Pack | Pillar | Items | Hulls | Errors | Warnings | Readiness |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const p of packs) {
      mdLines.push(
        `| \`${p.packId}\` | ${p.suiteKind} | ${p.itemCount} | ${p.distinctHullCount} | ${p.errorCount} | ${p.warningCount} | ${p.grade} (${p.readinessScore}%) |`,
      );
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    totalPacks,
    readyPackCount,
    blockedPackCount,
    totalRaiderParties,
    totalProvingScenarios,
    totalPicketActors,
    kindCounts,
    coveredKinds,
    missingKinds,
    distinctSites,
    distinctUnitHulls,
    distinctDifficultyTiers,
    distinctProvingModes,
    distinctDoctrines,
    averageReadinessScore,
    errorCount,
    warningCount,
    portfolioScore,
    grade,
    packs,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
