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
          severity: "error",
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

export type RelayCoverageGrade = "A" | "B" | "C" | "D" | "F";

export interface RelayCoverageReadinessReport {
  audit: RelayCoverageAuditReport;
  totalCatalogStations: number;
  coveredStationCount: number;
  darkStationPackIds: string[];
  stationCoveragePct: number;
  totalAuditedRooms: number;
  coveredAuditedRooms: number;
  roomCoveragePct: number;
  orphanPlaceNodeIds: string[];
  placeNotInCoverageNodeIds: string[];
  orphanCoverageCount: number;
  intraNodeDuplicateCount: number;
  crossNodeCollisionCount: number;
  multiNodeStationPackIds: string[];
  readinessScore: number;
  readinessGrade: RelayCoverageGrade;
  needsHealing: boolean;
}

export interface RelayCoverageHealResult {
  def: JsonValue;
  healed: boolean;
  orphanPlacesRepaired: number;
  hostPlacesAdded: number;
  orphansRemoved: number;
  duplicatesRemoved: number;
  splitConflictsResolved: number;
  deadZonesFilled: number;
  emptyOrMalformedRemoved: number;
  totalFixes: number;
  scoreBefore: number;
  scoreAfter: number;
  summary: string;
}

const ANCHOR_ROOM_KEYWORDS = [
  "relay",
  "comms",
  "maintenance",
  "ops",
  "control",
  "dockmaster",
  "bridge",
] as const;

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isAnchorRoomCandidate(roomId: string): boolean {
  const lower = roomId.toLowerCase();
  for (const kw of ANCHOR_ROOM_KEYWORDS) {
    if (lower.includes(kw)) return true;
  }
  return false;
}

function round1(val: number): number {
  return Math.round(val * 10) / 10;
}

function gradeForScore(score: number): RelayCoverageGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

export function analyzeRelayCoverageReadiness(
  relayDef: Record<string, unknown> | null,
  stationsCatalog: ReadonlyArray<StationCatalogEntry> = [],
): RelayCoverageReadinessReport {
  const audit = auditRelayCoverage(relayDef, stationsCatalog);

  const stationRoomsByPack = new Map<string, Set<string>>();
  for (const st of stationsCatalog) {
    if (!st.pack_id) continue;
    stationRoomsByPack.set(
      st.pack_id,
      new Set(st.rooms.map((r) => r.id)),
    );
  }

  const coveredPackSet = new Set(audit.stations.map((s) => s.stationPackId));
  let totalCatalogStations = 0;
  const darkStationPackIds: string[] = [];
  for (const [packId, rooms] of stationRoomsByPack.entries()) {
    if (rooms.size === 0) continue;
    totalCatalogStations++;
    if (!coveredPackSet.has(packId)) darkStationPackIds.push(packId);
  }
  darkStationPackIds.sort(cmpOrdinal);

  const coveredStationCount = audit.auditedStationCount;
  const stationCoveragePct =
    totalCatalogStations > 0
      ? round1((coveredStationCount / totalCatalogStations) * 100)
      : 100;

  let totalAuditedRooms = 0;
  let coveredAuditedRooms = 0;
  for (const st of audit.stations) {
    totalAuditedRooms += st.totalRooms;
    coveredAuditedRooms += st.coveredCount;
  }
  const roomCoveragePct =
    totalAuditedRooms > 0
      ? round1((coveredAuditedRooms / totalAuditedRooms) * 100)
      : 100;

  const orphanPlaceNodeIds: string[] = [];
  const stationNodesMap = new Map<string, Set<string>>();
  const globalSeen = new Map<string, string>();
  let intraNodeDuplicateCount = 0;
  let crossNodeCollisionCount = 0;

  const nodes = asRecord(relayDef?.nodes);
  if (nodes) {
    const nodeIds = Object.keys(nodes).sort(cmpOrdinal);
    for (const nodeId of nodeIds) {
      const node = asRecord(nodes[nodeId]);
      if (!node) continue;

      const place = asRecord(node.place);
      const placePack = String(place?.pack ?? "").trim();
      const placeEntry = String(place?.entry ?? "").trim();
      if (!placePack || !placeEntry) {
        orphanPlaceNodeIds.push(nodeId);
      } else {
        const validPlaceRooms = stationRoomsByPack.get(placePack);
        if (validPlaceRooms) {
          let owners = stationNodesMap.get(placePack);
          if (!owners) {
            owners = new Set<string>();
            stationNodesMap.set(placePack, owners);
          }
          owners.add(nodeId);
          if (!validPlaceRooms.has(placeEntry)) {
            orphanPlaceNodeIds.push(nodeId);
          }
        }
      }

      const localSeen = new Set<string>();
      const coverage = Array.isArray(node.coverage) ? node.coverage : [];
      for (const rawRef of coverage) {
        const ref = asRecord(rawRef);
        if (!ref) continue;
        const pack = String(ref.pack ?? "").trim();
        const entry = String(ref.entry ?? "").trim();
        if (!pack || !entry) continue;

        const key = roomKey(pack, entry);
        if (localSeen.has(key)) {
          intraNodeDuplicateCount++;
        } else {
          localSeen.add(key);
          if (globalSeen.has(key)) {
            crossNodeCollisionCount++;
          } else {
            globalSeen.set(key, nodeId);
          }
        }

        const validRooms = stationRoomsByPack.get(pack);
        if (validRooms && validRooms.has(entry)) {
          let owners = stationNodesMap.get(pack);
          if (!owners) {
            owners = new Set<string>();
            stationNodesMap.set(pack, owners);
          }
          owners.add(nodeId);
        }
      }
    }
  }

  const placeNotInCoverageSet = new Set<string>();
  let orphanCoverageCount = 0;
  for (const f of audit.findings) {
    if (f.code === "PLACE_NOT_IN_COVERAGE") placeNotInCoverageSet.add(f.nodeId);
    else if (f.code === "ORPHAN_COVERAGE_ROOM") orphanCoverageCount++;
  }
  const placeNotInCoverageNodeIds = Array.from(placeNotInCoverageSet).sort(cmpOrdinal);

  const multiNodeStationPackIds: string[] = [];
  for (const [packId, owners] of stationNodesMap.entries()) {
    if (owners.size > 1) multiNodeStationPackIds.push(packId);
  }
  multiNodeStationPackIds.sort(cmpOrdinal);

  let penalty = 0;
  penalty += Math.min(36, orphanPlaceNodeIds.length * 18);
  penalty += Math.min(20, placeNotInCoverageNodeIds.length * 10);
  penalty += Math.min(20, orphanCoverageCount * 10);
  penalty += Math.min(16, audit.uncoveredRoomCount * 4);
  penalty += Math.min(12, audit.duplicateRefCount * 4);
  penalty += Math.min(12, multiNodeStationPackIds.length * 6);

  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const readinessGrade = gradeForScore(readinessScore);
  const needsHealing =
    audit.errorCount > 0 ||
    audit.warningCount > 0 ||
    orphanPlaceNodeIds.length > 0 ||
    multiNodeStationPackIds.length > 0;

  return {
    audit,
    totalCatalogStations,
    coveredStationCount,
    darkStationPackIds,
    stationCoveragePct,
    totalAuditedRooms,
    coveredAuditedRooms,
    roomCoveragePct,
    orphanPlaceNodeIds,
    placeNotInCoverageNodeIds,
    orphanCoverageCount,
    intraNodeDuplicateCount,
    crossNodeCollisionCount,
    multiNodeStationPackIds,
    readinessScore,
    readinessGrade,
    needsHealing,
  };
}

export function healRelayNetworkCoverage(
  relayDef: Record<string, unknown>,
  stationsCatalog: ReadonlyArray<StationCatalogEntry> = [],
): RelayCoverageHealResult {
  const before = analyzeRelayCoverageReadiness(relayDef, stationsCatalog);
  const noop = (summary: string): RelayCoverageHealResult => ({
    def: relayDef as JsonValue,
    healed: false,
    orphanPlacesRepaired: 0,
    hostPlacesAdded: 0,
    orphansRemoved: 0,
    duplicatesRemoved: 0,
    splitConflictsResolved: 0,
    deadZonesFilled: 0,
    emptyOrMalformedRemoved: 0,
    totalFixes: 0,
    scoreBefore: before.readinessScore,
    scoreAfter: before.readinessScore,
    summary,
  });

  if (!before.needsHealing || !asRecord(relayDef.nodes)) {
    return noop("Relay network station coverage and host anchors are already optimal.");
  }

  const cloned = JSON.parse(JSON.stringify(relayDef)) as Record<string, unknown>;
  const nodes = asRecord(cloned.nodes);
  if (!nodes) return noop("Relay network has no nodes to heal.");

  const stationRoomsByPack = new Map<string, string[]>();
  const stationRoomSetByPack = new Map<string, Set<string>>();
  for (const st of stationsCatalog) {
    if (!st.pack_id) continue;
    const list: string[] = [];
    const set = new Set<string>();
    for (const r of st.rooms) {
      if (!set.has(r.id)) {
        set.add(r.id);
        list.push(r.id);
      }
    }
    stationRoomsByPack.set(st.pack_id, list);
    stationRoomSetByPack.set(st.pack_id, set);
  }

  const nodeIds = Object.keys(nodes)
    .filter((id) => asRecord(nodes[id]) !== null)
    .sort(cmpOrdinal);

  let orphanPlacesRepaired = 0;
  let hostPlacesAdded = 0;
  let orphansRemoved = 0;
  let duplicatesRemoved = 0;
  let splitConflictsResolved = 0;
  let deadZonesFilled = 0;
  let emptyOrMalformedRemoved = 0;

  const reservedHostOwners = new Map<string, string>();
  const stationOwnerNode = new Map<string, string>();
  const nodeHostPlace = new Map<string, { pack: string; entry: string }>();

  // Pass 0a: pre-reserve already-valid host places so nodes with broken/empty places cannot steal them.
  for (const nodeId of nodeIds) {
    const node = asRecord(nodes[nodeId])!;
    const place = asRecord(node.place);
    const placePack = String(place?.pack ?? "").trim();
    const placeEntry = String(place?.entry ?? "").trim();
    if (!placePack || !placeEntry) continue;
    const validSet = stationRoomSetByPack.get(placePack);
    if (validSet && !validSet.has(placeEntry)) continue;
    nodeHostPlace.set(nodeId, { pack: placePack, entry: placeEntry });
    const pKey = roomKey(placePack, placeEntry);
    if (!reservedHostOwners.has(pKey)) reservedHostOwners.set(pKey, nodeId);
    if (validSet && !stationOwnerNode.has(placePack)) {
      stationOwnerNode.set(placePack, nodeId);
    }
  }

  // Pass 0b: repair orphan/empty host place anchors and reserve their host ownership.
  for (const nodeId of nodeIds) {
    if (nodeHostPlace.has(nodeId)) continue;
    const node = asRecord(nodes[nodeId])!;
    const place = asRecord(node.place);
    let placePack = String(place?.pack ?? "").trim();
    let placeEntry = String(place?.entry ?? "").trim();

    const validCovRefs: Array<{ pack: string; entry: string }> = [];
    const rawCov = Array.isArray(node.coverage) ? node.coverage : [];
    for (const rawRef of rawCov) {
      const ref = asRecord(rawRef);
      if (!ref) continue;
      const pack = String(ref.pack ?? "").trim();
      const entry = String(ref.entry ?? "").trim();
      if (!pack || !entry) continue;
      const validSet = stationRoomSetByPack.get(pack);
      if (validSet && !validSet.has(entry)) continue;
      validCovRefs.push({ pack, entry });
    }

    const placeRoomsList = placePack ? stationRoomsByPack.get(placePack) : undefined;
    const placeRoomsSet = placePack ? stationRoomSetByPack.get(placePack) : undefined;

    if (
      placePack &&
      placeRoomsList &&
      placeRoomsList.length > 0 &&
      placeRoomsSet &&
      (!placeEntry || !placeRoomsSet.has(placeEntry))
    ) {
      const inPackCov = validCovRefs.filter((r) => r.pack === placePack);
      const chosen =
        inPackCov.find(
          (r) =>
            isAnchorRoomCandidate(r.entry) &&
            !reservedHostOwners.has(roomKey(placePack, r.entry)),
        )?.entry ??
        placeRoomsList.find(
          (rid) =>
            isAnchorRoomCandidate(rid) &&
            !reservedHostOwners.has(roomKey(placePack, rid)),
        ) ??
        inPackCov.find((r) => !reservedHostOwners.has(roomKey(placePack, r.entry)))
          ?.entry ??
        placeRoomsList.find((rid) => !reservedHostOwners.has(roomKey(placePack, rid))) ??
        placeRoomsList[0]!;
      node.place = { pack: placePack, entry: chosen };
      placeEntry = chosen;
      orphanPlacesRepaired++;
    } else if ((!placePack || !placeEntry) && validCovRefs.length > 0) {
      const unownedPackRefs = validCovRefs.filter(
        (r) => !stationOwnerNode.has(r.pack) || stationOwnerNode.get(r.pack) === nodeId,
      );
      const pool = unownedPackRefs.length > 0 ? unownedPackRefs : validCovRefs;
      const chosen =
        pool.find(
          (r) =>
            isAnchorRoomCandidate(r.entry) &&
            !reservedHostOwners.has(roomKey(r.pack, r.entry)),
        ) ??
        pool.find((r) => !reservedHostOwners.has(roomKey(r.pack, r.entry))) ??
        pool[0]!;
      node.place = { pack: chosen.pack, entry: chosen.entry };
      placePack = chosen.pack;
      placeEntry = chosen.entry;
      orphanPlacesRepaired++;
    }

    if (placePack && placeEntry) {
      const validSet = stationRoomSetByPack.get(placePack);
      const placeValid = !validSet || validSet.has(placeEntry);
      if (placeValid) {
        nodeHostPlace.set(nodeId, { pack: placePack, entry: placeEntry });
        const pKey = roomKey(placePack, placeEntry);
        if (!reservedHostOwners.has(pKey)) reservedHostOwners.set(pKey, nodeId);
        if (validSet && !stationOwnerNode.has(placePack)) {
          stationOwnerNode.set(placePack, nodeId);
        }
      }
    }
  }

  // Pass 1: clean malformed/orphan/duplicate/split refs and ensure host place is covered.
  const globalOwned = new Set<string>();
  const stationCovered = new Map<string, Set<string>>();

  for (const nodeId of nodeIds) {
    const node = asRecord(nodes[nodeId])!;
    const rawCov = Array.isArray(node.coverage) ? node.coverage : [];
    const nextCov: Array<{ pack: string; entry: string }> = [];
    const localSeen = new Set<string>();

    for (const rawRef of rawCov) {
      const ref = asRecord(rawRef);
      if (!ref) {
        emptyOrMalformedRemoved++;
        continue;
      }
      const pack = String(ref.pack ?? "").trim();
      const entry = String(ref.entry ?? "").trim();
      if (!pack || !entry) {
        emptyOrMalformedRemoved++;
        continue;
      }
      const validSet = stationRoomSetByPack.get(pack);
      if (validSet && !validSet.has(entry)) {
        orphansRemoved++;
        continue;
      }
      const key = roomKey(pack, entry);
      if (localSeen.has(key)) {
        duplicatesRemoved++;
        continue;
      }
      const reservedOwner = reservedHostOwners.get(key);
      if (reservedOwner !== undefined && reservedOwner !== nodeId) {
        duplicatesRemoved++;
        continue;
      }
      if (globalOwned.has(key)) {
        duplicatesRemoved++;
        continue;
      }
      if (validSet && stationOwnerNode.has(pack) && stationOwnerNode.get(pack) !== nodeId) {
        splitConflictsResolved++;
        continue;
      }

      globalOwned.add(key);
      localSeen.add(key);
      nextCov.push({ pack, entry });
      if (validSet) {
        if (!stationOwnerNode.has(pack)) stationOwnerNode.set(pack, nodeId);
        let covered = stationCovered.get(pack);
        if (!covered) {
          covered = new Set<string>();
          stationCovered.set(pack, covered);
        }
        covered.add(entry);
      }
    }

    const hp = nodeHostPlace.get(nodeId);
    if (hp) {
      const pKey = roomKey(hp.pack, hp.entry);
      const validSet = stationRoomSetByPack.get(hp.pack);
      const ownerMatches =
        !validSet || !stationOwnerNode.has(hp.pack) || stationOwnerNode.get(hp.pack) === nodeId;
      if (ownerMatches && !localSeen.has(pKey) && !globalOwned.has(pKey)) {
        nextCov.push({ pack: hp.pack, entry: hp.entry });
        globalOwned.add(pKey);
        localSeen.add(pKey);
        if (validSet) {
          if (!stationOwnerNode.has(hp.pack)) stationOwnerNode.set(hp.pack, nodeId);
          let covered = stationCovered.get(hp.pack);
          if (!covered) {
            covered = new Set<string>();
            stationCovered.set(hp.pack, covered);
          }
          covered.add(hp.entry);
        }
        hostPlacesAdded++;
      }
    }

    node.coverage = nextCov;
  }

  // Pass 2: fill 100% of dead-zone rooms for every owned catalog station.
  for (const packId of Array.from(stationOwnerNode.keys()).sort(cmpOrdinal)) {
    const ownerNodeId = stationOwnerNode.get(packId)!;
    const ownerNode = asRecord(nodes[ownerNodeId]);
    const allRooms = stationRoomsByPack.get(packId);
    if (!ownerNode || !Array.isArray(ownerNode.coverage) || !allRooms) continue;
    let covered = stationCovered.get(packId);
    if (!covered) {
      covered = new Set<string>();
      stationCovered.set(packId, covered);
    }
    const covArr = ownerNode.coverage as Array<{ pack: string; entry: string }>;
    for (const rid of allRooms) {
      const key = roomKey(packId, rid);
      if (!covered.has(rid) && !globalOwned.has(key)) {
        covArr.push({ pack: packId, entry: rid });
        covered.add(rid);
        globalOwned.add(key);
        deadZonesFilled++;
      }
    }
  }

  const totalFixes =
    orphanPlacesRepaired +
    hostPlacesAdded +
    orphansRemoved +
    duplicatesRemoved +
    splitConflictsResolved +
    deadZonesFilled +
    emptyOrMalformedRemoved;

  if (totalFixes === 0) {
    return noop("No automated relay coverage repairs were applicable.");
  }

  // Pass 3: canonically sort each node's coverage by (pack, entry).
  for (const nodeId of nodeIds) {
    const node = asRecord(nodes[nodeId])!;
    if (Array.isArray(node.coverage)) {
      (node.coverage as Array<{ pack: string; entry: string }>).sort(
        (a, b) => cmpOrdinal(a.pack, b.pack) || cmpOrdinal(a.entry, b.entry),
      );
    }
  }

  const after = analyzeRelayCoverageReadiness(cloned, stationsCatalog);
  const parts: string[] = [];
  if (orphanPlacesRepaired > 0) parts.push(`${orphanPlacesRepaired} host anchor(s) repaired`);
  if (hostPlacesAdded > 0) parts.push(`${hostPlacesAdded} host room(s) covered`);
  if (orphansRemoved > 0) parts.push(`${orphansRemoved} orphan ref(s) pruned`);
  if (duplicatesRemoved > 0) parts.push(`${duplicatesRemoved} duplicate(s) removed`);
  if (splitConflictsResolved > 0) parts.push(`${splitConflictsResolved} split ref(s) consolidated`);
  if (deadZonesFilled > 0) parts.push(`${deadZonesFilled} dead-zone(s) filled`);
  if (emptyOrMalformedRemoved > 0) parts.push(`${emptyOrMalformedRemoved} empty ref(s) dropped`);

  return {
    def: cloned as JsonValue,
    healed: true,
    orphanPlacesRepaired,
    hostPlacesAdded,
    orphansRemoved,
    duplicatesRemoved,
    splitConflictsResolved,
    deadZonesFilled,
    emptyOrMalformedRemoved,
    totalFixes,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    summary: `Healed relay network coverage (${totalFixes} fix(es): ${parts.join(", ")}) — readiness ${before.readinessScore}% -> ${after.readinessScore}%.`,
  };
}

/** Locate the first deterministic `relay_network` entry in a pack document. */
export function extractRelayNetworkEntry(
  doc: JsonValue | null,
): { entryId: string; def: Record<string, unknown> } | null {
  const root = asRecord(doc);
  const entries = asRecord(root?.entries);
  if (!entries) return null;
  for (const key of Object.keys(entries).sort(cmpOrdinal)) {
    const entry = asRecord(entries[key]);
    if (entry && entry.kind === "relay_network") {
      const def = asRecord(entry.def);
      if (def) return { entryId: key, def };
    }
  }
  return null;
}

/** Document-level wrapper matching Unity `TacSimRelayCoverageAuditModel.HealCoverage`. */
export function healRelayNetworkPack(
  doc: JsonValue,
  stationsCatalog: ReadonlyArray<StationCatalogEntry> = [],
): { doc: JsonValue; result: RelayCoverageHealResult } {
  const found = extractRelayNetworkEntry(doc);
  if (!found) {
    return {
      doc,
      result: {
        def: doc,
        healed: false,
        orphanPlacesRepaired: 0,
        hostPlacesAdded: 0,
        orphansRemoved: 0,
        duplicatesRemoved: 0,
        splitConflictsResolved: 0,
        deadZonesFilled: 0,
        emptyOrMalformedRemoved: 0,
        totalFixes: 0,
        scoreBefore: 100,
        scoreAfter: 100,
        summary: "No relay_network entry found in document.",
      },
    };
  }
  const res = healRelayNetworkCoverage(found.def, stationsCatalog);
  if (!res.healed) return { doc, result: res };
  const clonedDoc = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clonedDoc.entries);
  const entry = entries ? asRecord(entries[found.entryId]) : null;
  if (entry) entry.def = res.def;
  return { doc: clonedDoc as JsonValue, result: res };
}
