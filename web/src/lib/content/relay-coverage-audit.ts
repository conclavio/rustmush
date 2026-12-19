// Relay Coverage <-> Station Room Cross-Checker & 1-Click Sync (PR 58).
// Cross-checks `relays/luna_ceres.json` (`kind: "relay_network"`) node `coverage` & `place`
// references against live `catalog.stations` room inventories.
import type { JsonValue } from "../proto";
import type { StationCatalogEntry } from "./store";

export type RelayCoverageFindingCode =
  | "ORPHAN_NODE_PLACE"
  | "PLACE_NOT_IN_COVERAGE"
  | "ORPHAN_COVERAGE_ROOM"
  | "DUPLICATE_COVERAGE_ROOM"
  | "UNCOVERED_STATION_ROOM";

export interface RelayCoverageFinding {
  severity: "error" | "warning";
  code: RelayCoverageFindingCode;
  nodeId: string;
  packId: string;
  roomId: string;
  message: string;
}

export interface RelayStationCoverageRow {
  stationPackId: string;
  nodeId: string;
  coveredCount: number;
  totalRooms: number;
  coveragePct: number;
  uncoveredRoomIds: string[];
}

export interface RelayCoverageAuditReport {
  nodeCount: number;
  totalCoverageRefs: number;
  auditedStationCount: number;
  uncoveredRoomCount: number;
  orphanRefCount: number;
  duplicateRefCount: number;
  errorCount: number;
  warningCount: number;
  coverageScore: number;
  stations: RelayStationCoverageRow[];
  findings: RelayCoverageFinding[];
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return value && typeof value === "object" && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

function roomKey(pack: string, entry: string): string {
  return `${pack}::${entry}`;
}

export function auditRelayCoverage(
  relayDef: Record<string, unknown> | null,
  stationsCatalog: ReadonlyArray<StationCatalogEntry> = [],
): RelayCoverageAuditReport {
  const nodes = asRecord(relayDef?.nodes);
  if (!nodes) {
    return {
      nodeCount: 0,
      totalCoverageRefs: 0,
      auditedStationCount: 0,
      uncoveredRoomCount: 0,
      orphanRefCount: 0,
      duplicateRefCount: 0,
      errorCount: 0,
      warningCount: 0,
      coverageScore: 100,
      stations: [],
      findings: [],
    };
  }

  const stationRoomsByPack = new Map<string, Set<string>>();
  for (const st of stationsCatalog) {
    stationRoomsByPack.set(
      st.pack_id,
      new Set(st.rooms.map((r) => r.id)),
    );
  }

  const findings: RelayCoverageFinding[] = [];
  const globalSeen = new Map<string, string>(); // key -> first nodeId
  const coveredByStation = new Map<string, { nodeId: string; rooms: Set<string> }>();

  let nodeCount = 0;
  let totalCoverageRefs = 0;
  let orphanRefCount = 0;
  let duplicateRefCount = 0;

  for (const [nodeId, rawNode] of Object.entries(nodes)) {
    const node = asRecord(rawNode);
    if (!node) continue;
    nodeCount++;

    const place = asRecord(node.place);
    const placePack = String(place?.pack ?? "").trim();
    const placeEntry = String(place?.entry ?? "").trim();
    const nodeCovered = new Set<string>();

    const coverage = Array.isArray(node.coverage) ? node.coverage : [];
    for (const rawRef of coverage) {
      const ref = asRecord(rawRef);
      if (!ref) continue;
      const pack = String(ref.pack ?? "").trim();
      const entry = String(ref.entry ?? "").trim();
      if (!pack || !entry) continue;
      totalCoverageRefs++;

      const key = roomKey(pack, entry);
      const prevOwner = globalSeen.get(key);
      if (prevOwner !== undefined) {
        duplicateRefCount++;
        findings.push({
          severity: "warning",
          code: "DUPLICATE_COVERAGE_ROOM",
          nodeId,
          packId: pack,
          roomId: entry,
          message:
            prevOwner === nodeId
              ? `Node "${nodeId}" lists "${pack}/${entry}" multiple times in coverage.`
              : `Room "${pack}/${entry}" is covered by both "${prevOwner}" and "${nodeId}".`,
        });
      } else {
        globalSeen.set(key, nodeId);
      }

      nodeCovered.add(key);

      const validRooms = stationRoomsByPack.get(pack);
      if (validRooms) {
        if (!validRooms.has(entry)) {
          orphanRefCount++;
          findings.push({
            severity: "error",
            code: "ORPHAN_COVERAGE_ROOM",
            nodeId,
            packId: pack,
            roomId: entry,
            message: `Node "${nodeId}" coverage references missing room "${entry}" in ${pack}.`,
          });
        } else {
          let tracker = coveredByStation.get(pack);
          if (!tracker) {
            tracker = { nodeId, rooms: new Set<string>() };
            coveredByStation.set(pack, tracker);
          }
          tracker.rooms.add(entry);
        }
      }
    }

    if (placePack && placeEntry) {
      const validPlaceRooms = stationRoomsByPack.get(placePack);
      if (validPlaceRooms && !validPlaceRooms.has(placeEntry)) {
        orphanRefCount++;
        findings.push({
          severity: "error",
          code: "ORPHAN_NODE_PLACE",
          nodeId,
          packId: placePack,
          roomId: placeEntry,
          message: `Node "${nodeId}" relay place "${placeEntry}" does not exist in ${placePack}.`,
        });
      } else if (!nodeCovered.has(roomKey(placePack, placeEntry))) {
        findings.push({
          severity: "warning",
          code: "PLACE_NOT_IN_COVERAGE",
          nodeId,
          packId: placePack,
          roomId: placeEntry,
          message: `Node "${nodeId}" host room "${placePack}/${placeEntry}" is missing from its own coverage list.`,
        });
      }
    }
  }

  const stations: RelayStationCoverageRow[] = [];
  let uncoveredRoomCount = 0;

  for (const [packId, tracker] of coveredByStation.entries()) {
    const validRooms = stationRoomsByPack.get(packId);
    if (!validRooms || validRooms.size === 0) continue;
    const uncovered: string[] = [];
    for (const rId of validRooms) {
      if (!tracker.rooms.has(rId)) {
        uncovered.push(rId);
        uncoveredRoomCount++;
        findings.push({
          severity: "warning",
          code: "UNCOVERED_STATION_ROOM",
          nodeId: tracker.nodeId,
          packId,
          roomId: rId,
          message: `Station ${packId} room "${rId}" is not covered by relay node "${tracker.nodeId}" (signal dead-zone).`,
        });
      }
    }
    const coveredCount = validRooms.size - uncovered.length;
    stations.push({
      stationPackId: packId,
      nodeId: tracker.nodeId,
      coveredCount,
      totalRooms: validRooms.size,
      coveragePct: Math.round((coveredCount / validRooms.size) * 100),
      uncoveredRoomIds: uncovered,
    });
  }

  stations.sort((a, b) => a.stationPackId.localeCompare(b.stationPackId));

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const coverageScore = Math.max(0, 100 - errorCount * 16 - warningCount * 6);

  return {
    nodeCount,
    totalCoverageRefs,
    auditedStationCount: stations.length,
    uncoveredRoomCount,
    orphanRefCount,
    duplicateRefCount,
    errorCount,
    warningCount,
    coverageScore,
    stations,
    findings,
  };
}

export function syncRelayStationCoverage(
  relayDef: Record<string, unknown>,
  stationsCatalog: ReadonlyArray<StationCatalogEntry> = [],
): { def: JsonValue; fixedCount: number } {
  const cloned = JSON.parse(JSON.stringify(relayDef)) as Record<string, unknown>;
  const nodes = asRecord(cloned.nodes);
  if (!nodes) return { def: relayDef as JsonValue, fixedCount: 0 };

  const stationRoomsByPack = new Map<string, string[]>();
  for (const st of stationsCatalog) {
    stationRoomsByPack.set(
      st.pack_id,
      st.rooms.map((r) => r.id),
    );
  }

  let fixedCount = 0;
  const globalOwned = new Set<string>();
  const stationOwnerNode = new Map<string, string>();
  const stationCoveredRooms = new Map<string, Set<string>>();

  // Pass 1: clean duplicates, drop orphan refs, and ensure host place is covered
  for (const [nodeId, rawNode] of Object.entries(nodes)) {
    const node = asRecord(rawNode);
    if (!node) continue;
    const rawCov = Array.isArray(node.coverage) ? node.coverage : [];
    const nextCov: Array<{ pack: string; entry: string }> = [];
    const localSeen = new Set<string>();

    for (const rawRef of rawCov) {
      const ref = asRecord(rawRef);
      if (!ref) {
        fixedCount++;
        continue;
      }
      const pack = String(ref.pack ?? "").trim();
      const entry = String(ref.entry ?? "").trim();
      if (!pack || !entry) {
        fixedCount++;
        continue;
      }
      const key = roomKey(pack, entry);
      if (globalOwned.has(key)) {
        fixedCount++;
        continue;
      }
      const validRooms = stationRoomsByPack.get(pack);
      if (validRooms && !validRooms.includes(entry)) {
        fixedCount++;
        continue;
      }
      globalOwned.add(key);
      localSeen.add(key);
      nextCov.push({ pack, entry });
      if (validRooms) {
        if (!stationOwnerNode.has(pack)) stationOwnerNode.set(pack, nodeId);
        let set = stationCoveredRooms.get(pack);
        if (!set) {
          set = new Set<string>();
          stationCoveredRooms.set(pack, set);
        }
        set.add(entry);
      }
    }

    const place = asRecord(node.place);
    const placePack = String(place?.pack ?? "").trim();
    const placeEntry = String(place?.entry ?? "").trim();
    if (placePack && placeEntry) {
      const validPlace = stationRoomsByPack.get(placePack);
      const placeValid = !validPlace || validPlace.includes(placeEntry);
      const key = roomKey(placePack, placeEntry);
      if (placeValid && !localSeen.has(key) && !globalOwned.has(key)) {
        nextCov.push({ pack: placePack, entry: placeEntry });
        globalOwned.add(key);
        localSeen.add(key);
        if (validPlace) {
          if (!stationOwnerNode.has(placePack)) stationOwnerNode.set(placePack, nodeId);
          let set = stationCoveredRooms.get(placePack);
          if (!set) {
            set = new Set<string>();
            stationCoveredRooms.set(placePack, set);
          }
          set.add(placeEntry);
        }
        fixedCount++;
      }
    }

    node.coverage = nextCov;
  }

  // Pass 2: append uncovered rooms for every covered station in catalog
  for (const [packId, ownerNodeId] of stationOwnerNode.entries()) {
    const validRooms = stationRoomsByPack.get(packId);
    const covered = stationCoveredRooms.get(packId);
    const ownerNode = asRecord(nodes[ownerNodeId]);
    if (!validRooms || !covered || !ownerNode || !Array.isArray(ownerNode.coverage)) continue;
    for (const roomId of validRooms) {
      const key = roomKey(packId, roomId);
      if (!covered.has(roomId) && !globalOwned.has(key)) {
        (ownerNode.coverage as Array<{ pack: string; entry: string }>).push({
          pack: packId,
          entry: roomId,
        });
        covered.add(roomId);
        globalOwned.add(key);
        fixedCount++;
      }
    }
  }

  return { def: fixedCount > 0 ? (cloned as JsonValue) : (relayDef as JsonValue), fixedCount };
}
