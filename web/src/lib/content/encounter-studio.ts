// Visual Combat Scenarios (`proving/scenarios.json`), Frontier Raiders
// (`field/raiders.json`), and Space Picket Cast (`space/picket_cast.json`)
// Studio model, geometry/intercept calculators, validators, and patchers (PR 24).
import type { JsonValue } from "../proto";
import { mindScriptFileText, sha256HexUtf8 } from "./mind-envelope-studio";
import type { CatalogData } from "./store";

export const RAMP_REACH_CELLS = 4;
// Matches `crates/tacsim/src/minds/bulk/scenarios.rs:273-280`: non-empty red/blue deployments must have 6 cells.
export const PROVING_DEPLOYMENT_CELLS = 6;
// The runtime takes exactly these three (`minds/bulk/scenarios.rs`, `validate_scenarios_json`).
export const PROVING_SCENARIO_NAMES = ["duel", "muster", "hold"] as const;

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

/** A pin against the doctrine's text: "unchecked" when the text is not here to hash. */
export type PicketDigestState = "match" | "stale" | "unchecked" | "malformed";

/** Doctrine texts by name: `minds/<name>.rhai` as the workspace holds it. */
export type DoctrineSources = Readonly<Record<string, string>>;

export interface PicketActorSummary {
  key: "corvette" | "raider" | "interdictor";
  commander: string;
  organization: string;
  hullName: string;
  unit: string;
  overlay: string;
  doctrine: string;
  doctrineSha256: string;
  digestState: PicketDigestState;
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
  droneDigestState: PicketDigestState;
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

/** The server's limit on an organization's name, in UTF-8 bytes (`field/raiders.rs`). */
const MAX_ORGANIZATION_BYTES = 40;

function utf8Length(text: string): number {
  return new TextEncoder().encode(text).length;
}

/** The server takes an organization once in the table: the name as asked, or with a number. */
function uniqueOrganization(existing: Iterable<string>, desired: string): string {
  const seen = new Set(existing);
  if (!seen.has(desired)) return desired;
  const chars = Array.from(desired);
  for (let n = 2; ; n += 1) {
    while (utf8Length(`${chars.join("")} ${n}`) > MAX_ORGANIZATION_BYTES) chars.pop();
    const name = `${chars.join("").trimEnd()} ${n}`;
    if (!seen.has(name)) return name;
  }
}

function organizationsOf(list: readonly unknown[]): string[] {
  return list.flatMap((r) => (isRecord(r) && typeof r.organization === "string" ? [r.organization] : []));
}

/** Duplicate a frontier raider party with an ID and an organization of its own. */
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
  if (typeof copy.organization === "string") {
    copy.organization = uniqueOrganization(organizationsOf(list), copy.organization);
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

/**
 * Set a proving scenario's mode. The server fixes the set and its names (`PROVING_SCENARIO_NAMES`),
 * so nothing here adds, renames or removes one.
 */
export function updateProvingScenarioMode(
  doc: JsonValue,
  scenarioIndex: number,
  mode: "skirmish" | "hold",
): JsonValue {
  if (!isRecord(doc) || !Array.isArray(doc.scenarios)) return doc;
  if (!isRecord(doc.scenarios[scenarioIndex])) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  (clone.scenarios as Array<Record<string, unknown>>)[scenarioIndex]!.mode = mode;
  return clone as JsonValue;
}

/** What a pin says about the doctrine's text: the server compares the two at Check. */
export function picketDigestState(
  doctrine: string,
  sha256: string,
  doctrineSources?: DoctrineSources,
): PicketDigestState {
  if (!HEX64_RE.test(sha256)) return "malformed";
  const source = doctrineSources?.[doctrine];
  if (typeof source !== "string") return "unchecked";
  return sha256HexUtf8(mindScriptFileText(source)) === sha256 ? "match" : "stale";
}

/** The doctrine texts among a workspace's documents, by doctrine name. */
export function doctrineSourcesOf(docs: Iterable<JsonValue | null>): Record<string, string> {
  const sources: Record<string, string> = {};
  for (const doc of docs) {
    if (!isRecord(doc) || doc.kind !== "mind_script" || typeof doc.source !== "string") continue;
    const name = /^minds\/(.+)\.rhai$/.exec(String(doc.repo_path ?? ""))?.[1];
    if (name) sources[name] = doc.source;
  }
  return sources;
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

/** Analyze `space/picket_cast.json`: each doctrine pin's state and the orbital closest approach. */
export function analyzePicketCast(
  doc: JsonValue | null,
  doctrineSources?: DoctrineSources,
): PicketCastReport {
  if (!isRecord(doc)) {
    return {
      actors: [],
      droneDoctrine: "",
      droneSha256: "",
      droneDigestState: "malformed",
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
    const digestState = picketDigestState(String(raw.doctrine ?? ""), sha, doctrineSources);
    if (digestState === "malformed") {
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
      digestState,
      posM,
      velMmps,
      speedMs,
    });
  }

  const drone = isRecord(doc.drone) ? doc.drone : {};
  const droneDoctrine = String(drone.doctrine ?? "");
  const droneSha256 = String(drone.doctrine_sha256 ?? "");
  const droneDigestState = picketDigestState(droneDoctrine, droneSha256, doctrineSources);
  if (droneDigestState === "malformed") {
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
    droneDigestState,
    intercept,
    interdictorIntercept,
    warnings,
  };
}

/**
 * Update fields on a space picket actor inside `space/picket_cast.json`. A new doctrine takes the
 * digest of its text when `doctrineSources` has it.
 */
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
  doctrineSources?: DoctrineSources,
): JsonValue {
  if (!isRecord(doc) || !isRecord(doc[actorKey])) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const actor = clone[actorKey] as Record<string, unknown>;
  Object.assign(actor, patch);
  const source = patch.doctrine === undefined ? undefined : doctrineSources?.[patch.doctrine];
  if (typeof source === "string") actor.doctrine_sha256 = sha256HexUtf8(mindScriptFileText(source));
  return clone as JsonValue;
}

export type EncounterAuditFindingCode =
  | "INVALID_RAIDER_SCHEMA"
  | "DUPLICATE_RAIDER_ID"
  | "MISSING_RAIDER_NAME"
  | "LONG_RAIDER_ORGANIZATION"
  | "DUPLICATE_RAIDER_ORGANIZATION"
  | "INVALID_HEADING"
  | "UNKNOWN_RAIDER_SITE"
  | "UNKNOWN_CARRIER_UNIT"
  | "UNKNOWN_RAIDER_UNIT"
  | "RAMP_OUT_OF_REACH"
  | "INVALID_RESOLVE"
  | "INVALID_THREAT"
  | "THREAT_EXCEEDS_HULLS"
  | "INVALID_COOLDOWN"
  | "INVALID_DIRECTOR_THRESHOLD"
  | "INVALID_UNIT_COUNT"
  | "INVALID_SCENARIOS_FORMAT"
  | "MISSING_GROUND_ARENA"
  | "MISSING_CHASSIS_TIER"
  | "INVALID_SCENARIO_SET"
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

  const rawParties = isRecord(doc) && Array.isArray(doc.raiders) ? doc.raiders : [];
  const seenIds = new Set<string>();
  const seenOrganizations = new Set<string>();
  for (const p of report.parties) {
    if (![p.leader, p.label, p.organization].every((name) => name.trim())) {
      findings.push({
        severity: "error",
        code: "MISSING_RAIDER_NAME",
        subject: p.id,
        message: `Raider "${p.id}" must name its leader, itself and its organization.`,
      });
    }
    if (utf8Length(p.organization) > MAX_ORGANIZATION_BYTES) {
      findings.push({
        severity: "error",
        code: "LONG_RAIDER_ORGANIZATION",
        subject: p.id,
        message: `Raider "${p.id}" organization is longer than ${MAX_ORGANIZATION_BYTES} bytes.`,
      });
    }
    if (p.organization.trim() && seenOrganizations.has(p.organization)) {
      findings.push({
        severity: "error",
        code: "DUPLICATE_RAIDER_ORGANIZATION",
        subject: p.id,
        message: `Raider "${p.id}" has the organization of another raider, "${p.organization}".`,
      });
    }
    seenOrganizations.add(p.organization);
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
    if ([p.carrierHeadingMdeg, ...p.units.map((u) => u.headingMdeg)].some((h) => !headingOnTurn(h))) {
      findings.push({
        severity: "error",
        code: "INVALID_HEADING",
        subject: p.id,
        message: `Raider "${p.id}" has a heading outside 0..=359999 millidegrees.`,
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
    // A raider with no director is run by staff only, so it has no schedule to check.
    const raw = rawParties[p.index];
    if (!isRecord(raw) || !isRecord(raw.director)) continue;
    if (p.director.threat < 1) {
      findings.push({
        severity: "error",
        code: "INVALID_THREAT",
        subject: p.id,
        message: `Raider "${p.id}" director must send at least one hull (threat ${p.director.threat}).`,
      });
    } else if (p.director.threat > Math.max(1, p.units.length)) {
      findings.push({
        severity: "warning",
        code: "THREAT_EXCEEDS_HULLS",
        subject: p.id,
        message: `Raider "${p.id}" director threat (${p.director.threat}) is more than its ${p.units.length} hull(s).`,
      });
    }
    if (p.director.cooldownIcS < 0) {
      findings.push({
        severity: "error",
        code: "INVALID_COOLDOWN",
        subject: p.id,
        message: `Raider "${p.id}" director cooldown_ic_s (${p.director.cooldownIcS}) must not be negative.`,
      });
    }
    if (p.director.presenceFlights < 0 || p.director.oreKg < 0) {
      findings.push({
        severity: "error",
        code: "INVALID_DIRECTOR_THRESHOLD",
        subject: p.id,
        message: `Raider "${p.id}" director thresholds (presence_flights=${p.director.presenceFlights}, ore_kg=${p.director.oreKg}) must not be negative.`,
      });
    }
  }
  return finalizeEncounterAudit(findings);
}

function headingOnTurn(mdeg: number): boolean {
  return mdeg >= 0 && mdeg < 360000;
}

function wrapHeading(mdeg: number): number {
  return ((Math.round(mdeg || 0) % 360000) + 360000) % 360000;
}

/**
 * Repair the raider fields that the server refuses and that have one plain answer. What it takes, and
 * what only the author can decide (names, hulls, units, sites), stays as it is.
 */
export function repairRaidersEncounter(doc: JsonValue | null): { doc: JsonValue; fixedCount: number } {
  if (!isRecord(doc) || !Array.isArray(doc.raiders)) return { doc, fixedCount: 0 };
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const raiders = next.raiders as Array<Record<string, unknown>>;
  let fixedCount = 0;

  if (Number(next.schema ?? 0) !== 5) {
    next.schema = 5;
    fixedCount++;
  }

  const seenIds = new Set<string>();
  const seenOrganizations = new Set<string>();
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

    if (typeof r.organization === "string" && r.organization.trim()) {
      if (seenOrganizations.has(r.organization)) {
        r.organization = uniqueOrganization(organizationsOf(raiders), r.organization);
        fixedCount++;
      }
      seenOrganizations.add(r.organization as string);
    }

    if (isRecord(r.carrier)) {
      const carrier = r.carrier;
      const cCell = readPair(carrier.cell, [20, 0]);
      const rCell = readPair(carrier.ramp, [22, 0]);
      const dist = Math.max(Math.abs(rCell[0] - cCell[0]), Math.abs(rCell[1] - cCell[1]));
      if (dist < 1 || dist > RAMP_REACH_CELLS) {
        carrier.ramp = [cCell[0] + 3, cCell[1]];
        fixedCount++;
      }
      if (!headingOnTurn(Number(carrier.heading_mdeg ?? 0))) {
        carrier.heading_mdeg = wrapHeading(Number(carrier.heading_mdeg));
        fixedCount++;
      }
    }
    const units = Array.isArray(r.units) ? (r.units as unknown[]).filter(isRecord) : [];
    for (const u of units) {
      if (!headingOnTurn(Number(u.heading_mdeg ?? 0))) {
        u.heading_mdeg = wrapHeading(Number(u.heading_mdeg));
        fixedCount++;
      }
    }
    for (const crew of [r, ...units]) {
      const resolve = crew.resolve_permille;
      if (typeof resolve === "number" && (resolve < 0 || resolve > 1000)) {
        crew.resolve_permille = Math.max(0, Math.min(1000, Math.round(resolve)));
        fixedCount++;
      }
    }
    if (isRecord(r.director)) {
      for (const [key, least] of [
        ["threat", 1],
        ["cooldown_ic_s", 0],
        ["presence_flights", 0],
        ["ore_kg", 0],
      ] as const) {
        const value = r.director[key];
        if (typeof value === "number" && value < least) {
          r.director[key] = least;
          fixedCount++;
        }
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
  const names = rawScenarios.map((s) => (isRecord(s) ? String(s.name ?? "") : ""));
  if (
    names.length !== PROVING_SCENARIO_NAMES.length ||
    PROVING_SCENARIO_NAMES.some((name) => !names.includes(name))
  ) {
    findings.push({
      severity: "error",
      code: "INVALID_SCENARIO_SET",
      subject: "scenarios",
      message: `The server takes exactly three scenarios, named ${PROVING_SCENARIO_NAMES.join(", ")} (found ${names.join(", ") || "none"}).`,
    });
  }
  for (let i = 0; i < rawScenarios.length; i++) {
    const raw = rawScenarios[i];
    if (!isRecord(raw)) continue;
    const label = names[i]!.trim() || `scenario_${i}`;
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

/**
 * Repair the scenario fields that the server refuses: format, ground, chassis tiers, spaces round a mode,
 * and a side that has cells but not six. It never adds, renames or removes a scenario, and never moves a
 * cell. A mode that is not a known word stays as the author wrote it.
 */
export function repairProvingScenarios(doc: JsonValue | null): { doc: JsonValue; fixedCount: number } {
  if (!isRecord(doc)) return { doc, fixedCount: 0 };
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  let fixedCount = 0;

  if (Number(next.format ?? 0) !== 1) {
    next.format = 1;
    fixedCount++;
  }
  if (!String(next.ground ?? "").trim()) {
    next.ground = "tacsim.arena.proving_ground";
    fixedCount++;
  }
  if (!isRecord(next.chassis)) next.chassis = {};
  const chassis = next.chassis as Record<string, unknown>;
  for (const [tier, unit] of [
    ["I", "tacsim.unit.line_tank"],
    ["II", "tacsim.unit.line_tank"],
    ["III", "tacsim.unit.heavy_mk1"],
  ] as const) {
    if (!String(chassis[tier] ?? "").trim()) {
      chassis[tier] = unit;
      fixedCount++;
    }
  }

  for (const sc of Array.isArray(next.scenarios) ? (next.scenarios as unknown[]) : []) {
    if (!isRecord(sc)) continue;
    const mode = String(sc.mode ?? "").trim();
    if (mode !== sc.mode && (mode === "skirmish" || mode === "hold")) {
      sc.mode = mode;
      fixedCount++;
    }
    const cellsOf = (side: unknown): Array<[number, number]> =>
      Array.isArray(side) ? side.map((p) => readPair(p)) : [];
    const occupied = new Set([...cellsOf(sc.red), ...cellsOf(sc.blue)].map(([x, y]) => `${x},${y}`));
    for (const side of ["red", "blue"] as const) {
      const cells = cellsOf(sc[side]);
      if (cells.length === 0 || cells.length === PROVING_DEPLOYMENT_CELLS) continue;
      const [x, y] = cells[cells.length - 1]!;
      for (let step = 1; cells.length < PROVING_DEPLOYMENT_CELLS; step++) {
        cells.push(pickFreeCell(x, y + step, occupied));
      }
      sc[side] = cells.slice(0, PROVING_DEPLOYMENT_CELLS);
      fixedCount++;
    }
  }
  return { doc: fixedCount > 0 ? (next as JsonValue) : doc, fixedCount };
}

/** Cross-pack audit of `space/picket_cast.json` unit refs, 64-hex doctrine hashes, and orbital intercept closure. */
export function auditPicketCast(
  doc: JsonValue | null,
  catalog: CatalogData | null = null,
  doctrineSources?: DoctrineSources,
): EncounterAuditReport {
  const report = analyzePicketCast(doc, doctrineSources);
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
    if (a.digestState === "malformed") {
      findings.push({
        severity: "error",
        code: "INVALID_DOCTRINE_SHA256",
        subject: a.key,
        message: `Picket actor "${a.key}" doctrine_sha256 must be 64 lowercase hex characters.`,
      });
    } else if (a.digestState === "stale") {
      findings.push({
        severity: "error",
        code: "STALE_DOCTRINE_SHA256",
        subject: a.key,
        message: `Picket actor "${a.key}" pins a digest that is not that of "${a.doctrine}".`,
      });
    }
  }
  if (report.droneDigestState === "malformed") {
    findings.push({
      severity: "error",
      code: "INVALID_DOCTRINE_SHA256",
      subject: "drone",
      message: "Drone doctrine_sha256 must be 64 lowercase hex characters.",
    });
  } else if (report.droneDigestState === "stale") {
    findings.push({
      severity: "error",
      code: "STALE_DOCTRINE_SHA256",
      subject: "drone",
      message: `Drone pins a digest that is not that of "${report.droneDoctrine}".`,
    });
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

/**
 * Bring the doctrine pins up to date: the digest of the text where `doctrineSources` has it, else
 * lower case for a digest in capitals. Positions and velocities are the author's.
 */
export function repairPicketDigests(
  doc: JsonValue | null,
  doctrineSources?: DoctrineSources,
): { doc: JsonValue; fixedCount: number } {
  if (!isRecord(doc)) return { doc, fixedCount: 0 };
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  let fixedCount = 0;
  for (const key of ["corvette", "raider", "interdictor", "drone"] as const) {
    const node = next[key];
    if (!isRecord(node)) continue;
    const source = doctrineSources?.[String(node.doctrine ?? "")];
    const pinned = String(node.doctrine_sha256 ?? "");
    const trimmed = pinned.trim();
    const right =
      typeof source === "string"
        ? sha256HexUtf8(mindScriptFileText(source))
        : HEX64_ANYCASE_RE.test(trimmed)
          ? trimmed.toLowerCase()
          : pinned;
    if (right !== pinned) {
      node.doctrine_sha256 = right;
      fixedCount++;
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

/** Append a Schema-5 frontier raider wave preset, with an ID and an organization of its own. */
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
    organization: uniqueOrganization(organizationsOf(list), t.organization),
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

/** Apply an orbital engagement vector preset to `space/picket_cast.json`. */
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

function siteKey(site: string): string {
  return site.trim().toLowerCase();
}

/**
 * Analyze Frontier Raider progression in director unlock order (`presence_flights`, `ore_kg`,
 * `threat`), flagging inverted power gates, >2.2x difficulty spikes, cooldown starvation on heavy
 * waves, and duplicate director trigger gates. The director keeps one schedule a site, so only
 * raiders at the same site are compared. All of it is advice on design: the server takes any order.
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
      cmpOrdinalEncounter(siteKey(a.site), siteKey(b.site)) ||
      a.presenceFlights - b.presenceFlights ||
      a.oreKg - b.oreKg ||
      a.directorThreat - b.directorThreat ||
      a.partyIndex - b.partyIndex,
  );

  let minBudgetScore = orderedWaves[0]!.threatBudgetScore;
  let maxBudgetScore = orderedWaves[0]!.threatBudgetScore;
  let maxStepRatio = 1;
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

    const gateKey = `${siteKey(w.site)}|${w.presenceFlights}|${w.oreKg}`;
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

    const prev = orderedWaves[i - 1];
    if (prev && siteKey(prev.site) === siteKey(w.site)) {
      const ratio =
        prev.threatBudgetScore > 0
          ? roundAwayFromZeroPicket((w.threatBudgetScore / prev.threatBudgetScore) * 100) / 100
          : 1;
      w.stepRatio = ratio;
      if (ratio > maxStepRatio) maxStepRatio = ratio;

      if (w.threatBudgetScore < prev.threatBudgetScore) {
        invertedGateCount += 1;
        findings.push({
          // The server takes any order of threat. This is a matter of pacing.
          severity: "warning",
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

  const lesserCount = spikeCount + cooldownWarningCount + duplicateGateCount;
  const campaignCurveScore = Math.max(0, 100 - invertedGateCount * 22 - lesserCount * 10);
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

// =========================================================================
// Encounter Suite Advice Score, and the healer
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

/**
 * Advice score spanning all 3 TacSim encounter formats; only the server says that a file is ready:
 * - `raiders_table`: cross-pack audit + multi-wave campaign escalation curve
 * - `proving_scenarios`: schema/symmetry audit + chassis table + skirmish/hold mode coverage
 * - `picket_cast`: actor presence + doctrine SHA-256 + orbital intercept kinematic envelope
 */
export function analyzeEncounterSuiteReadiness(
  doc: JsonValue | null,
  suiteKind: EncounterSuiteKind,
  catalog: CatalogData | null = null,
  doctrineSources?: DoctrineSources,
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
    }
    if (rep.parties.length === 0) {
      findings.push({
        severity: "error",
        code: "EMPTY_RAIDER_TABLE",
        subject: "raiders",
        message: "Raiders table has no frontier raider parties authored.",
      });
      penalty += 40;
    }
    for (const cf of curve.findings) {
      findings.push({
        severity: cf.severity,
        code: cf.code,
        subject: cf.partyId,
        message: cf.message,
      });
      penalty += cf.severity === "error" ? 18 : 8;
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
    }
    if (!isRecord(doc) || !isRecord(doc.chassis)) {
      findings.push({
        severity: "error",
        code: "MISSING_CHASSIS_TABLE",
        subject: "chassis",
        message: "Proving scenarios pack is missing the I/II/III chassis table.",
      });
      penalty += 20;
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
    }
    if (!isRecord(doc) || !isRecord(doc.raider)) {
      findings.push({
        severity: "error",
        code: "MISSING_PICKET_RAIDER",
        subject: "raider",
        message: "Picket cast is missing the required raider attacker actor.",
      });
      penalty += 25;
    }
    if (!isRecord(doc) || !isRecord(doc.drone)) {
      findings.push({
        severity: "warning",
        code: "MISSING_PICKET_DRONE",
        subject: "drone",
        message: "Picket cast is missing the drone doctrine anchor.",
      });
      penalty += 10;
    }
    for (const f of audit.findings) {
      findings.push(f);
      penalty += f.severity === "error" ? 16 : 8;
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
    autoFixableCount: repairEncounterSuite(doc, suiteKind, doctrineSources).fixedCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
  };
}

function repairEncounterSuite(
  doc: JsonValue | null,
  suiteKind: EncounterSuiteKind,
  doctrineSources?: DoctrineSources,
): { doc: JsonValue; fixedCount: number } {
  if (suiteKind === "raiders_table") return repairRaidersEncounter(doc);
  if (suiteKind === "proving_scenarios") return repairProvingScenarios(doc);
  if (suiteKind === "picket_cast") return repairPicketDigests(doc, doctrineSources);
  return { doc, fixedCount: 0 };
}

/**
 * Heal an encounter file: only what the server refuses, and doctrine pins that are out of date
 * (53a B-196 to B-198). A file that the server takes comes back as it is.
 */
export function healEncounterSuite(
  doc: JsonValue,
  suiteKind: EncounterSuiteKind,
  catalog: CatalogData | null = null,
  doctrineSources?: DoctrineSources,
): EncounterSuiteHealResult {
  const healed = repairEncounterSuite(doc, suiteKind, doctrineSources);
  return {
    doc: healed.doc,
    changed: healed.fixedCount > 0,
    totalActions: healed.fixedCount,
    beforeReadiness: analyzeEncounterSuiteReadiness(doc, suiteKind, catalog, doctrineSources),
    afterReadiness: analyzeEncounterSuiteReadiness(healed.doc, suiteKind, catalog, doctrineSources),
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
  doctrineSources?: DoctrineSources,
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
    const readiness = analyzeEncounterSuiteReadiness(input.doc, suiteKind, catalog, doctrineSources);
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
          message: `Encounter pack '${p.packId}' (${p.suiteKind}) needs work (advice score ${p.readinessScore}%, ${p.errorCount}e/${p.warningCount}w).`,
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

  const summary = `Encounter portfolio advice score ${portfolioScore}% · ${totalPacks} pack(s) · ${readyPackCount}/${totalPacks} with no fault found · ${coveredKinds.length}/3 pillars · ${totalRaiderParties} raider(s) · ${totalProvingScenarios} scenario(s) · ${totalPicketActors} picket(s) · ${distinctUnitHulls.length} hull(s) · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Frontier Encounter Portfolio & Escalation Diversity Matrix",
    "",
    `- **Advice score:** ${portfolioScore}% — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Portfolio:** ${totalPacks} pack(s) (${readyPackCount}/${totalPacks} with no fault found) · average advice score ${averageReadinessScore}%`,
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
      "| Pack | Pillar | Items | Hulls | Errors | Warnings | Advice score |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const p of packs) {
      mdLines.push(
        `| \`${p.packId}\` | ${p.suiteKind} | ${p.itemCount} | ${p.distinctHullCount} | ${p.errorCount} | ${p.warningCount} | ${p.readinessScore}% |`,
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
