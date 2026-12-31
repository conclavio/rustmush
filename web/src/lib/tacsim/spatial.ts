// Spatial models, pack parsers, hysteresis containment, and shortest-path BFS
// exit resolvers for the Web 3D Station & Ship Interior viewport.
// Mirrors Unity's `ContentModels.cs`, `StationWorldController.cs`, and `ShipInteriorController.cs`.

import { exitCommand } from "../keys";
import type { RoomView } from "../proto";
import { plainText } from "../render";
import { recoverRigCommand } from "../stores/quests.svelte";
import { type BidHere, partyIn } from "./fullHold";
import { GO_TO_BAY, GO_TO_BRIDGE, type PadStep, type ShipRig } from "./pad";

export interface Vec2 {
  x: number;
  y: number;
}

export interface Vec3 {
  x: number;
  y: number;
  z: number;
}

export interface RectXZ {
  minX: number;
  maxX: number;
  minZ: number;
  maxZ: number;
}

export interface AtlasFloorDef {
  index: number;
  name: string;
  zOffsetM: number;
  heightM: number;
}

export interface AtlasRoomDef {
  entryId: string;
  name: string;
  shortDesc: string;
  desc: string;
  floorIndex: number;
  minX: number;
  minY: number;
  maxX: number;
  maxY: number;
  lighting: string;
  details: Record<string, string>;
}

export interface AtlasExitDef {
  entryId: string;
  fromRoom: string;
  toRoom: string;
  forwardLabel: string;
  forwardCommand: string;
  reverseLabel: string;
  reverseCommand: string;
  mode: string;
  locked: boolean;
  hidden: boolean;
  dzM: number;
  portalA: Vec3 | null;
  portalB: Vec3 | null;
}

export interface AtlasFeatureDef {
  entryId: string;
  featureKind: string;
  roomId: string;
  floorIndex: number;
  pointA: Vec2;
  pointB: Vec2;
  /** How far above the deck it starts. */
  bottomM: number;
  heightM: number;
  blocksMovement: boolean;
}

export interface AtlasNpcSeedDef {
  entryId: string;
  name: string;
  roomId: string;
  shortDesc: string;
  enabled: boolean;
  isMale: boolean;
}

export interface AtlasItemSeedDef {
  entryId: string;
  name: string;
  roomId: string;
  desc: string;
  isInterior: boolean;
}

export interface AtlasNeighborhoodPack {
  packId: string;
  name: string;
  floors: Map<number, AtlasFloorDef>;
  rooms: Map<string, AtlasRoomDef>;
  exits: AtlasExitDef[];
  features: AtlasFeatureDef[];
  seedNpcs: AtlasNpcSeedDef[];
  seedItems: AtlasItemSeedDef[];
}

export interface HorizontalDoorDef {
  floor: number;
  yWall: number;
  centerX: number;
  exit: AtlasExitDef;
}

export interface VerticalDoorDef {
  floor: number;
  xWall: number;
  centerY: number;
  exit: AtlasExitDef;
}

export interface ShipCompartmentDef {
  id: string;
  name: string;
  shortDesc: string;
  desc: string;
  localCenter: Vec3;
  localSize: Vec3;
  details: Record<string, string>;
}

export interface ShipExitPairDef {
  from: string;
  to: string;
  forwardLabel: string;
  forwardCommand: string;
  reverseLabel: string;
  reverseCommand: string;
  /** True ONLY for statically synthesized non-exit ship actions (`+tv/bay in` / `+tv/bay out`). */
  isStaticAction?: boolean;
}

export interface ShipUnitTemplate {
  unitId: string;
  label: string;
  compartments: Map<string, ShipCompartmentDef>;
  exits: ShipExitPairDef[];
  isFallback?: boolean;
}

export interface DockedHullSummary {
  id: string;
  name: string;
  mark: string;
  unit: string;
  captain: string;
  yours: boolean;
}

export interface CargoLine {
  good: string;
  label: string;
  qty: number;
  /** What one `@inv/move` can take: 0 for a part and for a sealed lot. */
  movableQty?: number;
  /** How much of `qty` is sold and has not left the hold yet. */
  handingOverQty?: number;
  unit: string;
  massKg: number;
  category?: string;
  stowage?: string;
  unitMassKg?: number;
  unitVolumeL?: number;
  volumeL?: number;
  referenceMinor?: number;
  note?: string;
  avgCostMinor?: number | null;
  avgCostText?: string | null;
  totalCostMinor?: number | null;
  totalCostText?: string | null;
  /** `purchased`, `mixed`, `mined` or `unknown`. With `unknown` the costs are null. */
  costSource?: string;
  isSupply?: boolean;
  /** The best bid of this port for it that the player may sell into. Null for none, and not there when nobody has said. */
  bidHere?: BidHere | null;
}

export interface StowageSnapshot {
  vaultId?: number | null;
  charterLocked?: boolean;
  /** Why the cargo cannot go into a locker, in the server's words. */
  staysAboard?: string | null;
  cargoKg: number;
  cargoMaxKg: number;
  cargoL: number;
  cargoMaxL: number;
  propellantKg: number;
  propellantMaxKg: number;
  provisionsCrewDays: number;
  provisionsMaxCrewDays: number;
  cargoLines: CargoLine[];
  supplyLines?: CargoLine[];
}

export interface SimulatorSlotInfo {
  index: number;
  team: string;
  pilotName: string;
  unit: string;
  seated: boolean;
}

export interface DecodedRoomAmbient {
  atlasPack: string | null;
  atlasEntry: string | null;
  atlasSurface: string | null;
  hasOccupantsManifest: boolean;
  playerIds: Set<string>;
  npcIds: Set<string>;
  thingIds: Set<string>;
  dormantNpcIds: Set<string>;
  tacsimMode: string | null;
  unit: string | null;
  roomTemplateId: string | null;
  hullId: string | null;
  hullName: string | null;
  mark: string | null;
  classWord: string | null;
  port: string | null;
  portEntry: string | null;
  docked: boolean;
  settledPad: boolean;
  /** The rigs of a ship that the player commands. Null of any other ship, and ashore. */
  rigs: ShipRig[] | null;
  ownHull: string | null;
  ownHullName: string | null;
  ownHullDockedHere: boolean;
  dockedCount: number;
  dockedHulls: DockedHullSummary[];
  stowage: StowageSnapshot | null;
  ownStowage: StowageSnapshot | null;
  simMatchState: string | null;
  simAiFill: number;
  simMyTeam: string | null;
  simMyUnit: string | null;
  simInPod: boolean;
  simSlots: SimulatorSlotInfo[];
  hasShipSim: boolean;
  shipSimRigName: string | null;
  shipSimMaxPods: number;
  shipSimRelayDelayS: number;
  shipSimLastDebrief: SimulatorDebriefSummary | null;
}

export interface SimulatorDebriefSummary {
  matchId: number;
  drillId: string;
  drillTitle: string;
  outcome: string;
  score: number;
  medal?: string | null;
  nextMedal?: string | null;
  nextMedalScore?: number | null;
  elapsedMs: number;
  kills: number;
  hits: number;
  shots: number;
  integrityPct: number;
  rank: number | null;
  isNewPb: boolean;
  previousBestScore: number | null;
  digest: string;
  relayDelayS: number;
  nextDrillId: string;
  nextDrillTitle: string;
  finishedAtS: number;
}

export function decodeShipSimDebrief(raw: unknown): SimulatorDebriefSummary | null {
  const obj = asObj(raw);
  if (!obj) return null;
  const drillId = asStr(obj["drill_id"]);
  if (!drillId) return null;
  const rawRank = obj["rank"];
  const rawPrev = obj["previous_best_score"];
  const rawMedal = asStr(obj["medal"]);
  const rawNextMedal = asStr(obj["next_medal"]);
  const rawNextMedalScore = obj["next_medal_score"];
  return {
    matchId: Math.trunc(asNum(obj["match_id"], 0)),
    drillId,
    drillTitle: asStr(obj["drill_title"], drillId),
    outcome: asStr(obj["outcome"], "complete"),
    score: Math.trunc(asNum(obj["score"], 0)),
    ...(rawMedal ? { medal: rawMedal } : {}),
    ...(rawNextMedal ? { nextMedal: rawNextMedal } : {}),
    ...(typeof rawNextMedalScore === "number" && Number.isFinite(rawNextMedalScore)
      ? { nextMedalScore: Math.trunc(rawNextMedalScore) }
      : {}),
    elapsedMs: Math.trunc(asNum(obj["elapsed_ms"], 0)),
    kills: Math.trunc(asNum(obj["kills"], 0)),
    hits: Math.trunc(asNum(obj["hits"], 0)),
    shots: Math.trunc(asNum(obj["shots"], 0)),
    integrityPct: Math.trunc(asNum(obj["integrity_pct"], 0)),
    rank: typeof rawRank === "number" && Number.isFinite(rawRank) ? Math.trunc(rawRank) : null,
    isNewPb: asBool(obj["is_new_pb"], false),
    previousBestScore:
      typeof rawPrev === "number" && Number.isFinite(rawPrev) ? Math.trunc(rawPrev) : null,
    digest: asStr(obj["digest"]),
    relayDelayS: Math.trunc(asNum(obj["relay_delay_s"], 0)),
    nextDrillId: asStr(obj["next_drill_id"]),
    nextDrillTitle: asStr(obj["next_drill_title"]),
    finishedAtS: Math.trunc(asNum(obj["finished_at_s"], 0)),
  };
}

export interface VisibleRoomActor {
  id: string;
  name: string;
  isNpc: boolean;
  isMale: boolean;
  shortDesc: string;
}

// Companionway stairwell cutouts in ship local X/Z so climbing between Passage (Y=0),
// Bridge (Y=+3.4m), and Cargo Hold (Y=-3.6m) has full head & capsule clearance.
export const BRIDGE_STAIRWELL_XZ: RectXZ = { minX: -2.45, maxX: -0.75, minZ: 2.15, maxZ: 6.20 };
export const HOLD_STAIRWELL_XZ: RectXZ = { minX: 0.75, maxX: 2.45, minZ: -0.10, maxZ: 3.50 };

function asObj(v: unknown): Record<string, unknown> | null {
  return typeof v === "object" && v !== null && !Array.isArray(v)
    ? (v as Record<string, unknown>)
    : null;
}

function asStr(v: unknown, fallback = ""): string {
  return typeof v === "string" ? v : fallback;
}

function asNum(v: unknown, fallback = 0): number {
  return typeof v === "number" && Number.isFinite(v) ? v : fallback;
}

function asBool(v: unknown, fallback = false): boolean {
  return typeof v === "boolean" ? v : fallback;
}

function asArr(v: unknown): unknown[] | null {
  return Array.isArray(v) ? v : null;
}

export function getFloorElevationY(pack: AtlasNeighborhoodPack, floorIdx: number): number {
  const f = pack.floors.get(floorIdx);
  if (f) return f.zOffsetM;
  return floorIdx === 0 ? 0 : floorIdx * 5.0;
}

export function getFloorHeight(pack: AtlasNeighborhoodPack, floorIdx: number): number {
  const f = pack.floors.get(floorIdx);
  return f ? f.heightM : 4.5;
}

/**
 * Right-handed Three.js atlas-to-world conversion (`East = +ax -> +X`, `North = +ay -> -Z`).
 * `originOffsetX = -center.x`, `originOffsetZ = -center.y`.
 */
export function atlasToWorldPos(
  ax: number,
  elevY: number,
  ay: number,
  originOffsetX: number,
  originOffsetZ: number,
): Vec3 {
  const x = ax + originOffsetX;
  const z = -(ay + originOffsetZ);
  return {
    x: x === 0 ? 0 : x,
    y: elevY === 0 ? 0 : elevY,
    z: z === 0 ? 0 : z,
  };
}

/** Exact inverse of `atlasToWorldPos` for XZ -> atlas `(ax, ay)`. */
export function worldToAtlas2D(
  wx: number,
  wz: number,
  originOffsetX: number,
  originOffsetZ: number,
): Vec2 {
  const x = wx - originOffsetX;
  const y = -wz - originOffsetZ;
  return {
    x: x === 0 ? 0 : x,
    y: y === 0 ? 0 : y,
  };
}

/**
 * Right-handed Three.js camera-relative horizontal locomotion delta.
 * Camera looks along `Forward = (+sin(yaw), 0, +cos(yaw))` with `Up = (0, 1, 0)`,
 * so screen-right is `Forward × Up = (-cos(yaw), 0, +sin(yaw))`.
 */
export function computeRightHandedMoveDelta(
  camYawRad: number,
  fwdIn: number,
  rightIn: number,
  speed: number,
  dt: number,
): { dx: number; dz: number } {
  const len = Math.hypot(fwdIn, rightIn);
  if (len <= 0.01) return { dx: 0, dz: 0 };
  const nf = fwdIn / len;
  const nr = rightIn / len;
  const sin = Math.sin(camYawRad);
  const cos = Math.cos(camYawRad);
  return {
    dx: (sin * nf - cos * nr) * speed * dt,
    dz: (cos * nf + sin * nr) * speed * dt,
  };
}

export interface InterFloorStairPlacement {
  exitId: string;
  upperRoomId: string;
  lowerRoomId: string;
  axis: "x" | "y";
  centerAx: number;
  centerAy: number;
  halfRun: number;
  halfWidth: number;
  cutMinAx: number;
  cutMaxAx: number;
  cutMinAy: number;
  cutMaxAy: number;
}

/**
 * Compute an inter-floor stair's authored atlas placement & stairwell cutout using `portal.at`
 * (when present) and clamping strictly within the intersection of the upper and lower rooms.
 */
export function computeInterFloorStairPlacement(
  pack: AtlasNeighborhoodPack,
  ex: AtlasExitDef,
): InterFloorStairPlacement | null {
  const rA = pack.rooms.get(ex.fromRoom);
  const rB = pack.rooms.get(ex.toRoom);
  if (!rA || !rB || rA.floorIndex === rB.floorIndex) return null;

  const upper = rA.floorIndex > rB.floorIndex ? rA : rB;
  const lower = rA.floorIndex > rB.floorIndex ? rB : rA;

  const ovMinX = Math.max(upper.minX, lower.minX);
  const ovMaxX = Math.min(upper.maxX, lower.maxX);
  const ovMinY = Math.max(upper.minY, lower.minY);
  const ovMaxY = Math.min(upper.maxY, lower.maxY);
  const hasOverlap = ovMaxX - ovMinX > 0.5 && ovMaxY - ovMinY > 0.5;

  const boundMinX = hasOverlap ? ovMinX : upper.minX;
  const boundMaxX = hasOverlap ? ovMaxX : upper.maxX;
  const boundMinY = hasOverlap ? ovMinY : upper.minY;
  const boundMaxY = hasOverlap ? ovMaxY : upper.maxY;
  const spanX = boundMaxX - boundMinX;
  const spanY = boundMaxY - boundMinY;

  // Run stairs along X when the overlap is shallow in Y (e.g., aitken_highport l07_l08 5m Y overlap)
  const axis: "x" | "y" = spanY < 7.0 && spanX > spanY ? "x" : "y";
  const runSpan = axis === "x" ? spanX : spanY;
  const widthSpan = axis === "x" ? spanY : spanX;

  const halfRun = Math.min(2.8, Math.max(1.0, (runSpan - 0.8) * 0.5));
  const halfWidth = Math.min(1.35, Math.max(0.75, (widthSpan - 0.6) * 0.5));

  let centerAx = (boundMinX + boundMaxX) * 0.5;
  let centerAy = (boundMinY + boundMaxY) * 0.5;
  if (ex.portalA && ex.portalB) {
    centerAx = (ex.portalA.x + ex.portalB.x) * 0.5;
    centerAy = (ex.portalA.z + ex.portalB.z) * 0.5;
  } else if (ex.portalA) {
    centerAx = ex.portalA.x;
    centerAy = ex.portalA.z;
  } else if (ex.portalB) {
    centerAx = ex.portalB.x;
    centerAy = ex.portalB.z;
  }

  const cutHalfX = axis === "x" ? halfRun + 0.35 : halfWidth + 0.15;
  const cutHalfY = axis === "y" ? halfRun + 0.35 : halfWidth + 0.15;
  const clampPadX = Math.min(cutHalfX + 0.15, spanX * 0.49);
  const clampPadY = Math.min(cutHalfY + 0.15, spanY * 0.49);

  if (boundMinX + clampPadX <= boundMaxX - clampPadX) {
    centerAx = Math.max(boundMinX + clampPadX, Math.min(boundMaxX - clampPadX, centerAx));
  } else {
    centerAx = (boundMinX + boundMaxX) * 0.5;
  }
  if (boundMinY + clampPadY <= boundMaxY - clampPadY) {
    centerAy = Math.max(boundMinY + clampPadY, Math.min(boundMaxY - clampPadY, centerAy));
  } else {
    centerAy = (boundMinY + boundMaxY) * 0.5;
  }

  return {
    exitId: ex.entryId,
    upperRoomId: upper.entryId,
    lowerRoomId: lower.entryId,
    axis,
    centerAx,
    centerAy,
    halfRun,
    halfWidth,
    cutMinAx: Math.max(boundMinX + 0.05, centerAx - cutHalfX),
    cutMaxAx: Math.min(boundMaxX - 0.05, centerAx + cutHalfX),
    cutMinAy: Math.max(boundMinY + 0.05, centerAy - cutHalfY),
    cutMaxAy: Math.min(boundMaxY - 0.05, centerAy + cutHalfY),
  };
}

/** What the desk of a shop does, with the id of the shop behind it. */
export const SHOP_DESK = "ui:open_shop:";

export interface StationDeskSpec {
  deskKey: string;
  title: string;
  subtitle: string;
}

/**
 * Classify a station room into its interactive service desk (or `null` if none).
 * Co-op First Captain enrollment is exclusive to Ceres Freeport (`port/coop.rs:64`).
 */
export function classifyStationDesk(
  packId: string,
  room: Pick<AtlasRoomDef, "entryId" | "name">,
): StationDeskSpec | null {
  const low = `${room.entryId} ${room.name}`.toLowerCase();
  const isCeres = packId.toLowerCase().includes("ceres");

  if (low.includes("simulator_lobby")) {
    return {
      deskKey: "ui:open_sim",
      title: "Simulator Roster Selector",
      subtitle: "Pick Red/Blue team, unit & AI fill",
    };
  }
  if (low.includes("registry")) {
    if (isCeres) {
      return {
        deskKey: "ui:open_coop",
        title: "Co-op First Captain Desk",
        subtitle: "Enroll a charter Dray hull (+coop)",
      };
    }
    return {
      deskKey: "ui:open_sailing",
      title: "Port Registry Annex Desk",
      subtitle: "Registry filings, clearances & sailing plans",
    };
  }
  if (low.includes("exchange")) {
    return {
      deskKey: "ui:open_trade",
      title: "Commodity Exchange Terminal",
      subtitle: "Live asks, standing bids & 1-click trade",
    };
  }
  if (low.includes("chandlery") || low.includes("victualling")) {
    return {
      deskKey: "ui:open_trade",
      title: "Chandlery & Bunkering Desk",
      subtitle: "Reaction mass & crew provisions",
    };
  }
  if (low.includes("commissary")) {
    return {
      deskKey: "ui:open_trade",
      title: "Port Commissary Terminal",
      subtitle: "Provisions, supplies & local exchange",
    };
  }
  if (low.includes("bunkering")) {
    return {
      deskKey: "ui:open_trade",
      title: "Bunkering & Fuel Desk",
      subtitle: "Reaction mass loading & supplies",
    };
  }
  if (low.includes("dockmaster") || low.includes("harbourmaster") || low.includes("roadsmaster")) {
    const label = low.includes("roadsmaster")
      ? "Roadsmaster Clearance Desk"
      : low.includes("harbourmaster")
        ? "Harbourmaster Clearance Desk"
        : "Dockmaster Clearance Desk";
    return {
      deskKey: "ui:open_sailing",
      title: label,
      subtitle: "Sailing plans & corridor departures",
    };
  }
  return null;
}

function parseSurfaceFloorIndex(surfaceVal: unknown): number {
  if (typeof surfaceVal === "string") {
    return surfaceVal.trim().toLowerCase() === "ground" ? 0 : 0;
  }
  const surface = asObj(surfaceVal);
  const floorTuple = surface ? asArr(surface["floor"]) : null;
  if (floorTuple && floorTuple.length >= 2) {
    return Math.trunc(asNum(floorTuple[1], 0));
  }
  return 0;
}

export function getPackBoundsCenter2D(pack: AtlasNeighborhoodPack): Vec2 {
  if (pack.rooms.size === 0) return { x: 160, y: 150 };
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const r of pack.rooms.values()) {
    if (r.minX < minX) minX = r.minX;
    if (r.minY < minY) minY = r.minY;
    if (r.maxX > maxX) maxX = r.maxX;
    if (r.maxY > maxY) maxY = r.maxY;
  }
  return { x: (minX + maxX) * 0.5, y: (minY + maxY) * 0.5 };
}

export function getDefaultSpawnRoomEntry(pack: AtlasNeighborhoodPack): string {
  if (pack.rooms.has("room.c03_arrivals")) return "room.c03_arrivals";
  if (pack.rooms.has("room.simulator_lobby")) return "room.simulator_lobby";
  if (pack.rooms.has("room.welcome_hall")) return "room.welcome_hall";
  for (const r of pack.rooms.values()) {
    const low = `${r.entryId} ${r.name}`.toLowerCase();
    if (low.includes("arrival") || low.includes("concourse")) return r.entryId;
  }
  const first = pack.rooms.keys().next();
  return first.done ? "room.c03_arrivals" : first.value;
}

export function computePackGeometrySignature(pack: AtlasNeighborhoodPack): string {
  const parts: string[] = [pack.packId, `r=${pack.rooms.size}`, `e=${pack.exits.length}`];
  const keys = [...pack.rooms.keys()].sort();
  for (const k of keys) {
    const r = pack.rooms.get(k);
    if (r) parts.push(`${r.entryId}:${r.floorIndex}:${r.minX},${r.minY},${r.maxX},${r.maxY}`);
  }
  for (const f of pack.features) {
    if (f.featureKind !== "window") continue;
    parts.push(`${f.entryId}:${f.roomId}:${f.pointA.x},${f.pointA.y},${f.pointB.x},${f.pointB.y}:${f.bottomM},${f.heightM}`);
  }
  return parts.join("|");
}

/** A window in one wall of a room, in atlas metres. Heights are above the deck. */
export interface RoomWindow {
  /** The wall runs east and west. */
  alongX: boolean;
  wall: number;
  /** The way from the wall into the room, on the atlas. */
  inward: 1 | -1;
  from: number;
  to: number;
  bottom: number;
  top: number;
}

/** The windows that the pack puts in the walls of `room`. */
export function windowsOfRoom(pack: AtlasNeighborhoodPack, room: AtlasRoomDef, wallTop: number): RoomWindow[] {
  const found: RoomWindow[] = [];
  for (const f of pack.features) {
    if (f.featureKind !== "window" || f.roomId !== room.entryId) continue;
    const alongX = Math.abs(f.pointA.y - f.pointB.y) < 0.25;
    if (!alongX && Math.abs(f.pointA.x - f.pointB.x) >= 0.25) continue;
    const [wall, low, high] = alongX ? [f.pointA.y, room.minY, room.maxY] : [f.pointA.x, room.minX, room.maxX];
    const atLow = Math.abs(wall - low) < 0.25;
    if (!atLow && !(Math.abs(wall - high) < 0.25)) continue;
    const [a, b] = alongX ? [f.pointA.x, f.pointB.x] : [f.pointA.y, f.pointB.y];
    const from = Math.max(Math.min(a, b), alongX ? room.minX : room.minY);
    const to = Math.min(Math.max(a, b), alongX ? room.maxX : room.maxY);
    const bottom = Math.max(0, f.bottomM);
    const top = Math.min(wallTop, f.bottomM + f.heightM);
    if (to - from > 0.5 && top - bottom > 0.5) {
      found.push({ alongX, wall: atLow ? low : high, inward: atLow ? 1 : -1, from, to, bottom, top });
    }
  }
  return found;
}

export function computeShipTemplateSignature(tpl: ShipUnitTemplate): string {
  const parts: string[] = [
    tpl.unitId,
    tpl.isFallback ? "fallback" : "pack",
    tpl.label,
    `c=${tpl.compartments.size}`,
    `e=${tpl.exits.length}`,
  ];
  const keys = [...tpl.compartments.keys()].sort();
  for (const k of keys) {
    const c = tpl.compartments.get(k);
    if (c) {
      parts.push(
        `${c.id}:${c.name}:${c.shortDesc}:${c.localCenter.x},${c.localCenter.y},${c.localCenter.z}:${c.localSize.x},${c.localSize.y},${c.localSize.z}`,
      );
    }
  }
  for (const ex of tpl.exits) {
    parts.push(`${ex.from}->${ex.to}:${ex.forwardCommand}/${ex.reverseCommand}`);
  }
  return parts.join("|");
}

const ALLOWED_STATIC_SHIP_ACTIONS: ReadonlySet<string> = new Set([
  "+tv/bay in",
  "+tv/bay out",
]);

function hasControlChar(s: string): boolean {
  for (let i = 0; i < s.length; i++) {
    const code = s.charCodeAt(i);
    if (code < 0x20 || (code >= 0x7f && code <= 0x9f)) {
      return true;
    }
  }
  return false;
}

/**
 * Format an authored room/portal exit name or alias into a safe `goto <exit>`
 * command, or `null` when blank or containing C0/DEL/C1 control characters
 * (EXT-P1-6, matching `web/src/lib/keys.ts` `exitCommand`).
 */
export function formatStationExitCommand(rawExit: string): string | null {
  return exitCommand(rawExit);
}

/**
 * Format a ship-interior traversal command: explicit static non-exit ship actions
 * (`+tv/bay in` / `+tv/bay out`) are allowlisted ONLY when `isStaticAction` is true;
 * all authored ship exits are unconditionally prefixed with `goto ` (EXT-P1-6).
 */
export function formatShipTraversalCommand(
  rawCommand: string,
  isStaticAction = false,
): string | null {
  if (isStaticAction) {
    const trimmed = rawCommand.trim();
    return ALLOWED_STATIC_SHIP_ACTIONS.has(trimmed) ? trimmed : null;
  }
  return exitCommand(rawCommand);
}

function parseExitSpec(raw: string): { label: string; cmd: string } {
  const trimmed = raw.trim();
  if (!trimmed || hasControlChar(raw)) return { label: "Exit", cmd: "" };
  const parts = trimmed.split(";");
  const head = (parts[0] ?? "").trim();
  const label = head || "Exit";
  const alias = (parts[1] ?? "").trim();
  const candidate = alias || head;
  return { label, cmd: exitCommand(candidate) !== null ? candidate : "" };
}

export function inferIsMale(actorName: string, bioOrPersona?: string | null): boolean {
  const n = actorName.toLowerCase();
  const knownMales = [
    "dov akintola",
    "nkem halvorsen",
    "corin mbatha",
    "matthias kalu",
    "halvard ndiaye",
    "eskil varga",
    "tomasz wen",
    "watch officer kade",
    "marcus",
    "anton",
    "viktor",
    "kade",
  ];
  for (const m of knownMales) {
    if (n.includes(m)) return true;
  }
  if (bioOrPersona) {
    const padded = ` ${bioOrPersona.toLowerCase()} `;
    const maleHits =
      (padded.includes(" he ") ? 1 : 0) +
      (padded.includes(" his ") ? 1 : 0) +
      (padded.includes(" him ") ? 1 : 0);
    const femaleHits =
      (padded.includes(" she ") ? 1 : 0) + (padded.includes(" her ") ? 1 : 0);
    if (maleHits > femaleHits) return true;
  }
  return false;
}

export function parseNeighborhoodPack(
  rawJson: string,
  fallbackId = "neighborhood.ceres_freeport",
): AtlasNeighborhoodPack {
  let parsed: unknown;
  try {
    parsed = JSON.parse(rawJson);
  } catch {
    return fallbackId.includes("ooc") ? buildFallbackOocArea() : buildFallbackFreeport();
  }
  const root = asObj(parsed);
  const entries = root ? asObj(root["entries"]) : null;
  if (!root || !entries) {
    return fallbackId.includes("ooc") ? buildFallbackOocArea() : buildFallbackFreeport();
  }

  const manifest = asObj(root["manifest"]);
  const manifestId = manifest ? asStr(manifest["id"]) : "";

  const pack: AtlasNeighborhoodPack = {
    packId: manifestId || fallbackId,
    name: "Station",
    floors: new Map(),
    rooms: new Map(),
    exits: [],
    features: [],
    seedNpcs: [],
    seedItems: [],
  };

  for (const [id, entryVal] of Object.entries(entries)) {
    const entry = asObj(entryVal);
    if (!entry) continue;
    const kind = asStr(entry["kind"]);
    const def = asObj(entry["def"]);
    if (!def) continue;

    if (kind === "neighborhood") {
      if (id && id !== "neighborhood") {
        pack.packId = id;
      }
      pack.name = asStr(def["name"], pack.name);
    } else if (kind === "structure") {
      const floors = asArr(def["floors"]);
      if (floors) {
        for (const flVal of floors) {
          const fl = asObj(flVal);
          if (!fl) continue;
          const idx = Math.trunc(asNum(fl["index"], 0));
          pack.floors.set(idx, {
            index: idx,
            name: asStr(fl["name"], `Deck ${idx}`),
            zOffsetM: asNum(fl["z_offset_m"], idx * 5),
            heightM: asNum(fl["height_m"], 4.5),
          });
        }
      }
    } else if (kind === "room") {
      const floorIdx = parseSurfaceFloorIndex(def["surface"]);

      const footprint = asObj(def["footprint"]);
      const rect = footprint ? asArr(footprint["rect"]) : asArr(def["rect"]);
      const poly =
        (footprint ? asArr(footprint["polygon"]) : null) ?? asArr(def["polygon"]);

      let minX = Infinity;
      let minY = Infinity;
      let maxX = -Infinity;
      let maxY = -Infinity;

      if (rect && rect.length >= 2) {
        const p0 = asArr(rect[0]);
        const p1 = asArr(rect[1]);
        if (p0 && p0.length >= 2 && p1 && p1.length >= 2) {
          const x0 = asNum(p0[0], 0);
          const y0 = asNum(p0[1], 0);
          const x1 = asNum(p1[0], 0);
          const y1 = asNum(p1[1], 0);
          minX = Math.min(x0, x1);
          maxX = Math.max(x0, x1);
          minY = Math.min(y0, y1);
          maxY = Math.max(y0, y1);
        }
      } else if (poly && poly.length >= 3) {
        for (const pt of poly) {
          const pair = asArr(pt);
          if (!pair || pair.length < 2) continue;
          const px = asNum(pair[0], 0);
          const py = asNum(pair[1], 0);
          if (px < minX) minX = px;
          if (py < minY) minY = py;
          if (px > maxX) maxX = px;
          if (py > maxY) maxY = py;
        }
      }
      if (!Number.isFinite(minX)) continue;

      const details: Record<string, string> = {};
      const detObj = asObj(def["details"]);
      if (detObj) {
        for (const [dk, dv] of Object.entries(detObj)) {
          if (typeof dv === "string") details[dk] = dv;
        }
      }
      const envObj = asObj(def["environment"]);
      pack.rooms.set(id, {
        entryId: id,
        name: asStr(def["name"], id),
        shortDesc: asStr(def["short_desc"]),
        desc: asStr(def["desc"]),
        floorIndex: floorIdx,
        minX,
        minY,
        maxX,
        maxY,
        lighting: envObj ? asStr(envObj["lighting"], "steady") : "steady",
        details,
      });
    } else if (kind === "exit") {
      const fromRoom = asStr(def["from"]);
      const toRoom = asStr(def["to"]);
      const names = asArr(def["names"]);
      const fwd = parseExitSpec(names && names.length > 0 ? asStr(names[0], "") : "");
      const rev = parseExitSpec(names && names.length > 1 ? asStr(names[1], "") : "");
      const portal = asObj(def["portal"]);
      const hidden =
        asBool(def["hidden"], false) ||
        (portal
          ? asBool(portal["hidden"], false) ||
            asStr(portal["visibility"], "public").toLowerCase() === "hidden"
          : false);

      let portalA: Vec3 | null = null;
      let portalB: Vec3 | null = null;
      const at = portal ? asArr(portal["at"]) : null;
      if (at && at.length >= 2) {
        const p0 = asArr(at[0]);
        const p1 = asArr(at[1]);
        if (p0 && p0.length >= 3 && p1 && p1.length >= 3) {
          portalA = { x: asNum(p0[0]), y: asNum(p0[2]), z: asNum(p0[1]) };
          portalB = { x: asNum(p1[0]), y: asNum(p1[2]), z: asNum(p1[1]) };
        }
      }

      pack.exits.push({
        entryId: id,
        fromRoom,
        toRoom,
        forwardLabel: fwd.label,
        forwardCommand: fwd.cmd,
        reverseLabel: rev.label,
        reverseCommand: rev.cmd,
        mode: portal ? asStr(portal["mode"], "door") : "door",
        locked: Boolean(asStr(def["lock"])),
        hidden,
        dzM: portal ? asNum(portal["dz_m"], 0) : 0,
        portalA,
        portalB,
      });
    } else if (kind === "feature") {
      const poly = asArr(def["polyline"]);
      if (!poly || poly.length < 2) continue;
      const p0 = asArr(poly[0]);
      const p1 = asArr(poly[1]);
      if (!p0 || p0.length < 2 || !p1 || p1.length < 2) continue;

      const floorIdx = parseSurfaceFloorIndex(def["surface"]);
      const zRange = asArr(def["z_range"]);
      const h =
        zRange && zRange.length >= 2
          ? Math.max(0.5, asNum(zRange[1], 1.1) - asNum(zRange[0], 0))
          : 1.1;
      const blocks = asObj(def["blocks"]);

      pack.features.push({
        entryId: id,
        featureKind: asStr(def["feature_kind"], "wall"),
        roomId: asStr(def["room"]),
        floorIndex: floorIdx,
        pointA: { x: asNum(p0[0]), y: asNum(p0[1]) },
        pointB: { x: asNum(p1[0]), y: asNum(p1[1]) },
        bottomM: zRange ? asNum(zRange[0], 0) : 0,
        heightM: h,
        blocksMovement: blocks ? asBool(blocks["movement"], false) : false,
      });
    } else if (kind === "npc" || kind === "person") {
      const profile = asObj(def["profile"]);
      const enabled =
        def["enabled"] !== undefined
          ? asBool(def["enabled"], true)
          : profile
            ? asBool(profile["enabled"], true)
            : true;
      const room = asStr(def["room"], asStr(def["home"]));
      if (room) {
        const npcName = asStr(def["name"], id);
        const npcBio = asStr(
          def["short_desc"],
          profile ? asStr(profile["background"]) : asStr(def["persona"]),
        );
        pack.seedNpcs.push({
          entryId: id,
          name: npcName,
          roomId: room,
          shortDesc: npcBio,
          enabled,
          isMale: inferIsMale(npcName, npcBio),
        });
      }
    } else if (kind === "item") {
      const room = asStr(def["room"]);
      if (room) {
        pack.seedItems.push({
          entryId: id,
          name: asStr(def["name"], id),
          roomId: room,
          desc: asStr(def["desc"]),
          isInterior: asBool(def["interior"], false),
        });
      }
    }
  }

  if (pack.rooms.size === 0) {
    return fallbackId.includes("ooc") ? buildFallbackOocArea() : buildFallbackFreeport();
  }
  return pack;
}

export function mergeCastPackIntoNeighborhood(
  pack: AtlasNeighborhoodPack,
  castRawJson: string,
): void {
  let parsed: unknown;
  try {
    parsed = JSON.parse(castRawJson);
  } catch {
    return;
  }
  const root = asObj(parsed);
  const entries = root ? asObj(root["entries"]) : null;
  if (!entries) return;

  const existingIds = new Set(pack.seedNpcs.map((n) => n.entryId));
  for (const [id, entryVal] of Object.entries(entries)) {
    if (existingIds.has(id)) continue;
    const entry = asObj(entryVal);
    if (!entry) continue;
    const kind = asStr(entry["kind"]);
    if (kind !== "npc" && kind !== "person") continue;
    const def = asObj(entry["def"]);
    if (!def) continue;
    const profile = asObj(def["profile"]);
    const enabled =
      def["enabled"] !== undefined
        ? asBool(def["enabled"], true)
        : profile
          ? asBool(profile["enabled"], true)
          : true;
    const room = asStr(def["room"], asStr(def["home"]));
    if (!room) continue;
    const npcName = asStr(def["name"], id);
    const npcBio = asStr(
      def["short_desc"],
      profile ? asStr(profile["background"]) : asStr(def["persona"]),
    );
    pack.seedNpcs.push({
      entryId: id,
      name: npcName,
      roomId: room,
      shortDesc: npcBio,
      enabled,
      isMale: inferIsMale(npcName, npcBio),
    });
  }
}

export function computeDoorwaysAndStairs(pack: AtlasNeighborhoodPack): {
  horizontalDoors: HorizontalDoorDef[];
  verticalDoors: VerticalDoorDef[];
  interFloorExits: AtlasExitDef[];
} {
  const horizontalDoors: HorizontalDoorDef[] = [];
  const verticalDoors: VerticalDoorDef[] = [];
  const interFloorExits: AtlasExitDef[] = [];

  for (const ex of pack.exits) {
    if (ex.hidden) continue;
    const rA = pack.rooms.get(ex.fromRoom);
    const rB = pack.rooms.get(ex.toRoom);
    if (!rA || !rB) continue;

    if (rA.floorIndex !== rB.floorIndex) {
      if (!ex.locked) interFloorExits.push(ex);
      continue;
    }

    if (Math.abs(rA.maxY - rB.minY) < 0.25 || Math.abs(rB.maxY - rA.minY) < 0.25) {
      const yShared = Math.abs(rA.maxY - rB.minY) < 0.25 ? rA.maxY : rA.minY;
      const xOverlapMin = Math.max(rA.minX, rB.minX);
      const xOverlapMax = Math.min(rA.maxX, rB.maxX);
      if (xOverlapMax - xOverlapMin >= 2.2) {
        horizontalDoors.push({
          floor: rA.floorIndex,
          yWall: yShared,
          centerX: (xOverlapMin + xOverlapMax) * 0.5,
          exit: ex,
        });
      }
    } else if (Math.abs(rA.maxX - rB.minX) < 0.25 || Math.abs(rB.maxX - rA.minX) < 0.25) {
      const xShared = Math.abs(rA.maxX - rB.minX) < 0.25 ? rA.maxX : rA.minX;
      const yOverlapMin = Math.max(rA.minY, rB.minY);
      const yOverlapMax = Math.min(rA.maxY, rB.maxY);
      if (yOverlapMax - yOverlapMin >= 2.2) {
        verticalDoors.push({
          floor: rA.floorIndex,
          xWall: xShared,
          centerY: (yOverlapMin + yOverlapMax) * 0.5,
          exit: ex,
        });
      }
    }
  }

  return { horizontalDoors, verticalDoors, interFloorExits };
}

export function findStationExitPath(
  pack: AtlasNeighborhoodPack,
  fromRoom: string,
  toRoom: string,
): Array<{ command: string; targetRoom: string }> {
  if (!fromRoom || !toRoom || fromRoom === toRoom) return [];
  const queue: string[] = [fromRoom];
  const visited = new Set<string>([fromRoom]);
  const cameFrom = new Map<string, { prev: string; cmd: string }>();

  while (queue.length > 0) {
    const cur = queue.shift()!;
    if (cur === toRoom) break;

    for (const ex of pack.exits) {
      if (ex.hidden || ex.locked) continue;
      if (ex.fromRoom === cur && !visited.has(ex.toRoom)) {
        const cmd = formatStationExitCommand(ex.forwardCommand);
        if (cmd === null) continue;
        visited.add(ex.toRoom);
        cameFrom.set(ex.toRoom, { prev: cur, cmd });
        queue.push(ex.toRoom);
      } else if (ex.toRoom === cur && !visited.has(ex.fromRoom)) {
        const cmd = formatStationExitCommand(ex.reverseCommand);
        if (cmd === null) continue;
        visited.add(ex.fromRoom);
        cameFrom.set(ex.fromRoom, { prev: cur, cmd });
        queue.push(ex.fromRoom);
      }
    }
  }

  if (!cameFrom.has(toRoom)) return [];
  const path: Array<{ command: string; targetRoom: string }> = [];
  let walk = toRoom;
  while (walk !== fromRoom) {
    const step = cameFrom.get(walk)!;
    path.push({ command: step.cmd, targetRoom: walk });
    walk = step.prev;
  }
  path.reverse();
  return path;
}

export interface StationQuestBreadcrumb {
  nextRoomEntry: string;
  nextRoomName: string;
  nextExitCommand: string;
  nextExitLabel: string;
  targetRoomEntry: string;
  targetRoomName: string;
  hops: number;
}

/**
 * Resolve the immediate next room/exit along the shortest station BFS path
 * toward the tracked quest's objective room.
 */
export interface LocalStationQuestTarget {
  roomEntry: string;
  isBoardingTarget: boolean;
}

function findSameStationRoleRoom(
  pack: AtlasNeighborhoodPack,
  targetRoomEntry: string,
): string | null {
  const m = /^(room\.[cpldt])\d+_([a-z0-9_]+)$/i.exec(targetRoomEntry.trim());
  if (!m) return null;
  const prefix = m[1]!.toLowerCase();
  const suffix = `_${m[2]!.toLowerCase()}`;
  for (const r of pack.rooms.values()) {
    const id = r.entryId.toLowerCase();
    if (id.startsWith(prefix) && id.endsWith(suffix)) {
      return r.entryId;
    }
  }
  return null;
}

/**
 * Resolve an active quest's target room onto the player's currently loaded station pack:
 * - Step 4 surface expeditions resolve to the local `berth_gallery` (`isBoardingTarget: true`).
 * - Same-station targets resolve directly (with same-station role-suffix fallback for fallback packs).
 * - Cross-port targets (e.g. Stickney while standing on Ceres) resolve to the local Exchange /
 *   Chandlery / Service Counter while `needsOriginExchangeFirst` is true, or to the local
 *   `berth_gallery` (`isBoardingTarget: true`) once ready to sail.
 */
export function resolveLocalStationQuestTarget(
  pack: AtlasNeighborhoodPack | null | undefined,
  targetRoomEntry: string | null | undefined,
  needsOriginExchangeFirst = false,
  needsShipExpedition = false,
): LocalStationQuestTarget | null {
  if (!pack || (!targetRoomEntry && !needsShipExpedition)) return null;
  if (needsShipExpedition) {
    const berth = [...pack.rooms.values()].find((r) =>
      r.entryId.toLowerCase().includes("berth_gallery"),
    );
    return berth ? { roomEntry: berth.entryId, isBoardingTarget: true } : null;
  }
  const raw = targetRoomEntry ?? "";
  if (pack.rooms.has(raw)) {
    return { roomEntry: raw, isBoardingTarget: false };
  }
  const sameStationMatch = findSameStationRoleRoom(pack, raw);
  if (sameStationMatch) {
    return { roomEntry: sameStationMatch, isBoardingTarget: false };
  }
  if (!/^room\.[cpldt]\d/i.test(raw.trim())) {
    return null;
  }
  if (needsOriginExchangeFirst) {
    const exchange =
      [...pack.rooms.values()].find((r) => r.entryId.toLowerCase().includes("exchange")) ??
      [...pack.rooms.values()].find(
        (r) =>
          r.entryId.toLowerCase().includes("chandlery") ||
          r.entryId.toLowerCase().includes("service"),
      );
    if (exchange) {
      return { roomEntry: exchange.entryId, isBoardingTarget: false };
    }
  }
  const berth = [...pack.rooms.values()].find((r) =>
    r.entryId.toLowerCase().includes("berth_gallery"),
  );
  return berth ? { roomEntry: berth.entryId, isBoardingTarget: true } : null;
}

/** How far a room is, in words: "1 room" or "3 rooms". */
export const roomsAway = (hops: number): string => (hops === 1 ? "1 room" : `${hops} rooms`);

export function computeNextQuestExitBreadcrumb(
  pack: AtlasNeighborhoodPack | null | undefined,
  currentRoomEntry: string | null | undefined,
  targetRoomEntry: string | null | undefined,
  needsOriginExchangeFirst = false,
  needsShipExpedition = false,
): StationQuestBreadcrumb | null {
  if (
    !pack ||
    !currentRoomEntry ||
    (!targetRoomEntry && !needsShipExpedition) ||
    (!needsShipExpedition && currentRoomEntry === targetRoomEntry)
  ) {
    return null;
  }

  let effectiveTarget = targetRoomEntry ?? "";
  let boardingCrossPort = false;
  if (needsShipExpedition) {
    const berth = [...pack.rooms.values()].find((r) =>
      r.entryId.toLowerCase().includes("berth_gallery"),
    );
    if (!berth) return null;
    if (currentRoomEntry === berth.entryId) {
      return {
        nextRoomEntry: "ship",
        nextRoomName: "Board Ship",
        nextExitCommand: "+ship/board",
        nextExitLabel: "Board Ship",
        targetRoomEntry: effectiveTarget || "ship",
        targetRoomName: "Board Ship",
        hops: 1,
      };
    }
    effectiveTarget = berth.entryId;
    boardingCrossPort = true;
  } else if (!pack.rooms.has(effectiveTarget)) {
    const sameStationMatch = findSameStationRoleRoom(pack, effectiveTarget);
    if (sameStationMatch) {
      if (currentRoomEntry === sameStationMatch) {
        return null;
      }
      effectiveTarget = sameStationMatch;
    } else {
      if (!/^room\.[cpldt]\d/i.test(effectiveTarget.trim())) {
        return null;
      }
      if (needsOriginExchangeFirst) {
        const exchange =
          [...pack.rooms.values()].find((r) => r.entryId.toLowerCase().includes("exchange")) ??
          [...pack.rooms.values()].find(
            (r) =>
              r.entryId.toLowerCase().includes("chandlery") ||
              r.entryId.toLowerCase().includes("service"),
          );
        if (exchange) {
          if (currentRoomEntry === exchange.entryId) {
            return null;
          }
          effectiveTarget = exchange.entryId;
        }
      }
      if (effectiveTarget === (targetRoomEntry ?? "")) {
        const berth = [...pack.rooms.values()].find((r) =>
          r.entryId.toLowerCase().includes("berth_gallery"),
        );
        if (!berth) return null;
        if (currentRoomEntry === berth.entryId) {
          return {
            nextRoomEntry: "ship",
            nextRoomName: "Board Ship",
            nextExitCommand: "+ship/board",
            nextExitLabel: "Board Ship",
            targetRoomEntry: effectiveTarget,
            targetRoomName: "Board Ship",
            hops: 1,
          };
        }
        effectiveTarget = berth.entryId;
        boardingCrossPort = true;
      }
    }
  }

  const path = findStationExitPath(pack, currentRoomEntry, effectiveTarget);
  if (path.length === 0) return null;
  const first = path[0]!;
  const nextRoom = pack.rooms.get(first.targetRoom);
  const targetRoom = pack.rooms.get(effectiveTarget);

  let exitLabel = nextRoom?.name ?? first.targetRoom;
  for (const ex of pack.exits) {
    if (ex.hidden || ex.locked) continue;
    if (ex.fromRoom === currentRoomEntry && ex.toRoom === first.targetRoom && ex.forwardLabel) {
      exitLabel = ex.forwardLabel;
      break;
    }
    if (ex.toRoom === currentRoomEntry && ex.fromRoom === first.targetRoom && ex.reverseLabel) {
      exitLabel = ex.reverseLabel;
      break;
    }
  }

  return {
    nextRoomEntry: first.targetRoom,
    nextRoomName: nextRoom?.name ?? first.targetRoom,
    nextExitCommand: first.command,
    nextExitLabel: exitLabel,
    targetRoomEntry: effectiveTarget,
    targetRoomName: boardingCrossPort
      ? `${targetRoom?.name ?? effectiveTarget} (Board Ship)`
      : (targetRoom?.name ?? effectiveTarget),
    hops: boardingCrossPort ? path.length + 1 : path.length,
  };
}

/**
 * True when a `RoomView` exit (by name or alias) corresponds to the immediate
 * next step of a `StationQuestBreadcrumb`.
 */
export function exitMatchesQuestBreadcrumb(
  exitName: string,
  exitAliases: readonly string[] | undefined,
  crumb: StationQuestBreadcrumb | null,
): boolean {
  if (!crumb) return false;
  const wantCmd = crumb.nextExitCommand.trim().toLowerCase();
  const wantWord = wantCmd.replace(/^goto\s+/i, "").trim();
  const wantLabel = crumb.nextExitLabel.trim().toLowerCase();
  const wantRoom = crumb.nextRoomName.trim().toLowerCase();

  const nameNorm = exitName.trim().toLowerCase();
  if (!nameNorm) return false;
  const cmd = exitCommand(exitName)?.trim().toLowerCase() ?? "";
  if (cmd && cmd === wantCmd) return true;
  if (
    (wantWord && nameNorm === wantWord) ||
    (wantLabel && nameNorm === wantLabel) ||
    (wantRoom && nameNorm === wantRoom)
  ) {
    return true;
  }
  if (exitAliases) {
    for (const rawAlias of exitAliases) {
      const a = rawAlias.trim().toLowerCase();
      if (!a) continue;
      if (
        (wantWord && a === wantWord) ||
        (wantLabel && a === wantLabel) ||
        (wantRoom && a === wantRoom)
      ) {
        return true;
      }
      const acmd = exitCommand(rawAlias)?.trim().toLowerCase() ?? "";
      if (acmd && acmd === wantCmd) return true;
    }
  }
  return false;
}

export function areRoomsConnectedWithinHops(
  pack: AtlasNeighborhoodPack,
  roomA: string,
  roomB: string,
  maxHops = 3,
): boolean {
  if (!roomA || !roomB) return false;
  if (roomA === roomB) return true;
  const p = findStationExitPath(pack, roomA, roomB);
  return p.length > 0 && p.length <= maxHops;
}

export function tryFindContainingRoomWithHysteresis(
  pack: AtlasNeighborhoodPack,
  worldPos: Vec3,
  originOffsetX: number,
  originOffsetZ: number,
  currentRoomEntryId: string | null,
  hysteresisM = 0.85,
): string | null {
  const { x: ax, y: ay } = worldToAtlas2D(worldPos.x, worldPos.z, originOffsetX, originOffsetZ);

  if (currentRoomEntryId && hysteresisM > 0) {
    const cur = pack.rooms.get(currentRoomEntryId);
    if (cur) {
      const curElev = getFloorElevationY(pack, cur.floorIndex);
      if (
        ax >= cur.minX - hysteresisM &&
        ax <= cur.maxX + hysteresisM &&
        ay >= cur.minY - hysteresisM &&
        ay <= cur.maxY + hysteresisM &&
        Math.abs(worldPos.y - curElev) < 3.6
      ) {
        return currentRoomEntryId;
      }
    }
  }

  let best: string | null = null;
  let bestVert = Infinity;
  const vertCaptureLimit = currentRoomEntryId && hysteresisM > 0 ? 2.6 : 3.4;
  for (const r of pack.rooms.values()) {
    if (ax >= r.minX && ax <= r.maxX && ay >= r.minY && ay <= r.maxY) {
      const elev = getFloorElevationY(pack, r.floorIndex);
      const dy = Math.abs(worldPos.y - elev);
      if (dy < vertCaptureLimit && dy < bestVert) {
        bestVert = dy;
        best = r.entryId;
      }
    }
  }
  return best ?? currentRoomEntryId;
}

export function normalizeUnitId(unitId: string | null | undefined): string {
  const trimmed = (unitId ?? "").trim().toLowerCase();
  if (!trimmed) return "tacsim.unit.dray";
  return trimmed.startsWith("tacsim.unit.") ? trimmed : `tacsim.unit.${trimmed}`;
}

export function getStandardDrayCompartmentBounds(): Record<
  string,
  { center: Vec3; size: Vec3 }
> {
  return {
    airlock: { center: { x: 0, y: 0, z: 13 }, size: { x: 5.5, y: 3.2, z: 6 } },
    passage: { center: { x: 0, y: 0, z: 4 }, size: { x: 5.5, y: 3.2, z: 12 } },
    crew: { center: { x: 0, y: 0, z: -6 }, size: { x: 7.5, y: 3.2, z: 8 } },
    bridge: { center: { x: 0, y: 3.4, z: 9 }, size: { x: 7.5, y: 3.2, z: 9 } },
    hold: { center: { x: 0, y: -3.6, z: 2 }, size: { x: 9.0, y: 3.4, z: 12 } },
    engineering: { center: { x: 0, y: -3.6, z: -9 }, size: { x: 7.5, y: 3.4, z: 10 } },
    bay: { center: { x: 0, y: -3.6, z: -20 }, size: { x: 9.0, y: 3.6, z: 11 } },
  };
}

export function parseShipUnitJson(
  rawJson: string,
  expectedUnitId = "tacsim.unit.dray",
): ShipUnitTemplate {
  const normId = normalizeUnitId(expectedUnitId);
  let parsed: unknown;
  try {
    parsed = JSON.parse(rawJson);
  } catch {
    return buildFallbackDray(normId);
  }
  const root = asObj(parsed);
  const entries = root ? asObj(root["entries"]) : null;
  if (!entries) return buildFallbackDray(normId);

  let unitId = normId;
  let unitEntry = asObj(entries[normId]);
  if (!unitEntry) {
    for (const [k, v] of Object.entries(entries)) {
      const cand = asObj(v);
      if (cand && asStr(cand["kind"]) === "unit") {
        unitId = k;
        unitEntry = cand;
        break;
      }
    }
  }
  if (!unitEntry) return buildFallbackDray(normId);

  const def = asObj(unitEntry["def"]);
  const interior = def ? asObj(def["interior"]) : null;
  const rooms = interior ? asArr(interior["rooms"]) : null;
  if (!def || !interior || !rooms) return buildFallbackDray(normId);

  const layout = getStandardDrayCompartmentBounds();
  const tpl: ShipUnitTemplate = {
    unitId,
    label: asStr(def["label"], "Dray-class bulk hauler"),
    compartments: new Map(),
    exits: [],
    isFallback: false,
  };

  rooms.forEach((rVal, i) => {
    const r = asObj(rVal);
    if (!r) return;
    const rKind = asStr(r["kind"]);
    if (rKind !== "walkable" && rKind !== "bay") return;
    const id = asStr(r["id"]);
    if (!id) return;
    const bounds = layout[id];
    const details: Record<string, string> = {};
    const detObj = asObj(r["details"]);
    if (detObj) {
      for (const [dk, dv] of Object.entries(detObj)) {
        if (typeof dv === "string") details[dk] = dv;
      }
    }
    tpl.compartments.set(id, {
      id,
      name: asStr(r["name"], id),
      shortDesc: asStr(
        r["short_desc"],
        rKind === "bay" ? "Two-rig stern vehicle bay (RIG 1 & RIG 2)." : "",
      ),
      desc: asStr(r["desc"]),
      localCenter: bounds ? { ...bounds.center } : { x: 0, y: 0, z: -i * 6 },
      localSize: bounds ? { ...bounds.size } : { x: 6, y: 3.2, z: 6 },
      details,
    });
  });

  const exits = asArr(interior["exits"]);
  if (exits) {
    for (const exVal of exits) {
      const ex = asObj(exVal);
      if (!ex) continue;
      const names = asArr(ex["names"]);
      const fwd = parseExitSpec(names && names.length > 0 ? asStr(names[0], "") : "");
      const rev = parseExitSpec(names && names.length > 1 ? asStr(names[1], "") : "");
      tpl.exits.push({
        from: asStr(ex["from"]),
        to: asStr(ex["to"]),
        forwardLabel: fwd.label,
        forwardCommand: fwd.cmd,
        reverseLabel: rev.label,
        reverseCommand: rev.cmd,
        isStaticAction: false,
      });
    }
  }

  if (tpl.compartments.has("hold") && tpl.compartments.has("bay")) {
    tpl.exits.push({
      from: "hold",
      to: "bay",
      forwardLabel: "Vehicle Bay",
      forwardCommand: "+tv/bay in",
      reverseLabel: "Cargo Hold",
      reverseCommand: "+tv/bay out",
      isStaticAction: true,
    });
  }

  return tpl.compartments.size > 0 ? tpl : buildFallbackDray(normId);
}

export function resolveCompartmentDef(
  tpl: ShipUnitTemplate,
  compartmentId: string | null | undefined,
): ShipCompartmentDef | null {
  const key = (compartmentId ?? "airlock").trim();
  const direct = tpl.compartments.get(key);
  if (direct) return direct;
  if (key.toLowerCase() === "corridor") return tpl.compartments.get("passage") ?? null;
  if (key.toLowerCase() === "passage") return tpl.compartments.get("corridor") ?? null;
  return null;
}

export function tryFindContainingCompartment(
  tpl: ShipUnitTemplate,
  localPos: Vec3,
  currentCompId: string | null,
  hysteresisM = 0.55,
): string | null {
  if (currentCompId && hysteresisM > 0) {
    const cur = resolveCompartmentDef(tpl, currentCompId);
    if (cur) {
      const hx = cur.localSize.x * 0.5;
      const hy = cur.localSize.y * 0.5;
      const hz = cur.localSize.z * 0.5;
      const floorY = cur.localCenter.y - hy;
      const ceilY = cur.localCenter.y + hy;
      if (
        Math.abs(localPos.x - cur.localCenter.x) <= hx + hysteresisM &&
        localPos.y >= floorY - 0.45 &&
        localPos.y <= ceilY - 0.15 &&
        Math.abs(localPos.z - cur.localCenter.z) <= hz + hysteresisM
      ) {
        return currentCompId;
      }
    }
  }

  let bestId: string | null = null;
  let bestScore = Infinity;
  for (const [k, c] of tpl.compartments) {
    const hx = c.localSize.x * 0.5;
    const hy = c.localSize.y * 0.5;
    const hz = c.localSize.z * 0.5;
    if (
      Math.abs(localPos.x - c.localCenter.x) > hx ||
      Math.abs(localPos.z - c.localCenter.z) > hz
    ) {
      continue;
    }
    const floorY = c.localCenter.y - hy;
    const ceilY = c.localCenter.y + hy;
    // Accept positions from slightly below deck surface up to just below deck ceiling
    // so lower decks (e.g., passage ceil +1.6 vs bridge floor +1.8; hold ceil -1.9 vs passage floor -1.6)
    // never shadow upper decks on companionway ramps.
    if (localPos.y < floorY - 0.45 || localPos.y > ceilY - 0.1) continue;
    const distFromFloor = Math.abs(localPos.y - floorY);
    if (distFromFloor < bestScore) {
      bestScore = distFromFloor;
      bestId = k;
    }
  }
  return bestId ?? currentCompId;
}

export function findShipExitPath(
  tpl: ShipUnitTemplate,
  fromComp: string,
  toComp: string,
): Array<{ command: string; targetCompartment: string }> {
  const cFrom = resolveCompartmentDef(tpl, fromComp)?.id ?? fromComp;
  const cTo = resolveCompartmentDef(tpl, toComp)?.id ?? toComp;
  if (!cFrom || !cTo || cFrom === cTo) return [];

  const queue: string[] = [cFrom];
  const visited = new Set<string>([cFrom]);
  const cameFrom = new Map<string, { prev: string; cmd: string }>();

  while (queue.length > 0) {
    const cur = queue.shift()!;
    if (cur === cTo) break;
    for (const ex of tpl.exits) {
      if (ex.from === cur && !visited.has(ex.to)) {
        const cmd = formatShipTraversalCommand(ex.forwardCommand, ex.isStaticAction === true);
        if (cmd === null) continue;
        visited.add(ex.to);
        cameFrom.set(ex.to, { prev: cur, cmd });
        queue.push(ex.to);
      } else if (ex.to === cur && !visited.has(ex.from)) {
        const cmd = formatShipTraversalCommand(ex.reverseCommand, ex.isStaticAction === true);
        if (cmd === null) continue;
        visited.add(ex.from);
        cameFrom.set(ex.from, { prev: cur, cmd });
        queue.push(ex.from);
      }
    }
  }

  if (!cameFrom.has(cTo)) return [];
  const path: Array<{ command: string; targetCompartment: string }> = [];
  let walk = cTo;
  while (walk !== cFrom) {
    const step = cameFrom.get(walk)!;
    path.push({ command: step.cmd, targetCompartment: walk });
    walk = step.prev;
  }
  path.reverse();
  return path;
}

/**
 * Resolve the immediate next ship compartment/hatch along the shortest interior
 * BFS path toward the tracked quest's target compartment (`bridge` for corridor
 * voyages, `bay` for surface mining excursions).
 */
export function computeShipQuestBreadcrumb(
  tpl: ShipUnitTemplate | null | undefined,
  currentComp: string | null | undefined,
  targetComp: string | null | undefined,
): StationQuestBreadcrumb | null {
  if (!tpl || !currentComp || !targetComp) return null;
  const cFrom = resolveCompartmentDef(tpl, currentComp)?.id ?? currentComp;
  const cTo = resolveCompartmentDef(tpl, targetComp)?.id ?? targetComp;
  if (!cFrom || !cTo) return null;
  if (cFrom === cTo) {
    if (cTo === "airlock") {
      return {
        nextRoomEntry: "ashore",
        nextRoomName: "Cycle Ashore",
        nextExitCommand: "+ship/leave",
        nextExitLabel: "Cycle Ashore",
        targetRoomEntry: "ashore",
        targetRoomName: "Cycle Ashore",
        hops: 1,
      };
    }
    return null;
  }
  if (!tpl.compartments.has(cTo)) return null;

  const path = findShipExitPath(tpl, cFrom, cTo);
  if (path.length === 0) return null;
  const first = path[0]!;
  const nextDef = tpl.compartments.get(first.targetCompartment);
  const targetDef = tpl.compartments.get(cTo);

  let exitLabel = nextDef?.name ?? first.targetCompartment;
  for (const ex of tpl.exits) {
    if (ex.from === cFrom && ex.to === first.targetCompartment && ex.forwardLabel) {
      exitLabel = ex.forwardLabel;
      break;
    }
    if (ex.to === cFrom && ex.from === first.targetCompartment && ex.reverseLabel) {
      exitLabel = ex.reverseLabel;
      break;
    }
  }

  return {
    nextRoomEntry: first.targetCompartment,
    nextRoomName: nextDef?.name ?? first.targetCompartment,
    nextExitCommand: first.command,
    nextExitLabel: exitLabel,
    targetRoomEntry: cTo,
    targetRoomName:
      cTo === "airlock" ? `${targetDef?.name ?? cTo} (Cycle Ashore)` : (targetDef?.name ?? cTo),
    hops: cTo === "airlock" ? path.length + 1 : path.length,
  };
}

function parseIdSet(arrVal: unknown): Set<string> {
  const out = new Set<string>();
  const arr = asArr(arrVal);
  if (!arr) return out;
  for (const item of arr) {
    if (typeof item === "string" && item.length > 0) out.add(item);
    else {
      const obj = asObj(item);
      const id = obj ? asStr(obj["id"]) : "";
      if (id) out.add(id);
    }
  }
  return out;
}

export interface StowageGoodMeta {
  label: string;
  ledgerUnit: string;
  massKgPerUnit: number;
  volumeLPerUnit?: number;
  stowage?: string;
  referencePriceCr?: number;
}

function parseBidHere(raw: unknown): BidHere | null {
  const bid = asObj(raw);
  const listingId = Math.trunc(asNum(bid?.["listing"], 0));
  const qty = Math.trunc(asNum(bid?.["qty"], 0));
  if (!bid || listingId <= 0 || qty <= 0) return null;
  const net = bid["net_unit_minor"];
  return {
    listingId,
    unitPriceMinor: asNum(bid["unit_price_minor"], 0),
    priceText: asStr(bid["price_text"]),
    qty,
    ...(typeof net === "number" ? { netUnitMinor: net } : {}),
    ...partyIn(bid["party"]),
  };
}

export function parseStowageItem(
  lnVal: unknown,
  goodsLookup: ReadonlyMap<string, StowageGoodMeta> | undefined,
  isSupply: boolean,
): CargoLine | null {
  const ln = asObj(lnVal);
  if (!ln) return null;
  const good = asStr(ln["good"], asStr(ln["id"]));
  if (!good) return null;
  const shortGood = good.replace(/^tacsim:/i, "");
  const meta = goodsLookup?.get(good) ?? goodsLookup?.get(shortGood);
  const qty = asNum(ln["qty"], asNum(ln["quantity"], 0));
  const unitMassKg = asNum(ln["unit_mass_kg"], meta?.massKgPerUnit ?? 0);
  const unitVolumeL = asNum(ln["unit_volume_l"], meta?.volumeLPerUnit ?? 0);
  const massKg = asNum(
    ln["total_mass_kg"],
    asNum(ln["mass_kg"], unitMassKg > 0 ? qty * unitMassKg : 0),
  );
  const volumeL = asNum(
    ln["total_volume_l"],
    asNum(ln["volume_l"], unitVolumeL > 0 ? qty * unitVolumeL : 0),
  );
  const rawAvgCost = ln["avg_cost_minor"];
  const avgCostMinor =
    typeof rawAvgCost === "number" && Number.isFinite(rawAvgCost) ? Math.round(rawAvgCost) : null;
  const rawTotalCost = ln["total_cost_minor"];
  const totalCostMinor =
    typeof rawTotalCost === "number" && Number.isFinite(rawTotalCost)
      ? Math.round(rawTotalCost)
      : avgCostMinor !== null
        ? Math.round(avgCostMinor * qty)
        : null;
  const avgCostText = asStr(ln["avg_cost_text"]) || null;
  const totalCostText = asStr(ln["total_cost_text"]) || null;
  const costSource = asStr(ln["cost_source"], "unknown");
  const category = asStr(ln["category"], "");
  const stowage = asStr(ln["stowage"], meta?.stowage ?? (isSupply ? "stow.supply" : "stow.bulk"));
  const referenceMinor = Math.round(
    asNum(ln["reference_minor"], meta?.referencePriceCr ? meta.referencePriceCr * 100 : 0),
  );
  const note = asStr(ln["note"], "");
  return {
    good,
    label: asStr(ln["label"], meta?.label ?? good),
    qty,
    movableQty: Math.max(0, Math.trunc(asNum(ln["movable_qty"], 0))),
    unit: asStr(ln["unit"], meta?.ledgerUnit ?? "t"),
    massKg,
    ...(category ? { category } : {}),
    ...(stowage ? { stowage } : {}),
    unitMassKg,
    unitVolumeL,
    volumeL,
    ...(referenceMinor > 0 ? { referenceMinor } : {}),
    ...(note ? { note } : {}),
    avgCostMinor,
    avgCostText,
    totalCostMinor,
    totalCostText,
    costSource,
    isSupply,
    ...("handing_over_qty" in ln ? { handingOverQty: asNum(ln["handing_over_qty"], 0) } : {}),
    ...("bid_here" in ln ? { bidHere: parseBidHere(ln["bid_here"]) } : {}),
  };
}

/**
 * Decodes `ship.stowage` as `tacsim::port::ship::hull_stowage_json` writes it:
 * `cargo_kg` / `cargo_limit_kg`, `cargo_l` / `cargo_limit_l`, `tank_kg` /
 * `tank_limit_kg`, `stores_days` / `stores_limit_days`, enriched `items[]`
 * (mass, volume, cost basis, catalog note) and `supplies[]`. A limit the
 * server reports as 0 (no such compartment) reads as 1 so gauges never divide
 * by zero.
 */
export function parseStowageNode(
  nodeVal: unknown,
  goodsLookup?: ReadonlyMap<string, StowageGoodMeta>,
): StowageSnapshot | null {
  const node = asObj(nodeVal);
  if (!node) return null;
  const cargoLines: CargoLine[] = [];
  const linesArr = asArr(node["items"]) ?? asArr(node["cargo"]) ?? asArr(node["lines"]);
  if (linesArr) {
    for (const lnVal of linesArr) {
      const parsed = parseStowageItem(lnVal, goodsLookup, false);
      if (parsed) cargoLines.push(parsed);
    }
  }
  const supplyLines: CargoLine[] = [];
  const suppliesArr = asArr(node["supplies"]);
  if (suppliesArr) {
    for (const lnVal of suppliesArr) {
      const parsed = parseStowageItem(lnVal, goodsLookup, true);
      if (parsed) supplyLines.push(parsed);
    }
  }
  const rawVault = node["vault_id"];
  const vaultId =
    typeof rawVault === "number" && Number.isFinite(rawVault) && rawVault > 0
      ? Math.trunc(rawVault)
      : null;
  const charterLocked = node["charter_locked"] === true;
  return {
    vaultId,
    charterLocked,
    staysAboard: asStr(node["stays_aboard"]) || null,
    cargoKg: asNum(node["cargo_kg"], 0),
    cargoMaxKg: Math.max(
      1,
      asNum(
        node["cargo_limit_kg"],
        asNum(node["mass_limit_kg"], asNum(node["cargo_max_kg"], 0)),
      ),
    ),
    cargoL: asNum(node["cargo_l"], 0),
    cargoMaxL: Math.max(1, asNum(node["cargo_limit_l"], asNum(node["cargo_max_l"], 0))),
    propellantKg: asNum(node["tank_kg"], asNum(node["propellant_kg"], 0)),
    propellantMaxKg: Math.max(
      1,
      asNum(
        node["tank_limit_kg"],
        asNum(node["propellant_max_kg"], asNum(node["tank_max_kg"], 0)),
      ),
    ),
    provisionsCrewDays: asNum(node["stores_days"], asNum(node["provisions_crew_days"], 0)),
    provisionsMaxCrewDays: Math.max(
      1,
      asNum(
        node["stores_limit_days"],
        asNum(node["provisions_max_crew_days"], asNum(node["stores_max_days"], 0)),
      ),
    ),
    cargoLines,
    supplyLines,
  };
}

export function decodeTacsimRoomAmbient(view: RoomView | null): DecodedRoomAmbient {
  const amb = view?.ambient ? asObj(view.ambient) : null;
  const atlas = amb ? asObj(amb["atlas"]) : null;
  const tac = amb ? asObj(amb["tacsim"]) : null;
  const occ = amb ? asObj(amb["occupants"]) : null;

  const dockedHulls: DockedHullSummary[] = [];
  const dhArr = tac ? asArr(tac["docked_hulls"]) : null;
  if (dhArr) {
    for (const hVal of dhArr) {
      const h = asObj(hVal);
      if (!h) continue;
      dockedHulls.push({
        id: asStr(h["id"]),
        name: asStr(h["name"]),
        mark: asStr(h["mark"]),
        unit: asStr(h["unit"], "dray"),
        captain: asStr(h["captain"]),
        yours: asBool(h["yours"], false),
      });
    }
  }

  const simSlots: SimulatorSlotInfo[] = [];
  const slotsArr = tac ? asArr(tac["slots"]) : null;
  if (slotsArr) {
    for (const sVal of slotsArr) {
      const s = asObj(sVal);
      if (!s) continue;
      simSlots.push({
        index: Math.trunc(asNum(s["index"], 0)),
        team: asStr(s["team"], "red"),
        pilotName: asStr(s["pilot_name"], asStr(s["name"])),
        unit: asStr(s["unit"], "line_tank"),
        seated: asBool(s["seated"], false),
      });
    }
  }

  // Server (`crates/mush-npc/src/module.rs:4570-4589`) consolidates room occupants under
  // `ambient.occupants.{npcs, dormant, players, things}`; fall back to legacy top-level keys.
  const playerIds = parseIdSet(occ ? occ["players"] : amb?.["players"]);
  const npcIds = parseIdSet(occ ? occ["npcs"] : amb?.["npcs"]);
  const thingIds = parseIdSet(occ ? occ["things"] : amb?.["things"]);
  const dormantNpcIds = parseIdSet(
    occ ? (occ["dormant"] ?? occ["dormant_npcs"]) : amb?.["dormant_npcs"],
  );
  const hasOccupantsManifest =
    occ !== null ||
    playerIds.size > 0 ||
    npcIds.size > 0 ||
    thingIds.size > 0 ||
    dormantNpcIds.size > 0;

  return {
    atlasPack: atlas
      ? asStr(atlas["pack"]) || asStr(atlas["neighborhood_pack"]) || null
      : null,
    atlasEntry: atlas ? asStr(atlas["entry"]) || null : null,
    atlasSurface: atlas ? asStr(atlas["surface"]) || null : null,
    hasOccupantsManifest,
    playerIds,
    npcIds,
    thingIds,
    dormantNpcIds,
    tacsimMode: tac ? asStr(tac["mode"]) || null : null,
    unit: tac ? asStr(tac["unit"]) || null : null,
    roomTemplateId: tac
      ? asStr(tac["room"]) || asStr(tac["room_template_id"]) || null
      : null,
    hullId: tac ? asStr(tac["hull_id"]) || null : null,
    hullName: tac ? asStr(tac["hull_name"]) || null : null,
    mark: tac ? asStr(tac["mark"]) || null : null,
    classWord: tac ? asStr(tac["class"], "Dray") || null : null,
    port: tac ? asStr(tac["port"]) || null : null,
    portEntry: tac ? asStr(tac["port_entry"]) || null : null,
    docked: tac ? asBool(tac["docked"], true) : true,
    settledPad: tac ? asBool(tac["settled_pad"], false) : false,
    rigs:
      asArr(tac?.["rigs"])?.flatMap((raw) => {
        const rig = asObj(raw);
        return typeof rig?.["slot"] === "number" ? [{ slot: rig["slot"], state: asStr(rig["state"]) }] : [];
      }) ?? null,
    ownHull: tac ? asStr(tac["own_hull"]) || null : null,
    ownHullName: tac ? asStr(tac["own_hull_name"]) || null : null,
    ownHullDockedHere: tac ? asBool(tac["own_hull_docked_here"], false) : false,
    dockedCount: tac ? Math.trunc(asNum(tac["docked_count"], dockedHulls.length)) : 0,
    dockedHulls,
    stowage: tac ? parseStowageNode(tac["stowage"]) : null,
    ownStowage: tac ? parseStowageNode(tac["own_stowage"]) : null,
    simMatchState: tac ? asStr(tac["match_state"]) || null : null,
    simAiFill: tac ? Math.trunc(asNum(tac["ai_fill"], 0)) : 0,
    simMyTeam: tac ? asStr(tac["my_team"]) || null : null,
    simMyUnit: tac ? asStr(tac["my_unit"]) || null : null,
    simInPod: tac ? asBool(tac["in_pod"], false) : false,
    simSlots,
    hasShipSim: tac ? asBool(tac["has_ship_sim"], false) : false,
    shipSimRigName: tac ? asStr(tac["rig_name"]) || null : null,
    shipSimMaxPods: tac ? Math.trunc(asNum(tac["max_pods"], 2)) : 2,
    shipSimRelayDelayS: tac ? Math.trunc(asNum(tac["relay_delay_s"], 0)) : 0,
    shipSimLastDebrief: tac ? decodeShipSimDebrief(tac["last_debrief"]) : null,
  };
}

export function resolveShipCompartmentFromRoom(
  view: RoomView | null,
  decoded: DecodedRoomAmbient,
  tpl: ShipUnitTemplate,
): string | null {
  if (!view) return null;
  if (decoded.tacsimMode === "interior" && decoded.roomTemplateId) {
    return decoded.roomTemplateId;
  }
  const trimmed = view.name.trim().toLowerCase();
  if (!trimmed) return null;
  for (const [key, comp] of tpl.compartments) {
    const cname = comp.name.toLowerCase();
    if (trimmed.endsWith(` - ${cname}`) || trimmed.endsWith(` — ${cname}`)) {
      return key;
    }
  }
  return null;
}

export function resolveStationPackAndEntry(
  view: RoomView | null,
  decoded: DecodedRoomAmbient,
  loadedPack: AtlasNeighborhoodPack,
): { desiredPackId: string; entryId: string | null } {
  let desiredPackId = decoded.atlasPack ?? loadedPack.packId;
  if (!decoded.atlasPack && view) {
    const rn = view.name.trim().toLowerCase();
    if (
      rn === "simulator lobby" ||
      rn === "red room" ||
      rn === "blue room" ||
      rn === "welcome hall"
    ) {
      desiredPackId = "neighborhood.ooc_area";
    }
  }

  if (decoded.atlasEntry) {
    return { desiredPackId, entryId: decoded.atlasEntry };
  }
  if (view) {
    const trimmed = view.name.trim().toLowerCase();
    for (const [entryId, room] of loadedPack.rooms) {
      if (room.name.toLowerCase() === trimmed) {
        return { desiredPackId, entryId };
      }
    }
  }
  return { desiredPackId, entryId: null };
}

function looksLikeInanimateFixture(name: string): boolean {
  const low = name.toLowerCase();
  return (
    low.includes("pod ") ||
    low.includes("selector") ||
    low.includes("board") ||
    low.includes("screen") ||
    low.includes("slate") ||
    low.includes("locker") ||
    low.includes("bunk") ||
    low.includes("couch") ||
    low.includes("console") ||
    low.includes("hatch") ||
    low.includes("door") ||
    low.startsWith("rig ")
  );
}

export function filterVisibleRoomActors(
  view: RoomView | null,
  decoded: DecodedRoomAmbient,
  selfActorId: string | null,
  pack: AtlasNeighborhoodPack | null,
  extraDockedHulls?: ReadonlyArray<DockedHullSummary>,
): VisibleRoomActor[] {
  if (!view) return [];
  const dockedHullIds = new Set<string>();
  const dockedHullNames = new Set<string>();
  if (decoded.ownHull) dockedHullIds.add(decoded.ownHull);
  if (decoded.ownHullName) dockedHullNames.add(decoded.ownHullName.toLowerCase());
  for (const dh of decoded.dockedHulls) {
    if (dh.id) dockedHullIds.add(dh.id);
    if (dh.name) dockedHullNames.add(dh.name.toLowerCase());
  }
  if (extraDockedHulls) {
    for (const dh of extraDockedHulls) {
      if (dh.id) dockedHullIds.add(dh.id);
      if (dh.name) dockedHullNames.add(dh.name.toLowerCase());
    }
  }

  const hasAuthoritativeTyping =
    decoded.hasOccupantsManifest ||
    decoded.thingIds.size > 0 ||
    decoded.playerIds.size > 0 ||
    decoded.npcIds.size > 0 ||
    decoded.dormantNpcIds.size > 0;
  const isBerthGallery =
    decoded.tacsimMode === "berth_gallery" ||
    (decoded.atlasEntry?.toLowerCase().includes("berth_gallery") ?? false);

  const out: VisibleRoomActor[] = [];
  for (const item of view.contents) {
    if (!item.id) continue;
    if (selfActorId && item.id === selfActorId) continue;
    if (decoded.dormantNpcIds.has(item.id) || decoded.thingIds.has(item.id)) continue;

    const seedNpc = pack?.seedNpcs.find(
      (n) => n.name.toLowerCase() === item.name.toLowerCase(),
    );
    if (seedNpc && !seedNpc.enabled) continue;

    const isNpc = decoded.npcIds.has(item.id) || Boolean(seedNpc?.enabled);
    const isPlayer = decoded.playerIds.has(item.id);

    if (!isNpc && !isPlayer) {
      if (
        dockedHullIds.has(item.id) ||
        dockedHullNames.has(item.name.toLowerCase()) ||
        hasAuthoritativeTyping ||
        isBerthGallery ||
        looksLikeInanimateFixture(item.name)
      ) {
        continue;
      }
    }

    out.push({
      id: item.id,
      name: item.name,
      isNpc,
      isMale: seedNpc ? seedNpc.isMale : inferIsMale(item.name, null),
      shortDesc: seedNpc?.shortDesc ?? "",
    });
  }
  return out;
}

export function extractRoomDescriptionPlain(view: RoomView | null): string {
  if (!view) return "";
  return plainText(view.desc);
}

export function findSeedNpcByName(
  pack: AtlasNeighborhoodPack,
  name: string,
): AtlasNpcSeedDef | undefined {
  const low = name.toLowerCase();
  return pack.seedNpcs.find((n) => n.name.toLowerCase() === low);
}

export function buildFallbackFreeport(): AtlasNeighborhoodPack {
  const pack: AtlasNeighborhoodPack = {
    packId: "neighborhood.ceres_freeport",
    name: "Ceres Freeport",
    floors: new Map([
      [0, { index: 0, name: "Freight Deck", zOffsetM: 0, heightM: 6 }],
      [1, { index: 1, name: "Public Deck", zOffsetM: 6, heightM: 4.5 }],
      [2, { index: 2, name: "Upper Offices", zOffsetM: 10.5, heightM: 4.2 }],
    ]),
    rooms: new Map(),
    exits: [],
    features: [],
    seedNpcs: [
      {
        entryId: "npc.ilse",
        name: "Ilse Oduya-Brandt",
        roomId: "room.c05_registry",
        shortDesc: "Co-op First Captain registrar",
        enabled: true,
        isMale: false,
      },
      {
        entryId: "npc.margit",
        name: "Margit Søndergaard",
        roomId: "room.c07_exchange",
        shortDesc: "Freeport Commodity Exchange factor",
        enabled: true,
        isMale: false,
      },
      {
        entryId: "npc.dov",
        name: "Dov Akintola",
        roomId: "room.c06_chandlery",
        shortDesc: "Co-op chandler & bunkering clerk",
        enabled: true,
        isMale: true,
      },
    ],
    seedItems: [],
  };

  const addRoom = (
    entryId: string,
    name: string,
    floorIndex: number,
    minX: number,
    minY: number,
    maxX: number,
    maxY: number,
    shortDesc: string,
  ): void => {
    pack.rooms.set(entryId, {
      entryId,
      name,
      shortDesc,
      desc: shortDesc,
      floorIndex,
      minX,
      minY,
      maxX,
      maxY,
      lighting: "steady",
      details: {},
    });
  };

  addRoom("room.c01_berth_gallery", "Visiting Berth Gallery", 1, 110, 110, 210, 125, "Armorglass gallery above the floodlit ship cradles.");
  addRoom("room.c02_pressure", "Pressure Lobby", 1, 110, 125, 140, 140, "Inner airlock lobby leading from the Berth Gallery.");
  addRoom("room.c03_arrivals", "Port Watch Arrivals", 1, 110, 140, 140, 165, "Customs counter, Council notices, and stair to the freight deck.");
  addRoom("room.c04_concourse", "Freeport Concourse", 1, 140, 140, 175, 165, "Wide public arcade connecting Registry, Chandlery, and Exchange.");
  addRoom("room.c05_registry", "Registry & Co-op Desk", 1, 110, 165, 140, 190, "Joint counter for the Belt Registry and First Captain charters.");
  addRoom("room.c06_chandlery", "Co-op Chandlery", 1, 140, 165, 175, 190, "Voyage provisions cases and Occator reaction-mass bunkering.");
  addRoom("room.c07_exchange", "Exchange Hall", 1, 175, 140, 210, 165, "Live commodity asks, standing bids, and clearing house boards.");
  addRoom("room.c08_dockmaster", "Dockmaster's Office", 0, 110, 140, 140, 165, "Sailing plan clearances and berth assignments.");

  const addExit = (
    entryId: string,
    fromRoom: string,
    toRoom: string,
    fwdLbl: string,
    fwdCmd: string,
    revLbl: string,
    revCmd: string,
    mode = "door",
  ): void => {
    pack.exits.push({
      entryId,
      fromRoom,
      toRoom,
      forwardLabel: fwdLbl,
      forwardCommand: fwdCmd,
      reverseLabel: revLbl,
      reverseCommand: revCmd,
      mode,
      locked: false,
      hidden: false,
      dzM: 0,
      portalA: null,
      portalB: null,
    });
  };

  addExit("exit.c01_c02", "room.c01_berth_gallery", "room.c02_pressure", "Pressure Lobby", "n", "Berth Gallery", "s");
  addExit("exit.c02_c03", "room.c02_pressure", "room.c03_arrivals", "Arrivals", "n", "Pressure Lobby", "s");
  addExit("exit.c03_c04", "room.c03_arrivals", "room.c04_concourse", "Concourse", "e", "Arrivals", "w");
  addExit("exit.c03_c05", "room.c03_arrivals", "room.c05_registry", "Registry", "n", "Arrivals", "s");
  addExit("exit.c04_c06", "room.c04_concourse", "room.c06_chandlery", "Chandlery", "n", "Concourse", "s");
  addExit("exit.c04_c07", "room.c04_concourse", "room.c07_exchange", "Exchange", "e", "Concourse", "w");
  addExit("exit.c03_c08", "room.c03_arrivals", "room.c08_dockmaster", "Freight Stair", "d", "Arrivals", "u", "stair");

  return pack;
}

export function buildFallbackOocArea(): AtlasNeighborhoodPack {
  const pack: AtlasNeighborhoodPack = {
    packId: "neighborhood.ooc_area",
    name: "OOC Simulator Center",
    floors: new Map([[0, { index: 0, name: "Main Floor", zOffsetM: 0, heightM: 4.5 }]]),
    rooms: new Map(),
    exits: [],
    features: [],
    seedNpcs: [],
    seedItems: [],
  };

  const addRoom = (
    entryId: string,
    name: string,
    minX: number,
    minY: number,
    maxX: number,
    maxY: number,
    shortDesc: string,
  ): void => {
    pack.rooms.set(entryId, {
      entryId,
      name,
      shortDesc,
      desc: shortDesc,
      floorIndex: 0,
      minX,
      minY,
      maxX,
      maxY,
      lighting: "steady",
      details: {},
    });
  };

  addRoom("room.welcome_hall", "Welcome Hall", 95, 65, 117, 85, "OOC arrival hall with transit gate to Ceres Freeport.");
  addRoom("room.simulator_lobby", "Simulator Lobby", 117, 65, 145, 85, "6v6 tactical arena roster console and team ready room.");
  addRoom("room.sim_red", "Red Room", 117, 85, 145, 105, "Six Red Team armored cockpit simulator pods.");
  addRoom("room.sim_blue", "Blue Room", 117, 45, 145, 65, "Six Blue Team armored cockpit simulator pods.");

  pack.exits.push(
    {
      entryId: "exit.hall_sim",
      fromRoom: "room.welcome_hall",
      toRoom: "room.simulator_lobby",
      forwardLabel: "Simulator Lobby",
      forwardCommand: "simulator",
      reverseLabel: "Welcome Hall",
      reverseCommand: "w",
      mode: "door",
      locked: false,
      hidden: false,
      dzM: 0,
      portalA: null,
      portalB: null,
    },
    {
      entryId: "exit.sim_red",
      fromRoom: "room.simulator_lobby",
      toRoom: "room.sim_red",
      forwardLabel: "Red Room",
      forwardCommand: "red",
      reverseLabel: "Simulator Lobby",
      reverseCommand: "lobby",
      mode: "door",
      locked: false,
      hidden: false,
      dzM: 0,
      portalA: null,
      portalB: null,
    },
    {
      entryId: "exit.sim_blue",
      fromRoom: "room.simulator_lobby",
      toRoom: "room.sim_blue",
      forwardLabel: "Blue Room",
      forwardCommand: "blue",
      reverseLabel: "Simulator Lobby",
      reverseCommand: "lobby",
      mode: "door",
      locked: false,
      hidden: false,
      dzM: 0,
      portalA: null,
      portalB: null,
    },
  );

  pack.seedItems.push({
    entryId: "item.simulator_selector",
    name: "Simulator Selector",
    roomId: "room.simulator_lobby",
    desc: "Team & unit chassis selector console.",
    isInterior: false,
  });
  for (let i = 1; i <= 6; i++) {
    pack.seedItems.push({
      entryId: `item.red_pod_${i}`,
      name: `Red Pod ${i}`,
      roomId: "room.sim_red",
      desc: "Simulator cockpit pod",
      isInterior: true,
    });
    pack.seedItems.push({
      entryId: `item.blue_pod_${i}`,
      name: `Blue Pod ${i}`,
      roomId: "room.sim_blue",
      desc: "Simulator cockpit pod",
      isInterior: true,
    });
  }
  return pack;
}

export function buildFallbackDray(unitId = "tacsim.unit.dray"): ShipUnitTemplate {
  const norm = normalizeUnitId(unitId);
  const tpl: ShipUnitTemplate = {
    unitId: norm,
    label: norm.includes("dray_p") ? "Dray-P Prospector" : "Dray-class bulk hauler",
    compartments: new Map(),
    exits: [
      { from: "airlock", to: "passage", forwardLabel: "Central Passage", forwardCommand: "aft", reverseLabel: "Airlock", reverseCommand: "fore" },
      { from: "passage", to: "crew", forwardLabel: "Crew Compartment", forwardCommand: "aft", reverseLabel: "Central Passage", reverseCommand: "fore" },
      { from: "passage", to: "bridge", forwardLabel: "Bridge", forwardCommand: "u", reverseLabel: "Central Passage", reverseCommand: "d" },
      { from: "passage", to: "hold", forwardLabel: "Cargo Hold", forwardCommand: "d", reverseLabel: "Central Passage", reverseCommand: "u" },
      { from: "hold", to: "engineering", forwardLabel: "Engineering Access", forwardCommand: "aft", reverseLabel: "Cargo Hold", reverseCommand: "fore" },
    ],
    isFallback: true,
  };

  const bounds = getStandardDrayCompartmentBounds();
  const labels: Record<string, { name: string; shortDesc: string }> = {
    airlock: { name: "Airlock", shortDesc: "Two-person lock, scuffed white, suit locker & outer seal." },
    passage: { name: "Central Passage", shortDesc: "Pressurised spine of grab-rails, cable trays & manifest slate." },
    crew: { name: "Crew Compartment", shortDesc: "Two curtained bunks, fold-down galley & water still." },
    bridge: { name: "Bridge", shortDesc: "Two crash couches before flat displays, holo-tank & Class 0 ROM." },
    hold: { name: "Cargo Hold", shortDesc: "100 t / 120 m³ bulk bay under blue work lights." },
    engineering: { name: "Engineering Access", shortDesc: "Reactor buses, coolant manifold & drive bulkhead." },
    bay: { name: "Vehicle Bay", shortDesc: "Stern ramp & cradles for Prospector Rigs 1 & 2." },
  };

  for (const [key, b] of Object.entries(bounds)) {
    if (key === "bay" && !norm.includes("dray_p")) continue;
    const meta = labels[key] ?? { name: key, shortDesc: "" };
    tpl.compartments.set(key, {
      id: key,
      name: meta.name,
      shortDesc: meta.shortDesc,
      desc: meta.shortDesc,
      localCenter: { ...b.center },
      localSize: { ...b.size },
      details: {},
    });
  }

  if (tpl.compartments.has("bay")) {
    tpl.exits.push({
      from: "hold",
      to: "bay",
      forwardLabel: "Vehicle Bay",
      forwardCommand: "+tv/bay in",
      reverseLabel: "Cargo Hold",
      reverseCommand: "+tv/bay out",
      isStaticAction: true,
    });
  }
  return tpl;
}

export type NavWalkerScope = "station" | "ship";

export interface QueuedNavHop {
  readonly scope: NavWalkerScope;
  readonly fromRoom: string;
  readonly targetRoom: string;
  readonly command: string;
}

export interface NavRoomUpdateResult {
  readonly acknowledgedTarget: string | null;
  readonly nextHopToSend: QueuedNavHop | null;
  readonly canceledOnMismatch: boolean;
}

export const NAV_HOP_IN_FLIGHT_TIMEOUT_MS = 3500;

/**
 * Room-bound single-hop navigation queue (EXT-P1-6):
 * - Every queued hop is bound to its expected `fromRoom` and `scope`.
 * - At most ONE hop is ever dispatched on the wire at a time.
 * - Subsequent hops advance ONLY after an authoritative room update confirms the
 *   in-flight hop's `targetRoom` AND matches the next hop's `fromRoom`.
 * - Any mismatched room update, scope/pack change, timeout, or unrelated player
 *   action immediately cancels all remaining queued hops.
 */
export class RoomBoundNavWalker {
  private _inFlight: QueuedNavHop | null = null;
  private _inFlightSentAtMs = -10_000;
  private readonly _queue: QueuedNavHop[] = [];

  get inFlight(): QueuedNavHop | null {
    return this._inFlight;
  }

  get inFlightTarget(): string | null {
    return this._inFlight?.targetRoom ?? null;
  }

  get inFlightSentAtMs(): number {
    return this._inFlightSentAtMs;
  }

  get queuedCount(): number {
    return this._queue.length;
  }

  get queuedHops(): readonly QueuedNavHop[] {
    return this._queue;
  }

  hasInFlight(nowMs: number): boolean {
    return (
      this._inFlight !== null &&
      nowMs - this._inFlightSentAtMs < NAV_HOP_IN_FLIGHT_TIMEOUT_MS
    );
  }

  expireIfStale(nowMs: number): boolean {
    if (
      this._inFlight !== null &&
      nowMs - this._inFlightSentAtMs >= NAV_HOP_IN_FLIGHT_TIMEOUT_MS
    ) {
      this.cancel();
      return true;
    }
    return false;
  }

  cancel(): void {
    this._inFlight = null;
    this._inFlightSentAtMs = -10_000;
    this._queue.length = 0;
  }

  setExternalInFlightTarget(
    scope: NavWalkerScope,
    fromRoom: string,
    targetRoom: string | null,
    sentAtMs: number,
  ): void {
    if (!targetRoom) {
      this.cancel();
      return;
    }
    this._inFlight = { scope, fromRoom, targetRoom, command: "" };
    this._inFlightSentAtMs = sentAtMs;
    this._queue.length = 0;
  }

  setExternalInFlightSentAtMs(sentAtMs: number): void {
    this._inFlightSentAtMs = sentAtMs;
  }

  /**
   * Plan a room-bound path starting at `currentServerRoom` and dispatch AT MOST ONE hop.
   * When a hop is already in flight, sends NOTHING (`null`).
   */
  planAndDispatchOne(
    scope: NavWalkerScope,
    currentServerRoom: string,
    hops: ReadonlyArray<{ command: string; targetRoom: string }>,
    nowMs: number,
  ): QueuedNavHop | null {
    this.expireIfStale(nowMs);
    if (this.hasInFlight(nowMs)) {
      return null;
    }
    this._queue.length = 0;
    if (!currentServerRoom || hops.length === 0) {
      return null;
    }
    let prev = currentServerRoom;
    const bound: QueuedNavHop[] = [];
    for (const h of hops) {
      if (!h.command || !h.targetRoom) {
        this.cancel();
        return null;
      }
      bound.push({
        scope,
        fromRoom: prev,
        targetRoom: h.targetRoom,
        command: h.command,
      });
      prev = h.targetRoom;
    }
    const first = bound[0]!;
    if (first.fromRoom !== currentServerRoom) {
      return null;
    }
    this._inFlight = first;
    this._inFlightSentAtMs = nowMs;
    for (let i = 1; i < bound.length; i++) {
      this._queue.push(bound[i]!);
    }
    return first;
  }

  /**
   * Replace queued continuation hops behind an already-in-flight hop without sending
   * anything immediately. Each hop is bound to its expected source room starting from
   * `inFlight.targetRoom` and discarded if `inFlight.targetRoom` is not confirmed.
   */
  replaceQueuedTailWhileInFlight(
    scope: NavWalkerScope,
    hopsFromInFlightTarget: ReadonlyArray<{ command: string; targetRoom: string }>,
    nowMs: number,
  ): void {
    this.expireIfStale(nowMs);
    if (!this._inFlight || this._inFlight.scope !== scope) {
      return;
    }
    this._queue.length = 0;
    let prev = this._inFlight.targetRoom;
    for (const h of hopsFromInFlightTarget) {
      if (!h.command || !h.targetRoom) {
        this._queue.length = 0;
        return;
      }
      this._queue.push({
        scope,
        fromRoom: prev,
        targetRoom: h.targetRoom,
        command: h.command,
      });
      prev = h.targetRoom;
    }
  }

  /**
   * Handle an authoritative room update from the server.
   * Advances at most ONE next queued hop ONLY if `(scope, confirmedRoom)` matches
   * `inFlight` AND the next queued hop's `(scope, fromRoom)`. Otherwise cancels all
   * remaining queued hops.
   */
  onAuthoritativeRoomUpdate(
    scope: NavWalkerScope,
    confirmedRoom: string,
    nowMs: number,
    allowAdvance = true,
  ): NavRoomUpdateResult {
    const prev = this._inFlight;
    if (!prev) {
      this._queue.length = 0;
      return {
        acknowledgedTarget: null,
        nextHopToSend: null,
        canceledOnMismatch: false,
      };
    }

    if (prev.scope !== scope || prev.targetRoom !== confirmedRoom) {
      this.cancel();
      return {
        acknowledgedTarget: null,
        nextHopToSend: null,
        canceledOnMismatch: true,
      };
    }

    this._inFlight = null;
    this._inFlightSentAtMs = -10_000;

    if (!allowAdvance) {
      this._queue.length = 0;
      return {
        acknowledgedTarget: confirmedRoom,
        nextHopToSend: null,
        canceledOnMismatch: false,
      };
    }

    const next = this._queue.shift() ?? null;
    if (!next) {
      return {
        acknowledgedTarget: confirmedRoom,
        nextHopToSend: null,
        canceledOnMismatch: false,
      };
    }

    if (next.scope !== scope || next.fromRoom !== confirmedRoom || !next.command) {
      this.cancel();
      return {
        acknowledgedTarget: confirmedRoom,
        nextHopToSend: null,
        canceledOnMismatch: true,
      };
    }

    this._inFlight = next;
    this._inFlightSentAtMs = nowMs;
    return {
      acknowledgedTarget: confirmedRoom,
      nextHopToSend: next,
      canceledOnMismatch: false,
    };
  }
}

export type QuickActionTone = "default" | "quest" | "ready" | "warn" | "recover";

export type QuickActionItem = {
  label: string;
  action: string;
  accent?: boolean;
  tone?: QuickActionTone;
};

export type DockedStepAshoreReason = "arrived" | "buy_cargo" | "clear_hold" | "refit";

export interface QuickActionQuestContext {
  wantsEnroll?: boolean;
  wantsRefit?: boolean;
  refitHoldBlocked?: boolean;
  wantsMiningLaunch?: boolean;
  needsRigRecovery?: boolean;
  /** Brings that rig home. */
  recoverCommand?: string;
  oreHoldReady?: boolean;
  /** The ship stands on the pad of a landing site: her lock is sealed. */
  onPad?: boolean;
  /** The next act of the mining quest there. */
  padStep?: PadStep | null;
  /** The next step is the prospecting license, or the lease of a rig. */
  wantsLicense?: boolean;
  wantsRig?: boolean;
  /** The next step is an order at the works of this port. */
  wantsWorks?: boolean;
  needsOriginRestock?: boolean;
  dockedAtStationPort?: boolean;
  stepAshoreReason?: DockedStepAshoreReason | null;
  wantsTrade?: boolean;
  wantsSailing?: boolean;
  hasVehicleBay?: boolean;
  /** The plan of the way to the landing site of the mining quest. */
  planSite?: { label: string; command: string } | null;
  /** Estimated gross credit payout (whole credits) for cargo sellable at the currently docked station port. */
  dockedLocalCargoSellCr?: number;
  /** What the ship is short of for the next passage, as the server counts it, when aboard & docked at a station port without a quest override. */
  dockedRouteSupplyDeficit?: { kind: "fuel" | "stores"; addAmount: number } | null;
}

function recoverRigItem(questCtx: QuickActionQuestContext): QuickActionItem {
  const action = questCtx.recoverCommand ?? recoverRigCommand(null);
  return { label: `[!] Recover Rig ${/\d+/.exec(action)?.[0] ?? ""}`, action, accent: true, tone: "recover" };
}

function dockedCommercialStepAshoreAction(questCtx?: QuickActionQuestContext): QuickActionItem | null {
  if (!questCtx) return null;
  if ((questCtx.dockedLocalCargoSellCr ?? 0) > 0) {
    return {
      label: `Step Ashore — Sell ~${questCtx.dockedLocalCargoSellCr}cr`,
      action: "+ship/leave",
      accent: true,
      tone: "ready",
    };
  }
  if (questCtx.dockedRouteSupplyDeficit && questCtx.dockedRouteSupplyDeficit.addAmount > 0) {
    const def = questCtx.dockedRouteSupplyDeficit;
    return {
      label:
        def.kind === "fuel"
          ? `Step Ashore (Refuel +${def.addAmount}t)`
          : `Step Ashore (Restock +${def.addAmount}d)`,
      action: "+ship/leave",
      accent: true,
      tone: "warn",
    };
  }
  return null;
}

function stepAshoreQuickAction(reason: DockedStepAshoreReason): QuickActionItem {
  switch (reason) {
    case "clear_hold":
      return {
        label: "[!] Step Ashore (Clear Hold)",
        action: "+ship/leave",
        accent: true,
        tone: "warn",
      };
    case "buy_cargo":
      return {
        label: "[!] Step Ashore (Buy Cargo)",
        action: "+ship/leave",
        accent: true,
        tone: "warn",
      };
    case "refit":
      return {
        label: "[Q] Step Ashore (Refit Dray-P)",
        action: "+ship/leave",
        accent: true,
        tone: "ready",
      };
    case "arrived":
      return {
        label: "[Q] Step Ashore (+ship/leave)",
        action: "+ship/leave",
        accent: true,
        tone: "ready",
      };
  }
}

/**
 * Normalize a location slug, pack id, port entry, or venue word into a canonical
 * `+helm/dock` target across all 12 corridor venues (`ceres`, `stickney`, `luna`,
 * `deimos`, `titan`, `commons`, `kerwan`, `ahuna`, `juling`, `occator`,
 * `rheasilvia`, `urvara`).
 */
export function normalizePortVenueTarget(raw: string | null | undefined): string | null {
  if (!raw) return null;
  const low = raw.trim().toLowerCase();
  if (!low) return null;
  if (low.includes("rheasilvia")) return "rheasilvia";
  if (low.includes("commons")) return "commons";
  if (low.includes("kerwan")) return "kerwan";
  if (low.includes("ahuna")) return "ahuna";
  if (low.includes("juling")) return "juling";
  if (low.includes("occator")) return "occator";
  if (low.includes("urvara")) return "urvara";
  if (low.includes("stickney") || low.includes("phobos")) return "stickney";
  if (low.includes("aitken") || low.includes("luna")) return "luna";
  if (low.includes("voltaire") || low.includes("deimos")) return "deimos";
  if (low.includes("ligeia") || low.includes("titan")) return "titan";
  if (low.includes("ceres") || low.includes("freeport")) return "ceres";
  const stripped = low.replace(/^neighborhood\./, "").replace(/_port$/, "");
  if (/^[a-z0-9_-]+$/.test(stripped) && stripped !== "ooc_area" && stripped !== "neighborhood") {
    return stripped;
  }
  return null;
}

export function resolveDynamicDockTarget(sources: {
  cockpitSiteId?: string | null;
  ambientPort?: string | null;
  ambientPortEntry?: string | null;
  tradeHullPort?: string | null;
  tradeVenueId?: string | null;
  stationPackId?: string | null;
  selectedDestination?: string | null;
}): string {
  const ordered = [
    sources.cockpitSiteId,
    sources.ambientPort,
    sources.ambientPortEntry,
    sources.tradeHullPort,
    sources.tradeVenueId,
    sources.selectedDestination,
    sources.stationPackId,
  ];
  for (const cand of ordered) {
    const norm = normalizePortVenueTarget(cand);
    if (norm) return norm;
  }
  return "ceres";
}

/** The quick bar aboard a ship on a pad. Nothing on it leads ashore, and Occator leases no rig there. */
function padQuickActions(comp: string, isSeatedAtHelm: boolean, questCtx: QuickActionQuestContext): QuickActionItem[] {
  const hasBay = questCtx.hasVehicleBay !== false;
  const step = questCtx.padStep;
  const inBay = comp.includes("bay");
  const onBridge = isSeatedAtHelm || comp.includes("bridge");
  const next: QuickActionItem[] = step?.command
    ? [{ label: `[Q] ${step.label}`, action: step.command, accent: true, tone: step.home ? "ready" : "quest" }]
    : questCtx.needsRigRecovery && !step
      ? [recoverRigItem(questCtx)]
      : !step && inBay
        ? [{ label: "Launch Rig 1", action: "+tv/1 launch go", accent: true }]
        : [];
  return [
    // The flight home is planned on the bridge.
    ...(step?.home && !onBridge ? [{ ...GO_TO_BRIDGE, accent: true, tone: "ready" as const }] : next),
    ...(hasBay && !inBay ? [{ ...GO_TO_BAY }] : []),
    ...(!onBridge && !step?.home ? [{ ...GO_TO_BRIDGE }] : []),
    ...(inBay ? [{ label: "Rig Status", action: "+tv" }, { label: "Back to Hold", action: "+tv/bay out" }] : []),
    ...(isSeatedAtHelm ? [{ label: "Stand From Helm", action: "ui:stand_helm" }] : onBridge ? [{ label: "Take Bridge Helm", action: "ui:sit_helm" }] : []),
    ...(onBridge ? [{ label: "Sailing Plan", action: "ui:open_sailing" }] : []),
    { label: "Ship Status", action: "+ship" },
  ];
}

export function contextualQuickActions(
  roomEntryOrComp: string | null,
  isAboardShip: boolean,
  isSeatedAtHelm: boolean,
  dockTarget = "ceres",
  packId = "neighborhood.ceres_freeport",
  questCtx?: QuickActionQuestContext,
): QuickActionItem[] {
  const safeDock = normalizePortVenueTarget(dockTarget) ?? "ceres";
  if (questCtx?.onPad && isAboardShip) return padQuickActions((roomEntryOrComp ?? "").toLowerCase(), isSeatedAtHelm, questCtx);
  if (isSeatedAtHelm) {
    const actions: QuickActionItem[] = [
      { label: "Stand From Helm", action: "ui:stand_helm", accent: true },
    ];
    if (questCtx?.needsRigRecovery) {
      actions.push(recoverRigItem(questCtx));
    } else if (questCtx?.needsOriginRestock) {
      actions.push({
        label: "[!] Step Ashore (Restock)",
        action: "+ship/leave",
        accent: true,
        tone: "warn",
      });
    } else if (questCtx?.stepAshoreReason) {
      actions.push(stepAshoreQuickAction(questCtx.stepAshoreReason));
    } else {
      // The way out is on the bar wherever she can be left.
      if (questCtx?.dockedAtStationPort) {
        actions.push(dockedCommercialStepAshoreAction(questCtx) ?? { label: "Step Ashore", action: "+ship/leave" });
      }
      actions.push({
        label: questCtx?.oreHoldReady ? "[Q] Sailing Plan" : "Undock",
        action: "ui:open_sailing",
        ...(questCtx?.oreHoldReady || questCtx?.wantsSailing
          ? { accent: true, tone: questCtx.oreHoldReady ? ("ready" as const) : ("quest" as const) }
          : {}),
      });
    }
    // Docks at the resolved orbital site / sailing destination (48e L8, clients:G7), not always Ceres.
    actions.push(
      { label: `Dock ${safeDock}`, action: `+helm/dock ${safeDock}` },
      { label: "Mine Ping", action: "+mine/ping" },
      { label: "Ship Status", action: "+ship" },
    );
    return actions;
  }
  if (isAboardShip) {
    const comp = (roomEntryOrComp ?? "").toLowerCase();
    if (comp.includes("bridge")) {
      if (questCtx?.needsRigRecovery) {
        return [
          recoverRigItem(questCtx),
          { label: "Take Bridge Helm", action: "ui:sit_helm" },
          { label: "Sailing Plan", action: "ui:open_sailing" },
          { label: "Hold Manifest", action: "+ship/hold" },
        ];
      }
      if (questCtx?.needsOriginRestock) {
        return [
          { label: "[!] Step Ashore (Restock)", action: "+ship/leave", accent: true, tone: "warn" },
          { label: "Take Bridge Helm", action: "ui:sit_helm" },
          { label: "Sailing Plan", action: "ui:open_sailing" },
          { label: "Hold Manifest", action: "+ship/hold" },
        ];
      }
      if (questCtx?.stepAshoreReason) {
        return [
          stepAshoreQuickAction(questCtx.stepAshoreReason),
          { label: "Take Bridge Helm", action: "ui:sit_helm" },
          { label: "Sailing Plan", action: "ui:open_sailing" },
          { label: "Hold Manifest", action: "+ship/hold" },
        ];
      }
      if (questCtx?.oreHoldReady) {
        return [
          { label: "[Q] Sailing Plan", action: "ui:open_sailing", accent: true, tone: "ready" },
          { label: "Take Bridge Helm", action: "ui:sit_helm", accent: true },
          { label: "Ship Status", action: "+ship" },
          { label: "Hold Manifest", action: "+ship/hold" },
        ];
      }
      const bridgeCommercial = dockedCommercialStepAshoreAction(questCtx);
      return [
        ...(bridgeCommercial ? [bridgeCommercial] : []),
        { label: "Take Bridge Helm", action: "ui:sit_helm", accent: true },
        {
          label: questCtx?.wantsSailing ? "[Q] Sailing Plan" : "Sailing Plan",
          action: "ui:open_sailing",
          accent: Boolean(questCtx?.wantsSailing),
          tone: questCtx?.wantsSailing ? "quest" : "default",
        },
        { label: "Eng Sim Bay", action: "ui:goto_engineering" },
        { label: "Ship Status", action: "+ship" },
        { label: "Hold Manifest", action: "+ship/hold" },
      ];
    }
    if (comp.includes("airlock")) {
      if (!questCtx?.needsRigRecovery && questCtx?.needsOriginRestock) {
        return [
          { label: "[!] Step Ashore (Restock)", action: "+ship/leave", accent: true, tone: "warn" },
          { ...GO_TO_BRIDGE },
          { label: "Ship Status", action: "+ship" },
          { label: "Sailing Plan", action: "ui:open_sailing" },
        ];
      }
      if (!questCtx?.needsRigRecovery && questCtx?.stepAshoreReason) {
        return [
          stepAshoreQuickAction(questCtx.stepAshoreReason),
          { ...GO_TO_BRIDGE },
          { label: "Ship Status", action: "+ship" },
          { label: "Sailing Plan", action: "ui:open_sailing" },
        ];
      }
      const airlockCommercial = !questCtx?.needsRigRecovery
        ? dockedCommercialStepAshoreAction(questCtx)
        : null;
      return [
        airlockCommercial ?? { label: "Disembark Ashore", action: "+ship/leave", accent: true },
        { ...GO_TO_BRIDGE, accent: true },
        { label: "Ship Status", action: "+ship" },
        { label: "Sailing Plan", action: "ui:open_sailing" },
      ];
    }
    if (comp.includes("engineering")) {
      return [
        { label: "Combat Sim Bay", action: "ui:open_sim", accent: true, tone: "ready" },
        { label: "Drill: Gunnery", action: "SIM DRILL gunnery", tone: "quest" },
        { label: "Async Leaderboard", action: "SIM TOURNAMENT" },
        { label: "Ship Status", action: "+ship" },
        { label: "Hold Manifest", action: "+ship/hold" },
      ];
    }
    if (comp.includes("crew")) {
      return [
        { label: "Ship Log & Board", action: "ui:open_ship_log", accent: true, tone: "ready" },
        { label: "Async Leaderboard", action: "SIM TOURNAMENT" },
        { label: "Eng Sim Bay", action: "ui:goto_engineering" },
        { label: "Ship Status", action: "+ship" },
      ];
    }
    if (comp.includes("bay")) {
      if (questCtx?.needsRigRecovery) {
        return [
          recoverRigItem(questCtx),
          { label: "Rig Status", action: "+tv" },
          { label: "Back to Hold", action: "+tv/bay out" },
        ];
      }
      if (questCtx?.needsOriginRestock) {
        return [
          { label: "[!] Step Ashore (Restock)", action: "+ship/leave", accent: true, tone: "warn" },
          { label: "Back to Hold", action: "+tv/bay out" },
          { label: "Lease Rig", action: "+tv/lease" },
          { label: "Launch Rig 1", action: "+tv/1 launch go" },
        ];
      }
      if (questCtx?.stepAshoreReason) {
        return [
          stepAshoreQuickAction(questCtx.stepAshoreReason),
          { label: "Back to Hold", action: "+tv/bay out" },
          { label: "Rig Status", action: "+tv" },
        ];
      }
      if (questCtx?.oreHoldReady) {
        return [
          { label: "[Q] Back to Hold", action: "+tv/bay out", accent: true, tone: "ready" },
          { label: "Rig Status", action: "+tv" },
          { label: "Launch Rig 1", action: "+tv/1 launch go" },
        ];
      }
      if (questCtx?.wantsMiningLaunch && questCtx.dockedAtStationPort) {
        return [
          {
            label: `[Q] ${questCtx.planSite?.label ?? "Sailing Plan"}`,
            action: questCtx.planSite?.command ?? "ui:open_sailing",
            accent: true,
            tone: "ready",
          },
          { label: "Back to Hold", action: "+tv/bay out" },
          { label: "Launch Rig 1", action: "+tv/1 launch go" },
        ];
      }
      return [
        {
          label: questCtx?.wantsMiningLaunch ? "[Q] Launch Rig 1" : "Launch Rig 1",
          action: "+tv/1 launch go",
          accent: true,
          tone: questCtx?.wantsMiningLaunch ? "quest" : "default",
        },
        { label: "Lease Rig", action: "+tv/lease" },
        { label: "Back to Hold", action: "+tv/bay out" },
      ];
    }
    if (comp.includes("hold") || comp.includes("cargo")) {
      if (questCtx?.needsRigRecovery) {
        return [
          { label: "[!] Vehicle Bay (Recover)", action: "+tv/bay in", accent: true, tone: "recover" },
          { label: "Hold Manifest", action: "+ship/hold" },
          { label: "Ship Status", action: "+ship" },
        ];
      }
      if (!questCtx?.oreHoldReady && questCtx?.needsOriginRestock) {
        return [
          { label: "[!] Step Ashore (Restock)", action: "+ship/leave", accent: true, tone: "warn" },
          { label: "Hold Manifest", action: "+ship/hold" },
          { label: "Ship Status", action: "+ship" },
        ];
      }
      if (questCtx?.stepAshoreReason) {
        return [
          stepAshoreQuickAction(questCtx.stepAshoreReason),
          { label: "Hold Manifest", action: "+ship/hold" },
          { label: "Ship Status", action: "+ship" },
        ];
      }
      if (!questCtx?.oreHoldReady && questCtx?.wantsMiningLaunch && questCtx.dockedAtStationPort) {
        return [
          { label: "[Q] Sailing Plan", action: "ui:open_sailing", accent: true, tone: "ready" },
          { label: "Hold Manifest", action: "+ship/hold" },
          { label: "Ship Status", action: "+ship" },
        ];
      }
      if (questCtx?.wantsMiningLaunch && questCtx.hasVehicleBay !== false) {
        return [
          { label: "[Q] Vehicle Bay", action: "+tv/bay in", accent: true, tone: "quest" },
          { label: "Hold Manifest", action: "+ship/hold" },
          { label: "Sailing Plan", action: "ui:open_sailing" },
        ];
      }
      if (questCtx?.oreHoldReady) {
        return [
          { label: "[Q] Sailing Plan", action: "ui:open_sailing", accent: true, tone: "ready" },
          { label: "Hold Manifest", action: "+ship/hold" },
          { label: "Ship Status", action: "+ship" },
        ];
      }
      const holdCommercial = dockedCommercialStepAshoreAction(questCtx);
      if (holdCommercial) {
        return [
          holdCommercial,
          { label: "Hold Manifest", action: "ui:open_ship_hold" },
          { label: "Ship Status", action: "+ship" },
          { label: "Sailing Plan", action: "ui:open_sailing" },
        ];
      }
      return [
        { label: "Hold Manifest", action: "ui:open_ship_hold", accent: true, tone: "ready" },
        { label: "Eng Sim Bay", action: "ui:goto_engineering" },
        { label: "Ship Status", action: "+ship" },
        { label: "Sailing Plan", action: "ui:open_sailing" },
      ];
    }
    return [
      { label: "Ship Status", action: "+ship" },
      { label: "Hold Manifest", action: "+ship/hold" },
      { label: "Eng Sim Bay", action: "ui:goto_engineering" },
      { label: "Sailing Plan", action: "ui:open_sailing" },
    ];
  }

  const entry = (roomEntryOrComp ?? "").toLowerCase();
  const isCeres = packId.toLowerCase().includes("ceres");
  if (entry.includes("registry")) {
    if (isCeres) {
      if (questCtx?.wantsRefit && questCtx.refitHoldBlocked) {
        return [
          { label: "[!] Clear Hold (Exchange)", action: "ui:open_trade", accent: true, tone: "warn" },
          { label: "Co-op Yard", action: "ui:open_yard" },
          { label: "Co-op Terms", action: "+coop" },
          { label: "Credits", action: "+credit" },
        ];
      }
      if (questCtx?.wantsRefit) {
        return [
          { label: "[Q] Co-op Yard", action: "ui:open_yard", accent: true, tone: "ready" },
          { label: "Co-op Terms", action: "+coop" },
          { label: "Credits", action: "+credit" },
        ];
      }
      return [
        {
          label: questCtx?.wantsEnroll ? "[Q] Enroll Charter Hull" : "Enroll Charter Hull",
          action: "ui:open_coop",
          accent: true,
          tone: questCtx?.wantsEnroll ? "quest" : "default",
        },
        { label: "Co-op Terms", action: "+coop" },
        { label: "Credits", action: "+credit" },
      ];
    }
    return [
      { label: "Sailing & Route Plan", action: "ui:open_sailing", accent: true },
      { label: "Port Exchange", action: "ui:open_trade" },
      { label: "Credits", action: "+credit" },
    ];
  }
  if (
    entry.includes("exchange") ||
    entry.includes("chandlery") ||
    entry.includes("commissary") ||
    entry.includes("victualling") ||
    entry.includes("bunkering")
  ) {
    if (questCtx?.needsRigRecovery) {
      return [
        recoverRigItem(questCtx),
        { label: "Port Exchange", action: "ui:open_trade" },
        { label: "Sailing Plan", action: "ui:open_sailing" },
        { label: "Credits", action: "+credit" },
      ];
    }
    return [
      ...(questCtx?.wantsWorks
        ? [{ label: "[Q] Open the Works", action: "ui:open_works", accent: true, tone: "quest" as const }]
        : []),
      ...(questCtx?.wantsLicense && entry.includes("exchange")
        ? [{ label: "[Q] Buy License", action: "ui:open_rig", accent: true, tone: "quest" as const }]
        : []),
      ...(questCtx?.wantsRig && entry.includes("exchange")
        ? [{ label: "[Q] Lease Rig", action: "ui:open_rig", accent: true, tone: "quest" as const }]
        : []),
      {
        label: questCtx?.wantsTrade ? "[Q] Port Exchange" : "Port Exchange",
        action: "ui:open_trade",
        accent: true,
        tone: questCtx?.wantsTrade ? "quest" : "default",
      },
      { label: "Sailing Plan", action: "ui:open_sailing" },
      { label: "Credits", action: "+credit" },
    ];
  }
  if (
    entry.includes("dockmaster") ||
    entry.includes("harbourmaster") ||
    entry.includes("roadsmaster")
  ) {
    return [
      {
        label: questCtx?.wantsSailing || questCtx?.oreHoldReady ? "[Q] Sailing & Route Plan" : "Sailing & Route Plan",
        action: "ui:open_sailing",
        accent: true,
        tone: questCtx?.oreHoldReady ? "ready" : questCtx?.wantsSailing ? "quest" : "default",
      },
      { label: "Port Exchange", action: "ui:open_trade" },
      { label: "Ship Status", action: "+ship" },
    ];
  }
  if (entry.includes("berth_gallery")) {
    if (questCtx?.needsRigRecovery) {
      return [
        { label: "[!] Board Ship (Recover)", action: "+ship/board", accent: true, tone: "recover" },
        { label: "Ship Status", action: "+ship" },
        { label: "Sailing Plan", action: "ui:open_sailing" },
      ];
    }
    return [
      { label: "Board Ship", action: "+ship/board", accent: true },
      { label: "Ship Status", action: "+ship" },
      { label: "Sailing Plan", action: "ui:open_sailing" },
    ];
  }
  if (entry.includes("simulator_lobby") || entry.includes("sim_red") || entry.includes("sim_blue")) {
    return [
      { label: "Simulator Console", action: "ui:open_sim", accent: true },
      { label: "Board Pod", action: "board" },
      { label: "Match Status", action: "SIM" },
    ];
  }
  return isCeres
    ? [
        { label: "Port Exchange", action: "ui:open_trade" },
        { label: "Co-op Charter", action: "ui:open_coop" },
        { label: "Ship Status", action: "+ship" },
        { label: "Credits", action: "+credit" },
      ]
    : [
        { label: "Port Exchange", action: "ui:open_trade" },
        { label: "Sailing Plan", action: "ui:open_sailing" },
        { label: "Ship Status", action: "+ship" },
        { label: "Credits", action: "+credit" },
      ];
}

// -- Interactive 2D Station & Ship Minimap Layout (Wave 164) ----------------

export interface MinimapRoomBox {
  entryId: string;
  name: string;
  shortCode: string;
  x: number;
  y: number;
  w: number;
  h: number;
  cx: number;
  cy: number;
  isActive: boolean;
}

export interface MinimapDoorway {
  id: string;
  x1: number;
  y1: number;
  x2: number;
  y2: number;
  locked: boolean;
  touchesActive: boolean;
  fromRoom: string;
  toRoom: string;
}

export interface MinimapStair {
  id: string;
  x: number;
  y: number;
  goesUp: boolean;
  roomEntry: string;
}

export interface StationMinimapLayout {
  floorIndex: number;
  floors: number[];
  rooms: MinimapRoomBox[];
  doors: MinimapDoorway[];
  stairs: MinimapStair[];
}

export interface ShipMinimapRoomBox {
  id: string;
  name: string;
  shortCode: string;
  deckLabel: string;
  x: number;
  y: number;
  w: number;
  h: number;
  cx: number;
  cy: number;
  isActive: boolean;
}

export function resolveStationRoomShortCode(entryId: string, name: string): string {
  const low = `${entryId} ${name}`.toLowerCase();
  if (low.includes("arrivals")) return "ARR";
  if (low.includes("concourse")) return "CONC";
  if (low.includes("registry") || low.includes("co-op") || low.includes("coop")) return "CO-OP";
  if (low.includes("chandlery")) return "CHND";
  if (low.includes("exchange")) return "EXCH";
  if (low.includes("berth") || low.includes("gallery") || low.includes("dock")) return "BERTH";
  if (low.includes("commons") || low.includes("bar") || low.includes("cantina") || low.includes("saloon") || low.includes("slack")) return "BAR";
  if (low.includes("receiving")) return "RECV";
  if (low.includes("service")) return "SVC";
  if (low.includes("sim_red")) return "SIM-R";
  if (low.includes("sim_blue")) return "SIM-B";
  if (low.includes("sim")) return "SIM";
  if (low.includes("tycho") || low.includes("mutual") || low.includes("agency")) return "TYCH";
  if (low.includes("clearing") || low.includes("bank")) return "CLRG";
  if (low.includes("assay") || low.includes("mining")) return "ASSAY";
  if (low.includes("yard") || low.includes("repair")) return "YARD";
  const raw = (name || entryId).trim();
  if (!raw) return "";
  const parts = raw.split(/[\s\-_.]+/).filter(Boolean);
  const word = parts[parts.length - 1] ?? raw;
  return word.slice(0, 4).toUpperCase();
}

export function computeStationMinimapLayout(
  pack: AtlasNeighborhoodPack,
  requestedFloor: number,
  activeRoomEntry: string | null,
  size = 180,
): StationMinimapLayout {
  const floorSet = new Set<number>();
  for (const r of pack.rooms.values()) floorSet.add(r.floorIndex);
  const floors = [...floorSet].sort((a, b) => a - b);
  const floorIndex = floorSet.has(requestedFloor) ? requestedFloor : (floors[0] ?? 0);

  const floorRooms = [...pack.rooms.values()].filter((r) => r.floorIndex === floorIndex);
  if (floorRooms.length === 0) {
    return { floorIndex, floors, rooms: [], doors: [], stairs: [] };
  }

  let minX = Infinity;
  let maxX = -Infinity;
  let minY = Infinity;
  let maxY = -Infinity;
  for (const r of floorRooms) {
    if (r.minX < minX) minX = r.minX;
    if (r.maxX > maxX) maxX = r.maxX;
    if (r.minY < minY) minY = r.minY;
    if (r.maxY > maxY) maxY = r.maxY;
  }

  const cxAtlas = (minX + maxX) * 0.5;
  const cyAtlas = (minY + maxY) * 0.5;
  const span = Math.max(Math.max(maxX - minX, maxY - minY), 20) * 1.14;
  const pad = 8;
  const drawSize = size - pad * 2;
  const toSvgX = (ax: number): number => pad + (0.5 + (ax - cxAtlas) / span) * drawSize;
  // Invert Y so North (+Y in atlas) renders at the top of the SVG
  const toSvgY = (ay: number): number => pad + (0.5 - (ay - cyAtlas) / span) * drawSize;

  const activeLow = (activeRoomEntry ?? "").toLowerCase();
  const rooms: MinimapRoomBox[] = floorRooms.map((r) => {
    const x0 = toSvgX(r.minX);
    const x1 = toSvgX(r.maxX);
    const yTop = toSvgY(r.maxY);
    const yBot = toSvgY(r.minY);
    const x = Math.min(x0, x1);
    const y = Math.min(yTop, yBot);
    const w = Math.max(4, Math.abs(x1 - x0));
    const h = Math.max(4, Math.abs(yBot - yTop));
    return {
      entryId: r.entryId,
      name: r.name,
      shortCode: resolveStationRoomShortCode(r.entryId, r.name),
      x,
      y,
      w,
      h,
      cx: x + w * 0.5,
      cy: y + h * 0.5,
      isActive: activeLow.length > 0 && r.entryId.toLowerCase() === activeLow,
    };
  });

  const doors: MinimapDoorway[] = [];
  const stairs: MinimapStair[] = [];
  const seenPairs = new Set<string>();

  for (const ex of pack.exits) {
    if (ex.hidden) continue;
    const rA = pack.rooms.get(ex.fromRoom);
    const rB = pack.rooms.get(ex.toRoom);
    if (!rA || !rB) continue;

    if (rA.floorIndex !== rB.floorIndex) {
      if (ex.locked) continue;
      const onFloor = rA.floorIndex === floorIndex ? rA : rB.floorIndex === floorIndex ? rB : null;
      if (!onFloor) continue;
      const other = onFloor === rA ? rB : rA;
      const goesUp = other.floorIndex > onFloor.floorIndex;
      const rawAx = ex.portalA ? ex.portalA.x : onFloor.minX + (onFloor.maxX - onFloor.minX) * 0.22;
      const rawAy = ex.portalA ? ex.portalA.z : onFloor.maxY - (onFloor.maxY - onFloor.minY) * 0.22;
      const clampedX = Math.max(onFloor.minX + 2, Math.min(onFloor.maxX - 2, rawAx));
      const clampedY = Math.max(onFloor.minY + 2, Math.min(onFloor.maxY - 2, rawAy));
      stairs.push({
        id: ex.entryId,
        x: toSvgX(clampedX),
        y: toSvgY(clampedY),
        goesUp,
        roomEntry: onFloor.entryId,
      });
      continue;
    }

    if (rA.floorIndex !== floorIndex) continue;
    const pairKey =
      rA.entryId.localeCompare(rB.entryId) <= 0
        ? `${rA.entryId}|${rB.entryId}`
        : `${rB.entryId}|${rA.entryId}`;
    if (seenPairs.has(pairKey)) continue;
    seenPairs.add(pairKey);

    const touchesActive =
      activeLow.length > 0 &&
      (rA.entryId.toLowerCase() === activeLow || rB.entryId.toLowerCase() === activeLow);
    const halfPx = touchesActive ? 6.5 : 5;

    // Shared horizontal wall (constant atlas Y)
    if (Math.abs(rA.maxY - rB.minY) < 0.25 || Math.abs(rB.maxY - rA.minY) < 0.25) {
      const yShared = Math.abs(rA.maxY - rB.minY) < 0.25 ? rA.maxY : rA.minY;
      const xMin = Math.max(rA.minX, rB.minX);
      const xMax = Math.min(rA.maxX, rB.maxX);
      if (xMax - xMin < 2.2) continue;
      const ax = ex.portalA
        ? Math.max(xMin + 1.5, Math.min(xMax - 1.5, ex.portalA.x))
        : (xMin + xMax) * 0.5;
      const sx = toSvgX(ax);
      const sy = toSvgY(yShared);
      doors.push({
        id: pairKey,
        x1: sx - halfPx,
        y1: sy,
        x2: sx + halfPx,
        y2: sy,
        locked: ex.locked,
        touchesActive,
        fromRoom: rA.entryId,
        toRoom: rB.entryId,
      });
    } else if (Math.abs(rA.maxX - rB.minX) < 0.25 || Math.abs(rB.maxX - rA.minX) < 0.25) {
      const xShared = Math.abs(rA.maxX - rB.minX) < 0.25 ? rA.maxX : rA.minX;
      const yMin = Math.max(rA.minY, rB.minY);
      const yMax = Math.min(rA.maxY, rB.maxY);
      if (yMax - yMin < 2.2) continue;
      const ay = ex.portalA
        ? Math.max(yMin + 1.5, Math.min(yMax - 1.5, ex.portalA.z))
        : (yMin + yMax) * 0.5;
      const sx = toSvgX(xShared);
      const sy = toSvgY(ay);
      doors.push({
        id: pairKey,
        x1: sx,
        y1: sy - halfPx,
        x2: sx,
        y2: sy + halfPx,
        locked: ex.locked,
        touchesActive,
        fromRoom: rA.entryId,
        toRoom: rB.entryId,
      });
    }
  }

  return { floorIndex, floors, rooms, doors, stairs };
}

export function computeShipMinimapLayout(
  tpl: ShipUnitTemplate,
  activeCompId: string | null,
): ShipMinimapRoomBox[] {
  const activeLow = (activeCompId ?? "").toLowerCase();
  const comps = [...tpl.compartments.values()];
  if (comps.length === 0) return [];
  // Order cleanly top-to-bottom by deck elevation (Bridge upper -> Passage/Airlock/Crew main -> Hold/Eng/Bay lower)
  const ordered = [...comps].sort(
    (a, b) => b.localCenter.y - a.localCenter.y || b.localCenter.z - a.localCenter.z,
  );
  const cols = 2;
  const rows = Math.ceil(ordered.length / cols);
  const cellW = 76;
  const cellH = Math.min(34, Math.floor(156 / Math.max(1, rows)) - 6);
  const gapX = 10;
  const gapY = 6;
  const startX = 9;
  const startY = 12;

  const shortMap: Record<string, string> = {
    bridge: "BRIDGE",
    passage: "PASS",
    corridor: "PASS",
    airlock: "AIRLOCK",
    crew: "CREW",
    hold: "HOLD",
    engineering: "ENG",
    bay: "BAY",
    relay: "RELAY",
  };

  return ordered.map((c, idx) => {
    const col = idx % cols;
    const row = Math.floor(idx / cols);
    const x = startX + col * (cellW + gapX);
    const y = startY + row * (cellH + gapY);
    const idLow = c.id.toLowerCase();
    const deckLabel = c.localCenter.y > 1.5 ? "Upper" : c.localCenter.y < -1.5 ? "Lower" : "Main";
    return {
      id: c.id,
      name: c.name || c.id,
      shortCode: shortMap[idLow] ?? c.id.slice(0, 6).toUpperCase(),
      deckLabel,
      x,
      y,
      w: cellW,
      h: cellH,
      cx: x + cellW * 0.5,
      cy: y + cellH * 0.5,
      isActive: activeLow.length > 0 && idLow === activeLow,
    };
  });
}
