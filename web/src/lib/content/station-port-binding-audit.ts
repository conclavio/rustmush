// Cross-Pack Station Port-Role & Berth Gallery Binding Auditor + 1-Click Scaffolder.
// Verifies that every `port.rooms` role and `port.gallery` declared in `lane/ceres_phobos.json`
// resolves to a real, reachable room (and that the berth gallery carries `port.dock`).
import type { JsonValue } from "../proto";
import type { CatalogData, PortCatalogEntry } from "./store";
import type { StationBlueprint } from "./station-layout-editor";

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
  let nextX = Math.max(200, Math.round(blueprint.bounds.maxX) + 15);
  const baseY = Math.round(blueprint.bounds.minY);
  let anchorRoomId =
    report.roles.find((r) => r.role === "arrivals" && r.exists)?.roomId ??
    blueprint.rooms[0]?.id ??
    "";

  function scaffoldRoom(roomId: string, role: string, isGallery: boolean): void {
    if (entries![roomId]) return;
    const isStaff = role === "spine";
    const deck = role === "dockmaster" || role === "spine" ? freightDeck : defaultDeck;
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
          [nextX, baseY],
          [nextX + 25, baseY + 20],
        ],
      },
      details: {
        signage: `Posted port directory plaque for the ${label.toLowerCase()}.`,
      },
    };
    if (isGallery) def.markers = ["port.dock"];
    if (isStaff) def.access = "staff";
    entries![roomId] = { kind: "room", def };
    nextX += 30;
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
