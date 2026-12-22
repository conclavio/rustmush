// Cross-Pack Station Port-Role & Berth Gallery Binding Auditor + 1-Click Scaffolder.
// Verifies that every `port.rooms` role and `port.gallery` declared in `lane/ceres_phobos.json`
// resolves to a real, reachable room (and that the berth gallery carries `port.dock`).
import type { JsonValue } from "../proto";
import type { CatalogData, PortCatalogEntry } from "./store";
import {
  extractStationBlueprint,
  findStationSpot,
  roomBudgetProblem,
  type StationBlueprint,
} from "./station-layout-editor";

export type PortBindingFindingCode =
  | "MISSING_BERTH_GALLERY_ROOM"
  | "GALLERY_MISSING_DOCK_MARKER"
  | "NO_DOCK_MARKER_IN_PORT"
  | "MISSING_PORT_ROLE_ROOM"
  | "UNREACHABLE_PORT_ROLE_ROOM";

export interface PortBindingFinding {
  severity: "error" | "warning";
  code: PortBindingFindingCode;
  role: string;
  roomId: string;
  deckIndex: number;
  message: string;
}

export interface PortRoleStatusRow {
  role: string;
  rawRef: string;
  roomId: string;
  exists: boolean;
  reachable: boolean;
  hasDockMarker: boolean;
  isStaffOnly: boolean;
  deckIndex: number;
}

export interface StationPortBindingReport {
  matchedPortId: string;
  matchedPortVenue: string;
  galleryRoomId: string;
  galleryExists: boolean;
  galleryHasDockMarker: boolean;
  vendorCount: number;
  totalRoles: number;
  boundRoles: number;
  missingRoles: number;
  unreachableRoles: number;
  errorCount: number;
  warningCount: number;
  bindingScore: number;
  roles: PortRoleStatusRow[];
  findings: PortBindingFinding[];
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return value && typeof value === "object" && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

export function stripPackPrefix(ref: string, packId: string): string {
  const trimmed = ref.trim();
  const prefix = `${packId}.`;
  return trimmed.startsWith(prefix) ? trimmed.slice(prefix.length) : trimmed;
}

export function findPortForStation(
  blueprint: StationBlueprint | null,
  catalog: CatalogData | null,
): PortCatalogEntry | null {
  if (!blueprint || !catalog || catalog.ports.length === 0) return null;
  const packId = blueprint.packId;
  const slug = packId.replace(/^neighborhood\./, "");
  const prefix = `${packId}.`;

  for (const port of catalog.ports) {
    if (port.area === packId) return port;
    if (port.gallery && port.gallery.startsWith(prefix)) return port;
    for (const ref of Object.values(port.rooms ?? {})) {
      if (typeof ref === "string" && ref.startsWith(prefix)) return port;
    }
  }
  for (const port of catalog.ports) {
    if (port.location === slug || port.id === slug) return port;
  }
  return null;
}

function computeReachableRooms(blueprint: StationBlueprint, startRoomId: string): Set<string> {
  const adj = new Map<string, string[]>();
  for (const rm of blueprint.rooms) adj.set(rm.id, []);
  for (const ex of blueprint.exits) {
    const from = stripPackPrefix(ex.from, blueprint.packId);
    const to = stripPackPrefix(ex.to, blueprint.packId);
    adj.get(from)?.push(to);
    // Two-way exits in atlas packs declare both names on one entry (`names.length >= 2`)
    if (ex.names.length >= 2) {
      adj.get(to)?.push(from);
    }
  }
  const visited = new Set<string>();
  if (!startRoomId || !adj.has(startRoomId)) return visited;
  const queue = [startRoomId];
  visited.add(startRoomId);
  while (queue.length > 0) {
    const cur = queue.shift()!;
    for (const next of adj.get(cur) ?? []) {
      if (!visited.has(next)) {
        visited.add(next);
        queue.push(next);
      }
    }
  }
  return visited;
}

export function auditStationPortBindings(
  blueprint: StationBlueprint | null,
  catalog: CatalogData | null,
): StationPortBindingReport {
  const empty: StationPortBindingReport = {
    matchedPortId: "",
    matchedPortVenue: "",
    galleryRoomId: "",
    galleryExists: false,
    galleryHasDockMarker: false,
    vendorCount: 0,
    totalRoles: 0,
    boundRoles: 0,
    missingRoles: 0,
    unreachableRoles: 0,
    errorCount: 0,
    warningCount: 0,
    bindingScore: 100,
    roles: [],
    findings: [],
  };
  if (!blueprint) return empty;

  const port = findPortForStation(blueprint, catalog);
  if (!port) return empty;

  const roomById = new Map(blueprint.rooms.map((r) => [r.id, r]));
  const rawGallery = (port.gallery ?? "").trim();
  const galleryRoomId = rawGallery ? stripPackPrefix(rawGallery, blueprint.packId) : "";
  const galleryRoom = galleryRoomId ? (roomById.get(galleryRoomId) ?? null) : null;

  const arrivalsRef = port.rooms?.arrivals ?? "";
  const arrivalsRoomId = arrivalsRef ? stripPackPrefix(arrivalsRef, blueprint.packId) : "";
  const anchorStart =
    (arrivalsRoomId && roomById.has(arrivalsRoomId) ? arrivalsRoomId : "") ||
    (galleryRoom ? galleryRoom.id : "") ||
    blueprint.rooms[0]?.id ||
    "";
  const reachable = computeReachableRooms(blueprint, anchorStart);

  const roles: PortRoleStatusRow[] = [];
  const findings: PortBindingFinding[] = [];
  const defaultDeck = blueprint.decks[1]?.index ?? blueprint.decks[0]?.index ?? 1;

  if (galleryRoomId) {
    const hasDock = galleryRoom ? galleryRoom.markers.includes("port.dock") : false;
    if (!galleryRoom) {
      findings.push({
        severity: "error",
        code: "MISSING_BERTH_GALLERY_ROOM",
        role: "gallery",
        roomId: galleryRoomId,
        deckIndex: defaultDeck,
        message: `Port "${port.id}" berth gallery "${galleryRoomId}" is missing from ${blueprint.packId}.`,
      });
    } else if (!hasDock) {
      findings.push({
        severity: "error",
        code: "GALLERY_MISSING_DOCK_MARKER",
        role: "gallery",
        roomId: galleryRoom.id,
        deckIndex: galleryRoom.floorIndex,
        message: `Berth gallery "${galleryRoom.name}" (${galleryRoom.id}) lacks required "port.dock" marker for ship boarding.`,
      });
    }
  } else {
    const anyDock = blueprint.rooms.some((r) => r.markers.includes("port.dock"));
    if (!anyDock) {
      findings.push({
        severity: "warning",
        code: "NO_DOCK_MARKER_IN_PORT",
        role: "gallery",
        roomId: blueprint.rooms[0]?.id ?? "",
        deckIndex: defaultDeck,
        message: `Port "${port.id}" has no room tagged with "port.dock" for ship boarding.`,
      });
    }
  }

  for (const [role, rawRef] of Object.entries(port.rooms ?? {})) {
    if (!rawRef || typeof rawRef !== "string") continue;
    const roomId = stripPackPrefix(rawRef, blueprint.packId);
    const rm = roomById.get(roomId) ?? null;
    const isStaffOnly = rm ? rm.access === "staff" || rm.access === "restricted" : role === "spine";
    const isReachable = rm ? reachable.has(rm.id) : false;
    const hasDockMarker = rm ? rm.markers.includes("port.dock") : false;
    const deckIndex = rm ? rm.floorIndex : defaultDeck;

    roles.push({
      role,
      rawRef,
      roomId,
      exists: rm !== null,
      reachable: isReachable,
      hasDockMarker,
      isStaffOnly,
      deckIndex,
    });

    if (!rm) {
      findings.push({
        severity: "error",
        code: "MISSING_PORT_ROLE_ROOM",
        role,
        roomId,
        deckIndex,
        message: `Port role "${role}" points to missing room "${roomId}".`,
      });
    } else if (!isReachable && !isStaffOnly && anchorStart) {
      findings.push({
        severity: "warning",
        code: "UNREACHABLE_PORT_ROLE_ROOM",
        role,
        roomId: rm.id,
        deckIndex: rm.floorIndex,
        message: `Public port role "${role}" (${rm.name}) is unreachable from "${anchorStart}".`,
      });
    }
  }

  const boundRoles = roles.filter((r) => r.exists).length;
  const missingRoles = roles.filter((r) => !r.exists).length;
  const unreachableRoles = roles.filter((r) => r.exists && !r.reachable && !r.isStaffOnly).length;
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const bindingScore = Math.max(0, 100 - errorCount * 18 - warningCount * 8);

  return {
    matchedPortId: port.id,
    matchedPortVenue: port.venue || port.id,
    galleryRoomId,
    galleryExists: galleryRoom !== null,
    galleryHasDockMarker: galleryRoom ? galleryRoom.markers.includes("port.dock") : false,
    vendorCount: port.vendors?.length ?? 0,
    totalRoles: roles.length,
    boundRoles,
    missingRoles,
    unreachableRoles,
    errorCount,
    warningCount,
    bindingScore,
    roles,
    findings,
  };
}

function titleCaseRole(role: string): string {
  return role
    .split(/[_\s-]+/)
    .filter(Boolean)
    .map((w) => w.charAt(0).toUpperCase() + w.slice(1))
    .join(" ");
}

export function repairStationPortBindings(
  doc: JsonValue,
  blueprint: StationBlueprint | null,
  catalog: CatalogData | null,
): { doc: JsonValue; fixedCount: number } {
  if (!blueprint) return { doc, fixedCount: 0 };
  const report = auditStationPortBindings(blueprint, catalog);
  if (!report.matchedPortId || report.findings.length === 0) {
    return { doc, fixedCount: 0 };
  }

  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(cloned.entries);
  if (!entries) return { doc, fixedCount: 0 };

  let fixedCount = 0;
  const defaultDeck = blueprint.decks[1]?.index ?? blueprint.decks[0]?.index ?? 1;
  const freightDeck = blueprint.decks.some((d) => d.index === 0) ? 0 : defaultDeck;
  let anchorRoomId =
    report.roles.find((r) => r.role === "arrivals" && r.exists)?.roomId ??
    blueprint.rooms[0]?.id ??
    "";

  function scaffoldRoom(roomId: string, role: string, isGallery: boolean): void {
    if (entries![roomId]) return;
    const isStaff = role === "spine";
    const deck = role === "dockmaster" || role === "spine" ? freightDeck : defaultDeck;
    // Beside the room it opens from, inside the hull. With no free place the finding stays open.
    const cur = extractStationBlueprint(cloned as JsonValue)!;
    const beside = cur.rooms.find((r) => r.id === anchorRoomId)?.rect;
    const spot = findStationSpot(
      cloned as JsonValue,
      cur,
      { structureId: blueprint!.primaryStructureId, floorIndex: deck },
      { w: 25, h: 20 },
      beside ? [beside[2], beside[1]] : [0, 0],
    );
    if (!spot || roomBudgetProblem(cur, 1)) return;
    const label = isGallery ? "Visiting Berth Gallery" : `${titleCaseRole(role)} Hall`;
    const def: Record<string, unknown> = {
      name: label,
      short_desc: `Station ${label.toLowerCase()} serving ${report.matchedPortVenue}.`,
      desc: `The ${label.toLowerCase()} for ${report.matchedPortVenue}, fitted with station signage, utility bulkheads, and portside access controls.`,
      kind: "indoor",
      site: blueprint!.primarySiteId || "site.hub",
      surface: { floor: [blueprint!.primaryStructureId || "structure.hub", deck] },
      footprint: {
        rect: [
          spot,
          [spot[0] + 25, spot[1] + 20],
        ],
      },
      details: {
        signage: `Posted port directory plaque for the ${label.toLowerCase()}.`,
      },
    };
    if (isGallery) def.markers = ["port.dock"];
    if (isStaff) def.access = "restricted";
    entries![roomId] = { kind: "room", def };
    fixedCount++;

    if (!anchorRoomId) {
      anchorRoomId = roomId;
    } else if (anchorRoomId !== roomId) {
      const slug = roomId.replace(/^room\./, "");
      const exitId = `exit.auto_${slug}`;
      if (!entries![exitId]) {
        const exDef: Record<string, unknown> = {
          from: anchorRoomId,
          to: roomId,
          names: [`${label} <${slug.slice(0, 2).toUpperCase()}>;${slug}`, "Back <OUT>;out"],
          portal: { mode: "door" },
        };
        if (isStaff) exDef.lock = "staff";
        entries![exitId] = { kind: "exit", def: exDef };
      }
    }
  }

  // 1. Ensure berth gallery exists & carries "port.dock"
  if (report.galleryRoomId) {
    if (!entries[report.galleryRoomId]) {
      scaffoldRoom(report.galleryRoomId, "gallery", true);
    } else if (!report.galleryHasDockMarker) {
      const gEntry = asRecord(entries[report.galleryRoomId]);
      const gDef = asRecord(gEntry?.def);
      if (gDef) {
        const cur = Array.isArray(gDef.markers) ? gDef.markers.map((m) => String(m)) : [];
        if (!cur.includes("port.dock")) {
          gDef.markers = [...cur, "port.dock"];
          fixedCount++;
        }
      }
    }
  } else if (report.findings.some((f) => f.code === "NO_DOCK_MARKER_IN_PORT")) {
    const firstRoomId = blueprint.rooms[0]?.id;
    if (firstRoomId) {
      const rEntry = asRecord(entries[firstRoomId]);
      const rDef = asRecord(rEntry?.def);
      if (rDef) {
        const cur = Array.isArray(rDef.markers) ? rDef.markers.map((m) => String(m)) : [];
        if (!cur.includes("port.dock")) {
          rDef.markers = [...cur, "port.dock"];
          fixedCount++;
        }
      }
    }
  }

  // 2. Scaffold missing port role rooms
  for (const row of report.roles) {
    if (!row.exists) {
      scaffoldRoom(row.roomId, row.role, row.roomId === report.galleryRoomId);
    } else if (!row.reachable && !row.isStaffOnly && anchorRoomId && anchorRoomId !== row.roomId) {
      const slug = row.roomId.replace(/^room\./, "");
      const exitId = `exit.link_${slug}`;
      if (!entries[exitId]) {
        entries[exitId] = {
          kind: "exit",
          def: {
            from: anchorRoomId,
            to: row.roomId,
            names: [`${titleCaseRole(row.role)} <${slug.slice(0, 2).toUpperCase()}>;${slug}`, "Back <OUT>;out"],
            portal: { mode: "door" },
          },
        };
        fixedCount++;
      }
    }
  }

  return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };
}

export type StationPortAccessGrade = "A" | "B" | "C" | "D" | "F";

export interface StationPortAccessReadinessReport {
  audit: StationPortBindingReport;
  matchedPort: boolean;
  berthStartRoomId: string;
  dockMarkerRoomIds: string[];
  extraDockMarkerRoomIds: string[];
  galleryReachableFromArrivals: boolean;
  missingRoleNames: string[];
  unreachableFromBerthRoles: string[];
  maxHopsFromBerth: number;
  avgHopsFromBerth: number;
  farthestRole: string;
  crossDeckRoleCount: number;
  sharedRoleRoomIds: string[];
  crossDeckDoorExitIds: string[];
  readinessScore: number;
  readinessGrade: StationPortAccessGrade;
  needsOptimization: boolean;
}

export interface StationPortAccessOptimizeResult {
  doc: JsonValue;
  optimized: boolean;
  baseBindingFixes: number;
  extraDockMarkersStripped: number;
  galleryLinksAdded: number;
  crossDeckPortalsFixed: number;
  totalFixes: number;
  scoreBefore: number;
  scoreAfter: number;
  summary: string;
}

const VERTICAL_PORTAL_MODES = new Set(["stair", "ramp", "ladder", "hatch"]);

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function round1(val: number): number {
  return Math.round(val * 10) / 10;
}

function gradeForAccessScore(score: number): StationPortAccessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function computeHopDistances(
  blueprint: StationBlueprint,
  startRoomId: string,
): Map<string, number> {
  const adj = new Map<string, Set<string>>();
  for (const rm of blueprint.rooms) adj.set(rm.id, new Set<string>());
  for (const ex of blueprint.exits) {
    const from = stripPackPrefix(ex.from, blueprint.packId);
    const to = stripPackPrefix(ex.to, blueprint.packId);
    adj.get(from)?.add(to);
    if (ex.names.length >= 2) adj.get(to)?.add(from);
  }
  const dist = new Map<string, number>();
  if (!startRoomId || !adj.has(startRoomId)) return dist;
  dist.set(startRoomId, 0);
  const queue = [startRoomId];
  while (queue.length > 0) {
    const cur = queue.shift()!;
    const curD = dist.get(cur)!;
    const nexts = Array.from(adj.get(cur) ?? []).sort(cmpOrdinal);
    for (const nxt of nexts) {
      if (!dist.has(nxt)) {
        dist.set(nxt, curD + 1);
        queue.push(nxt);
      }
    }
  }
  return dist;
}

export function analyzeStationPortAccessReadiness(
  blueprint: StationBlueprint | null,
  catalog: CatalogData | null,
): StationPortAccessReadinessReport {
  const audit = auditStationPortBindings(blueprint, catalog);
  if (!blueprint || !audit.matchedPortId) {
    return {
      audit,
      matchedPort: false,
      berthStartRoomId: "",
      dockMarkerRoomIds: [],
      extraDockMarkerRoomIds: [],
      galleryReachableFromArrivals: true,
      missingRoleNames: [],
      unreachableFromBerthRoles: [],
      maxHopsFromBerth: 0,
      avgHopsFromBerth: 0,
      farthestRole: "",
      crossDeckRoleCount: 0,
      sharedRoleRoomIds: [],
      crossDeckDoorExitIds: [],
      readinessScore: 100,
      readinessGrade: "A",
      needsOptimization: false,
    };
  }

  const roomById = new Map(blueprint.rooms.map((r) => [r.id, r]));
  const dockMarkerRoomIds = blueprint.rooms
    .filter((r) => r.markers.includes("port.dock"))
    .map((r) => r.id)
    .sort(cmpOrdinal);

  const extraDockMarkerRoomIds = audit.galleryRoomId
    ? dockMarkerRoomIds.filter((id) => id !== audit.galleryRoomId)
    : dockMarkerRoomIds.length > 1
      ? dockMarkerRoomIds.slice(1)
      : [];

  const arrivalsRow = audit.roles.find((r) => r.role === "arrivals" && r.exists);
  const arrivalsRoomId = arrivalsRow?.roomId ?? "";

  const berthStartRoomId =
    audit.galleryRoomId && roomById.has(audit.galleryRoomId)
      ? audit.galleryRoomId
      : dockMarkerRoomIds[0] ??
        arrivalsRoomId ??
        blueprint.rooms[0]?.id ??
        "";
  const berthRoom = berthStartRoomId ? (roomById.get(berthStartRoomId) ?? null) : null;
  const distFromBerth = computeHopDistances(blueprint, berthStartRoomId);

  let galleryReachableFromArrivals = true;
  if (
    audit.galleryRoomId &&
    roomById.has(audit.galleryRoomId) &&
    arrivalsRoomId &&
    roomById.has(arrivalsRoomId) &&
    audit.galleryRoomId !== arrivalsRoomId
  ) {
    const fromArrivals = computeReachableRooms(blueprint, arrivalsRoomId);
    galleryReachableFromArrivals =
      distFromBerth.has(arrivalsRoomId) && fromArrivals.has(audit.galleryRoomId);
  }

  const rolesSorted = [...audit.roles].sort((a, b) => cmpOrdinal(a.role, b.role));
  const missingRoleNames: string[] = [];
  const unreachableFromBerthRoles: string[] = [];
  const roleCountByRoom = new Map<string, number>();

  let maxHopsFromBerth = 0;
  let farthestRole = "";
  let sumHops = 0;
  let reachablePublicCount = 0;
  let crossDeckRoleCount = 0;

  for (const r of rolesSorted) {
    if (!r.exists) {
      missingRoleNames.push(r.role);
      continue;
    }
    roleCountByRoom.set(r.roomId, (roleCountByRoom.get(r.roomId) ?? 0) + 1);
    if (berthRoom && r.deckIndex !== berthRoom.floorIndex) crossDeckRoleCount++;

    if (!r.isStaffOnly) {
      const hops = distFromBerth.get(r.roomId);
      if (hops === undefined) {
        unreachableFromBerthRoles.push(r.role);
      } else {
        sumHops += hops;
        reachablePublicCount++;
        if (hops > maxHopsFromBerth) {
          maxHopsFromBerth = hops;
          farthestRole = r.role;
        }
      }
    }
  }

  const avgHopsFromBerth =
    reachablePublicCount > 0 ? round1(sumHops / reachablePublicCount) : 0;

  const sharedRoleRoomIds: string[] = [];
  for (const [rid, cnt] of roleCountByRoom.entries()) {
    if (cnt > 1) sharedRoleRoomIds.push(rid);
  }
  sharedRoleRoomIds.sort(cmpOrdinal);

  const crossDeckDoorExitIds: string[] = [];
  for (const ex of blueprint.exits) {
    const fromRoom = roomById.get(stripPackPrefix(ex.from, blueprint.packId));
    const toRoom = roomById.get(stripPackPrefix(ex.to, blueprint.packId));
    if (!fromRoom || !toRoom || fromRoom.floorIndex === toRoom.floorIndex) continue;
    const mode = (ex.portalMode || "door").trim().toLowerCase();
    if (!VERTICAL_PORTAL_MODES.has(mode)) {
      crossDeckDoorExitIds.push(ex.id);
    }
  }
  crossDeckDoorExitIds.sort(cmpOrdinal);

  let penalty = 0;
  penalty += Math.min(54, audit.errorCount * 18);
  penalty += Math.min(24, audit.warningCount * 8);
  if (!galleryReachableFromArrivals) penalty += 14;
  penalty += Math.min(16, extraDockMarkerRoomIds.length * 8);
  penalty += Math.min(12, crossDeckDoorExitIds.length * 6);

  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const readinessGrade = gradeForAccessScore(readinessScore);
  const needsOptimization =
    audit.errorCount > 0 ||
    audit.warningCount > 0 ||
    !galleryReachableFromArrivals ||
    extraDockMarkerRoomIds.length > 0 ||
    crossDeckDoorExitIds.length > 0;

  return {
    audit,
    matchedPort: true,
    berthStartRoomId,
    dockMarkerRoomIds,
    extraDockMarkerRoomIds,
    galleryReachableFromArrivals,
    missingRoleNames,
    unreachableFromBerthRoles,
    maxHopsFromBerth,
    avgHopsFromBerth,
    farthestRole,
    crossDeckRoleCount,
    sharedRoleRoomIds,
    crossDeckDoorExitIds,
    readinessScore,
    readinessGrade,
    needsOptimization,
  };
}

export function optimizeStationPortAccess(
  doc: JsonValue,
  blueprint: StationBlueprint | null,
  catalog: CatalogData | null,
): StationPortAccessOptimizeResult {
  const before = analyzeStationPortAccessReadiness(blueprint, catalog);
  const noop = (summary: string): StationPortAccessOptimizeResult => ({
    doc,
    optimized: false,
    baseBindingFixes: 0,
    extraDockMarkersStripped: 0,
    galleryLinksAdded: 0,
    crossDeckPortalsFixed: 0,
    totalFixes: 0,
    scoreBefore: before.readinessScore,
    scoreAfter: before.readinessScore,
    summary,
  });

  if (!blueprint || !before.matchedPort || !before.needsOptimization) {
    return noop("Station port roles, berth gallery access, and cross-deck portals are already optimal.");
  }

  // Stage 1: scaffold missing gallery/role rooms, tag dock marker, link unreachable public roles.
  const baseRes = repairStationPortBindings(doc, blueprint, catalog);
  const baseBindingFixes = baseRes.fixedCount;
  const cloned = JSON.parse(
    JSON.stringify(baseBindingFixes > 0 ? baseRes.doc : doc),
  ) as Record<string, unknown>;
  const entries = asRecord(cloned.entries);
  if (!entries) return noop("Station document has no entries object.");

  let extraDockMarkersStripped = 0;
  let galleryLinksAdded = 0;
  let crossDeckPortalsFixed = 0;

  const midBp = extractStationBlueprint(cloned as JsonValue);
  const mid = analyzeStationPortAccessReadiness(midBp, catalog);

  // Stage 2: strip stray port.dock markers from non-gallery rooms.
  for (const roomId of mid.extraDockMarkerRoomIds) {
    const rEntry = asRecord(entries[roomId]);
    const rDef = asRecord(rEntry?.def);
    if (!rDef || !Array.isArray(rDef.markers)) continue;
    const filtered = rDef.markers.filter((m) => String(m) !== "port.dock");
    if (filtered.length !== rDef.markers.length) {
      if (filtered.length === 0) delete rDef.markers;
      else rDef.markers = filtered;
      extraDockMarkersStripped++;
    }
  }

  // Stage 3: connect isolated berth gallery to arrivals.
  if (!mid.galleryReachableFromArrivals && midBp) {
    const galleryId = mid.audit.galleryRoomId;
    const arrivalsId = mid.audit.roles.find((r) => r.role === "arrivals" && r.exists)?.roomId ?? "";
    const roomById = new Map(midBp.rooms.map((r) => [r.id, r]));
    const gRoom = galleryId ? roomById.get(galleryId) : undefined;
    const aRoom = arrivalsId ? roomById.get(arrivalsId) : undefined;
    if (gRoom && aRoom && galleryId !== arrivalsId) {
      let exitId = "exit.auto_berth_access";
      let suffix = 2;
      while (entries[exitId]) exitId = `exit.auto_berth_access_${suffix++}`;
      const mode = gRoom.floorIndex !== aRoom.floorIndex ? "stair" : "door";
      entries[exitId] = {
        kind: "exit",
        def: {
          from: galleryId,
          to: arrivalsId,
          names: [`${aRoom.name};arrivals`, `${gRoom.name};berth`],
          portal: { mode },
        },
      };
      galleryLinksAdded++;
    }
  }

  // Stage 4: upgrade cross-deck horizontal portals (door/gate/open) to canonical vertical "stair".
  const preStage4Bp = extractStationBlueprint(cloned as JsonValue);
  const preStage4 = analyzeStationPortAccessReadiness(preStage4Bp, catalog);
  for (const exitId of preStage4.crossDeckDoorExitIds) {
    const exEntry = asRecord(entries[exitId]);
    const exDef = asRecord(exEntry?.def);
    if (!exDef) continue;
    const portal = asRecord(exDef.portal) ?? {};
    portal.mode = "stair";
    exDef.portal = portal;
    crossDeckPortalsFixed++;
  }

  const totalFixes =
    baseBindingFixes + extraDockMarkersStripped + galleryLinksAdded + crossDeckPortalsFixed;
  if (totalFixes === 0) {
    return noop("No automated station port access repairs were applicable.");
  }

  const afterBp = extractStationBlueprint(cloned as JsonValue);
  const after = analyzeStationPortAccessReadiness(afterBp, catalog);
  const parts: string[] = [];
  if (baseBindingFixes > 0) parts.push(`${baseBindingFixes} role/dock binding(s) fixed`);
  if (extraDockMarkersStripped > 0) parts.push(`${extraDockMarkersStripped} stray port.dock marker(s) stripped`);
  if (galleryLinksAdded > 0) parts.push(`${galleryLinksAdded} berth access link(s) added`);
  if (crossDeckPortalsFixed > 0) parts.push(`${crossDeckPortalsFixed} cross-deck portal(s) upgraded to stair`);

  return {
    doc: cloned as JsonValue,
    optimized: true,
    baseBindingFixes,
    extraDockMarkersStripped,
    galleryLinksAdded,
    crossDeckPortalsFixed,
    totalFixes,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    summary: `Optimized port access (${totalFixes} fix(es): ${parts.join(", ")}) — port readiness ${before.readinessScore}% -> ${after.readinessScore}%.`,
  };
}
