// Pure DOM-free Pack Dependency DAG, Transitive Blast-Radius Analyzer,
// Topological Publish-Order Sorter, and Cascade Requires Pin Synchronizer
// for the Content Studio Source-Tree Workspace (PR 31).
import type { JsonValue } from "../proto";
import type { PackSummary } from "./store";

export type DependencyEdgeStatus = "ok" | "version_drift" | "missing" | "self_cycle";

export interface PackDependencyEdge {
  fromPackId: string;
  toPackId: string;
  requiredVersion: number;
  actualVersion: number | null;
  status: DependencyEdgeStatus;
}

export interface PackDependencyNode {
  id: string;
  repoPath: string;
  version: number | null;
  staged: boolean;
  layer: number;
  x: number;
  y: number;
  directDeps: string[];
  directDependents: string[];
  transitiveBlastRadius: string[];
  inCycle: boolean;
}

export interface PackDependencyDagReport {
  nodes: PackDependencyNode[];
  edges: PackDependencyEdge[];
  publishOrder: string[];
  cyclePackIds: string[];
  driftCount: number;
  missingCount: number;
  selfCycleCount: number;
  duplicateRequiresCount: number;
  width: number;
  height: number;
}

export interface SyncRequiresResult {
  updates: Array<{ id: string; nextDoc: JsonValue }>;
  syncedPins: number;
  summary: string;
}

type JsonObject = { [key: string]: JsonValue };

function asObject(val: JsonValue | undefined): JsonObject | null {
  if (val && typeof val === "object" && !Array.isArray(val)) {
    return val as JsonObject;
  }
  return null;
}

function asArray(val: JsonValue | undefined): JsonValue[] {
  return Array.isArray(val) ? val : [];
}

function asString(val: JsonValue | undefined, fallback = ""): string {
  return typeof val === "string" ? val : fallback;
}

function asNumber(val: JsonValue | undefined, fallback = 0): number {
  return typeof val === "number" && Number.isFinite(val) ? val : fallback;
}

function cloneJson<T extends JsonValue>(doc: T): T {
  return JSON.parse(JSON.stringify(doc)) as T;
}

function extractManifestMeta(
  file: { id: string; currentDoc: JsonValue },
): {
  packId: string;
  version: number | null;
  requires: Array<{ id: string; version: number }>;
} {
  const root = asObject(file.currentDoc);
  const manifest = asObject(root?.manifest);
  const packId = asString(manifest?.id, file.id);
  const version =
    typeof manifest?.version === "number" && Number.isFinite(manifest.version)
      ? Math.round(manifest.version)
      : null;

  const requires: Array<{ id: string; version: number }> = [];
  for (const raw of asArray(manifest?.requires)) {
    const req = asObject(raw);
    const reqId = asString(req?.id);
    if (!reqId) continue;
    requires.push({
      id: reqId,
      version: Math.max(0, Math.round(asNumber(req?.version, 1))),
    });
  }
  return { packId, version, requires };
}

/** The version of a pack: of the text that is staged here, or of the one that the catalog lists. */
export interface HeldPackVersion {
  version: number;
  staged: boolean;
}

/**
 * Whether a pin is out of date. The catalog lists what the server was built with, and the base branch
 * may have a newer version of a pack that is not staged, so a newer pin on it is left to the author.
 */
export function isStalePin(pinned: number, held: HeldPackVersion): boolean {
  return held.staged ? pinned !== held.version : pinned < held.version;
}

export function buildPackDependencyDag(
  stagedFiles: ReadonlyArray<{
    id: string;
    repoPath: string;
    currentDoc: JsonValue;
  }>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
): PackDependencyDagReport {
  const stagedById = new Map<
    string,
    {
      id: string;
      repoPath: string;
      version: number | null;
      requires: Array<{ id: string; version: number }>;
    }
  >();

  for (const f of stagedFiles) {
    const meta = extractManifestMeta(f);
    stagedById.set(meta.packId, {
      id: meta.packId,
      repoPath: f.repoPath,
      version: meta.version,
      requires: meta.requires,
    });
  }

  const catalogById = new Map<string, Pick<PackSummary, "id" | "repo_path" | "version">>();
  for (const cp of catalogPacks) {
    catalogById.set(cp.id, cp);
  }

  // Collect staged nodes + any directly referenced external upstream nodes
  const allNodeIds = new Set<string>(stagedById.keys());
  const edges: PackDependencyEdge[] = [];
  const depsMap = new Map<string, string[]>();
  const dependentsMap = new Map<string, string[]>();
  let selfCycleCount = 0;
  let duplicateRequiresCount = 0;

  for (const s of stagedById.values()) {
    const depIds: string[] = [];
    const seenReqIds = new Set<string>();
    for (const req of s.requires) {
      if (seenReqIds.has(req.id)) {
        duplicateRequiresCount += 1;
      } else {
        seenReqIds.add(req.id);
        depIds.push(req.id);
      }
      allNodeIds.add(req.id);

      const stagedTarget = stagedById.get(req.id);
      const catalogTarget = catalogById.get(req.id);
      const actualVersion =
        stagedTarget?.version ?? catalogTarget?.version ?? null;

      let status: DependencyEdgeStatus = "ok";
      if (req.id === s.id) {
        status = "self_cycle";
        selfCycleCount += 1;
      } else if (actualVersion === null) {
        status = "missing";
      } else if (isStalePin(req.version, { version: actualVersion, staged: stagedTarget !== undefined })) {
        status = "version_drift";
      }

      edges.push({
        fromPackId: s.id,
        toPackId: req.id,
        requiredVersion: req.version,
        actualVersion,
        status,
      });

      if (req.id !== s.id) {
        const list = dependentsMap.get(req.id) ?? [];
        if (!list.includes(s.id)) list.push(s.id);
        dependentsMap.set(req.id, list);
      }
    }
    depsMap.set(s.id, depIds);
  }

  // Topological sort (upstream dependencies first -> downstream dependents last) over staged packs
  const stagedIds = [...stagedById.keys()].sort();
  const inDegree = new Map<string, number>();
  const stagedDependents = new Map<string, string[]>();
  for (const sid of stagedIds) {
    inDegree.set(sid, 0);
    stagedDependents.set(sid, []);
  }
  for (const sid of stagedIds) {
    for (const dep of depsMap.get(sid) ?? []) {
      if (dep === sid) {
        // Direct self-dependency blocks topological publish and flags a cycle
        inDegree.set(sid, (inDegree.get(sid) ?? 0) + 1);
      } else if (stagedById.has(dep)) {
        inDegree.set(sid, (inDegree.get(sid) ?? 0) + 1);
        stagedDependents.get(dep)?.push(sid);
      }
    }
  }

  const queue: string[] = stagedIds.filter((id) => (inDegree.get(id) ?? 0) === 0);
  const publishOrder: string[] = [];
  while (queue.length > 0) {
    queue.sort();
    const cur = queue.shift();
    if (!cur) break;
    publishOrder.push(cur);
    for (const next of stagedDependents.get(cur) ?? []) {
      const rem = (inDegree.get(next) ?? 1) - 1;
      inDegree.set(next, rem);
      if (rem === 0) queue.push(next);
    }
  }

  const publishSet = new Set(publishOrder);
  const canReachSelf = (startId: string): boolean => {
    const visited = new Set<string>();
    const q: string[] = [];
    for (const d of depsMap.get(startId) ?? []) {
      if (d === startId) return true;
      if (stagedById.has(d) && !visited.has(d)) {
        visited.add(d);
        q.push(d);
      }
    }
    while (q.length > 0) {
      const cur = q.shift()!;
      for (const nxt of depsMap.get(cur) ?? []) {
        if (nxt === startId) return true;
        if (stagedById.has(nxt) && !visited.has(nxt)) {
          visited.add(nxt);
          q.push(nxt);
        }
      }
    }
    return false;
  };
  const cyclePackIds = stagedIds.filter((id) => !publishSet.has(id) && canReachSelf(id));
  const cycleSet = new Set(cyclePackIds);

  // Layer assignment: upstream roots at layer 0, dependents at max(dep.layer)+1
  const layerOf = new Map<string, number>();
  const computeLayer = (id: string, visiting: Set<string>): number => {
    const cached = layerOf.get(id);
    if (cached !== undefined) return cached;
    if (visiting.has(id)) return 1;
    visiting.add(id);
    const deps = depsMap.get(id) ?? [];
    let best = 0;
    for (const d of deps) {
      if (d === id) continue;
      best = Math.max(best, computeLayer(d, visiting) + 1);
    }
    visiting.delete(id);
    layerOf.set(id, best);
    return best;
  };

  for (const id of allNodeIds) {
    computeLayer(id, new Set());
  }

  // Transitive blast radius for each node (BFS along reverse edges)
  const computeBlastRadius = (startId: string): string[] => {
    const seen = new Set<string>();
    const q: string[] = [...(dependentsMap.get(startId) ?? [])];
    while (q.length > 0) {
      const cur = q.shift();
      if (!cur || seen.has(cur) || cur === startId) continue;
      seen.add(cur);
      for (const nxt of dependentsMap.get(cur) ?? []) {
        if (!seen.has(nxt)) q.push(nxt);
      }
    }
    return [...seen].sort();
  };

  // Layout nodes into columns by layer
  const byLayer = new Map<number, string[]>();
  for (const id of allNodeIds) {
    const l = layerOf.get(id) ?? 0;
    const arr = byLayer.get(l) ?? [];
    arr.push(id);
    byLayer.set(l, arr);
  }
  const layerNums = [...byLayer.keys()].sort((a, b) => a - b);
  let maxRows = 1;
  for (const l of layerNums) {
    const list = byLayer.get(l);
    if (list) {
      list.sort();
      maxRows = Math.max(maxRows, list.length);
    }
  }

  const colSpacing = 190;
  const rowSpacing = 48;
  const width = Math.max(320, layerNums.length * colSpacing + 40);
  const height = Math.max(120, maxRows * rowSpacing + 36);

  const nodes: PackDependencyNode[] = [];
  for (let colIdx = 0; colIdx < layerNums.length; colIdx++) {
    const l = layerNums[colIdx] ?? 0;
    const list = byLayer.get(l) ?? [];
    for (let rowIdx = 0; rowIdx < list.length; rowIdx++) {
      const id = list[rowIdx];
      if (!id) continue;
      const staged = stagedById.get(id);
      const cat = catalogById.get(id);
      nodes.push({
        id,
        repoPath: staged?.repoPath ?? cat?.repo_path ?? id,
        version: staged?.version ?? cat?.version ?? null,
        staged: Boolean(staged),
        layer: l,
        x: 95 + colIdx * colSpacing,
        y: 30 + rowIdx * rowSpacing,
        directDeps: depsMap.get(id) ?? [],
        directDependents: dependentsMap.get(id) ?? [],
        transitiveBlastRadius: computeBlastRadius(id),
        inCycle: cycleSet.has(id),
      });
    }
  }

  return {
    nodes,
    edges,
    publishOrder,
    cyclePackIds,
    driftCount: edges.filter((e) => e.status === "version_drift").length,
    missingCount: edges.filter((e) => e.status === "missing").length,
    selfCycleCount,
    duplicateRequiresCount,
    width,
    height,
  };
}

export function syncStagedRequiresVersions(
  stagedFiles: ReadonlyArray<{
    id: string;
    repoPath: string;
    currentDoc: JsonValue;
  }>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
): SyncRequiresResult {
  const versionMap = new Map<string, HeldPackVersion>();
  for (const cp of catalogPacks) {
    versionMap.set(cp.id, { version: cp.version, staged: false });
  }
  for (const f of stagedFiles) {
    const meta = extractManifestMeta(f);
    if (meta.version !== null) {
      versionMap.set(meta.packId, { version: meta.version, staged: true });
    }
  }

  const updates: Array<{ id: string; nextDoc: JsonValue }> = [];
  let syncedPins = 0;

  for (const f of stagedFiles) {
    const next = cloneJson(f.currentDoc);
    const root = asObject(next);
    const manifest = asObject(root?.manifest);
    const packId = asString(manifest?.id, f.id);
    const reqs = asArray(manifest?.requires);
    if (!manifest || !Array.isArray(manifest.requires)) continue;

    let touched = false;
    const cleanedReqs: JsonValue[] = [];
    const seenIds = new Set<string>();

    for (const raw of reqs) {
      const req = asObject(raw);
      const reqId = asString(req?.id);
      if (!req || !reqId) {
        cleanedReqs.push(raw);
        continue;
      }
      // Strip illegal self-dependency or duplicate requires entry
      if (reqId === packId || seenIds.has(reqId)) {
        touched = true;
        syncedPins += 1;
        continue;
      }
      seenIds.add(reqId);
      const held = versionMap.get(reqId);
      if (held !== undefined && isStalePin(asNumber(req.version, 0), held)) {
        req.version = held.version;
        touched = true;
        syncedPins += 1;
      }
      cleanedReqs.push(req);
    }

    if (touched) {
      manifest.requires = cleanedReqs;
      updates.push({ id: f.id, nextDoc: next });
    }
  }

  const summary =
    syncedPins > 0
      ? `Synchronized ${syncedPins} requires pin(s) across ${updates.length} staged pack(s).`
      : "All staged pack dependency pins are already up to date.";

  return { updates, syncedPins, summary };
}

export interface PackNodeImpact {
  node: PackDependencyNode;
  transitiveUpstream: string[];
  transitiveDownstream: string[];
  highlightedNodeIds: string[];
  outgoingEdges: PackDependencyEdge[];
  incomingEdges: PackDependencyEdge[];
}

/**
 * Compute full transitive upstream dependencies and downstream blast-radius impact
 * for a single node inside a {@link PackDependencyDagReport}.
 */
export function inspectPackNodeImpact(
  dag: PackDependencyDagReport,
  packId: string,
): PackNodeImpact | null {
  const byId = new Map(dag.nodes.map((n) => [n.id, n]));
  const node = byId.get(packId);
  if (!node) return null;

  const upstreamSeen = new Set<string>();
  const q: string[] = [...node.directDeps];
  while (q.length > 0) {
    const cur = q.shift();
    if (!cur || cur === packId || upstreamSeen.has(cur)) continue;
    upstreamSeen.add(cur);
    const curNode = byId.get(cur);
    if (curNode) {
      for (const dep of curNode.directDeps) {
        if (!upstreamSeen.has(dep) && dep !== packId) q.push(dep);
      }
    }
  }
  const transitiveUpstream = [...upstreamSeen].sort();
  const transitiveDownstream = [...node.transitiveBlastRadius];
  const highlightedSet = new Set<string>([
    packId,
    ...transitiveUpstream,
    ...transitiveDownstream,
  ]);
  const highlightedNodeIds = [...highlightedSet].sort();

  const outgoingEdges = dag.edges.filter((e) => e.fromPackId === packId);
  const incomingEdges = dag.edges.filter((e) => e.toPackId === packId);

  return {
    node,
    transitiveUpstream,
    transitiveDownstream,
    highlightedNodeIds,
    outgoingEdges,
    incomingEdges,
  };
}

/** Format a PR-ready Markdown summary of the staged pack dependency graph, publish order, and pin diagnostics. */
export function formatPackDagSummary(dag: PackDependencyDagReport): string {
  const lines: string[] = [
    `### Pack Dependency Graph (${dag.nodes.length} packs, ${dag.edges.length} requires)`,
    `- **Version drift**: ${dag.driftCount} | **Missing**: ${dag.missingCount} | **Cycles**: ${dag.cyclePackIds.length} | **Duplicate requires**: ${dag.duplicateRequiresCount}`,
  ];
  if (dag.publishOrder.length > 0) {
    lines.push(
      `- **Safe publish order**: ${dag.publishOrder.map((id, idx) => `${idx + 1}. \`${id}\``).join(" -> ")}`,
    );
  }
  if (dag.cyclePackIds.length > 0) {
    lines.push(`- **Cycle packs**: ${dag.cyclePackIds.map((id) => `\`${id}\``).join(", ")}`);
  }
  const flaggedEdges = dag.edges.filter((e) => e.status !== "ok");
  if (flaggedEdges.length > 0) {
    lines.push("");
    lines.push("#### Flagged Dependency Pins");
    for (const e of flaggedEdges) {
      const actual = e.actualVersion === null ? "missing" : `v${e.actualVersion}`;
      lines.push(`- \`${e.fromPackId}\` -> \`${e.toPackId}\`: requires v${e.requiredVersion}, actual ${actual} (${e.status})`);
    }
  }
  return `${lines.join("\n")}\n`;
}

export type PackReleaseReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface PackReleaseWave {
  waveIndex: number;
  packIds: string[];
}

export interface PackDiamondConflict {
  targetPackId: string;
  requiredVersions: number[];
  actualVersion: number | null;
  requesters: string[];
}

export interface PackCycleBackEdge {
  fromPackId: string;
  toPackId: string;
}

export interface PackReleaseWavePlan {
  dag: PackDependencyDagReport;
  waves: PackReleaseWave[];
  waveCount: number;
  maxParallelism: number;
  criticalPath: string[];
  blockedPackIds: string[];
  diamondConflicts: PackDiamondConflict[];
  cycleBackEdges: PackCycleBackEdge[];
  unsortedRequiresPackIds: string[];
  releaseReadinessScore: number;
  releaseReadinessGrade: PackReleaseReadinessGrade;
  needsHealing: boolean;
}

export interface PackReleaseHealResult {
  updates: Array<{ id: string; nextDoc: JsonValue }>;
  healed: boolean;
  selfCyclesRemoved: number;
  cyclesBroken: number;
  duplicatesRemoved: number;
  missingPruned: number;
  pinsSynced: number;
  reorderedPacks: number;
  scoreBefore: number;
  scoreAfter: number;
  waveCountBefore: number;
  waveCountAfter: number;
  summary: string;
}

function compareOrdinalDag(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * Plan parallelizable staged release waves, critical-path pack chain, diamond dependency
 * version conflicts, multi-pack cycle back-edges, and canonical requires ordering.
 */
export function planPackReleaseWaves(
  stagedFiles: ReadonlyArray<{
    id: string;
    repoPath: string;
    currentDoc: JsonValue;
  }>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
): PackReleaseWavePlan {
  const dag = buildPackDependencyDag(stagedFiles, catalogPacks);

  const stagedById = new Map<
    string,
    { id: string; packId: string; requires: Array<{ id: string; version: number }> }
  >();
  for (const f of stagedFiles) {
    const meta = extractManifestMeta(f);
    stagedById.set(meta.packId, {
      id: f.id,
      packId: meta.packId,
      requires: meta.requires,
    });
  }
  const stagedIds = [...stagedById.keys()].sort(compareOrdinalDag);
  const stagedSet = new Set<string>(stagedIds);

  // 1. Diamond dependency version conflicts across non-self edges
  const reqVersionsByTarget = new Map<
    string,
    { versions: Set<number>; actual: number | null; requesters: Set<string> }
  >();
  for (const e of dag.edges) {
    if (e.status === "self_cycle") continue;
    let bucket = reqVersionsByTarget.get(e.toPackId);
    if (!bucket) {
      bucket = {
        versions: new Set<number>(),
        actual: e.actualVersion,
        requesters: new Set<string>(),
      };
      reqVersionsByTarget.set(e.toPackId, bucket);
    }
    bucket.versions.add(e.requiredVersion);
    bucket.requesters.add(e.fromPackId);
  }
  const diamondConflicts: PackDiamondConflict[] = [];
  for (const [targetPackId, bucket] of reqVersionsByTarget.entries()) {
    if (bucket.versions.size >= 2) {
      diamondConflicts.push({
        targetPackId,
        requiredVersions: [...bucket.versions].sort((a, b) => a - b),
        actualVersion: bucket.actual,
        requesters: [...bucket.requesters].sort(compareOrdinalDag),
      });
    }
  }
  diamondConflicts.sort((a, b) => compareOrdinalDag(a.targetPackId, b.targetPackId));

  // 2. Deterministic multi-pack cycle back-edges (staged-only non-self edges)
  const workDeps = new Map<string, Set<string>>();
  for (const sid of stagedIds) {
    const depSet = new Set<string>();
    const meta = stagedById.get(sid);
    if (meta) {
      for (const req of meta.requires) {
        if (req.id !== sid && stagedSet.has(req.id)) {
          depSet.add(req.id);
        }
      }
    }
    workDeps.set(sid, depSet);
  }

  const canReachSelfWork = (startId: string): boolean => {
    const visited = new Set<string>();
    const q: string[] = [];
    for (const d of workDeps.get(startId) ?? []) {
      if (d === startId) return true;
      if (!visited.has(d)) {
        visited.add(d);
        q.push(d);
      }
    }
    while (q.length > 0) {
      const cur = q.shift()!;
      for (const nxt of workDeps.get(cur) ?? []) {
        if (nxt === startId) return true;
        if (!visited.has(nxt)) {
          visited.add(nxt);
          q.push(nxt);
        }
      }
    }
    return false;
  };

  const cycleBackEdges: PackCycleBackEdge[] = [];
  for (let guard = 0; guard < stagedIds.length * stagedIds.length + 1; guard++) {
    const inDeg = new Map<string, number>();
    const rev = new Map<string, string[]>();
    for (const sid of stagedIds) {
      inDeg.set(sid, (workDeps.get(sid) ?? new Set()).size);
      rev.set(sid, []);
    }
    for (const sid of stagedIds) {
      for (const d of workDeps.get(sid) ?? []) {
        rev.get(d)?.push(sid);
      }
    }
    const q: string[] = stagedIds.filter((sid) => (inDeg.get(sid) ?? 0) === 0);
    const resolved = new Set<string>();
    while (q.length > 0) {
      const cur = q.shift()!;
      resolved.add(cur);
      for (const nxt of rev.get(cur) ?? []) {
        const rem = (inDeg.get(nxt) ?? 1) - 1;
        inDeg.set(nxt, rem);
        if (rem === 0) q.push(nxt);
      }
    }
    if (resolved.size === stagedIds.length) break;

    const inCycle = new Set<string>();
    for (const sid of stagedIds) {
      if (!resolved.has(sid) && canReachSelfWork(sid)) {
        inCycle.add(sid);
      }
    }
    if (inCycle.size === 0) break;

    let bestFrom = "";
    let bestTo = "";
    for (const u of inCycle) {
      for (const v of workDeps.get(u) ?? []) {
        if (!inCycle.has(v)) continue;
        if (
          !bestFrom ||
          compareOrdinalDag(u, bestFrom) > 0 ||
          (u === bestFrom && compareOrdinalDag(v, bestTo) < 0)
        ) {
          bestFrom = u;
          bestTo = v;
        }
      }
    }
    if (!bestFrom || !bestTo) break;
    cycleBackEdges.push({ fromPackId: bestFrom, toPackId: bestTo });
    workDeps.get(bestFrom)?.delete(bestTo);
  }
  cycleBackEdges.sort(
    (a, b) =>
      compareOrdinalDag(a.fromPackId, b.fromPackId) ||
      compareOrdinalDag(a.toPackId, b.toPackId),
  );

  // 3. Wave-by-wave Kahn leveling over staged packs (respecting self-cycles)
  const waveInDeg = new Map<string, number>();
  const waveDeps = new Map<string, Set<string>>();
  const waveRev = new Map<string, string[]>();
  for (const sid of stagedIds) {
    waveInDeg.set(sid, 0);
    waveDeps.set(sid, new Set<string>());
    waveRev.set(sid, []);
  }
  for (const sid of stagedIds) {
    const seen = new Set<string>();
    const meta = stagedById.get(sid);
    if (!meta) continue;
    for (const req of meta.requires) {
      if (seen.has(req.id)) continue;
      seen.add(req.id);
      if (req.id === sid) {
        waveInDeg.set(sid, (waveInDeg.get(sid) ?? 0) + 1);
      } else if (stagedSet.has(req.id)) {
        waveInDeg.set(sid, (waveInDeg.get(sid) ?? 0) + 1);
        waveDeps.get(sid)?.add(req.id);
        waveRev.get(req.id)?.push(sid);
      }
    }
  }

  const waves: PackReleaseWave[] = [];
  const placed = new Set<string>();
  let frontier = stagedIds.filter((sid) => (waveInDeg.get(sid) ?? 0) === 0);
  while (frontier.length > 0) {
    frontier.sort(compareOrdinalDag);
    waves.push({ waveIndex: waves.length, packIds: frontier });
    const nextFrontier: string[] = [];
    for (const cur of frontier) {
      placed.add(cur);
      for (const nxt of waveRev.get(cur) ?? []) {
        const rem = (waveInDeg.get(nxt) ?? 1) - 1;
        waveInDeg.set(nxt, rem);
        if (rem === 0) nextFrontier.push(nxt);
      }
    }
    frontier = nextFrontier;
  }

  const blockedPackIds = stagedIds.filter((sid) => !placed.has(sid));
  const maxParallelism = waves.reduce((m, w) => Math.max(m, w.packIds.length), 0);

  // 4. Critical-path chain across placed waves
  const bestLen = new Map<string, number>();
  const bestPrev = new Map<string, string | null>();
  for (const w of waves) {
    for (const pid of w.packIds) {
      let maxPrevLen = 0;
      let chosenPrev: string | null = null;
      const depsSorted = [...(waveDeps.get(pid) ?? [])].sort(compareOrdinalDag);
      for (const d of depsSorted) {
        if (!placed.has(d)) continue;
        const dLen = bestLen.get(d) ?? 0;
        if (dLen > maxPrevLen) {
          maxPrevLen = dLen;
          chosenPrev = d;
        }
      }
      bestLen.set(pid, maxPrevLen + 1);
      bestPrev.set(pid, chosenPrev);
    }
  }

  let bestEnd: string | null = null;
  let bestEndLen = 0;
  for (const pid of stagedIds) {
    if (!placed.has(pid)) continue;
    const l = bestLen.get(pid) ?? 0;
    if (l > bestEndLen) {
      bestEndLen = l;
      bestEnd = pid;
    }
  }
  const criticalPath: string[] = [];
  let cursor = bestEnd;
  while (cursor) {
    criticalPath.push(cursor);
    cursor = bestPrev.get(cursor) ?? null;
  }
  criticalPath.reverse();

  // 5. Canonical requires order check
  const unsortedRequiresPackIds: string[] = [];
  for (const sid of stagedIds) {
    const meta = stagedById.get(sid);
    if (!meta || meta.requires.length < 2) continue;
    for (let i = 1; i < meta.requires.length; i++) {
      if (compareOrdinalDag(meta.requires[i - 1]!.id, meta.requires[i]!.id) > 0) {
        unsortedRequiresPackIds.push(sid);
        break;
      }
    }
  }

  // 6. Release readiness score & grade
  let penalty = 0;
  penalty += Math.min(35, dag.cyclePackIds.length * 15 + dag.selfCycleCount * 15);
  penalty += Math.min(25, dag.missingCount * 15);
  penalty += Math.min(20, dag.driftCount * 6);
  penalty += Math.min(15, diamondConflicts.length * 10);
  penalty += Math.min(5, dag.duplicateRequiresCount * 5);

  const releaseReadinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const releaseReadinessGrade: PackReleaseReadinessGrade =
    releaseReadinessScore >= 90
      ? "A"
      : releaseReadinessScore >= 75
        ? "B"
        : releaseReadinessScore >= 60
          ? "C"
          : releaseReadinessScore >= 40
            ? "D"
            : "F";

  const needsHealing =
    dag.driftCount > 0 ||
    dag.selfCycleCount > 0 ||
    dag.duplicateRequiresCount > 0 ||
    cycleBackEdges.length > 0 ||
    diamondConflicts.length > 0 ||
    dag.missingCount > 0 ||
    unsortedRequiresPackIds.length > 0;

  return {
    dag,
    waves,
    waveCount: waves.length,
    maxParallelism,
    criticalPath,
    blockedPackIds,
    diamondConflicts,
    cycleBackEdges,
    unsortedRequiresPackIds,
    releaseReadinessScore,
    releaseReadinessGrade,
    needsHealing,
  };
}

/**
 * 1-click idempotent release-graph healer: strips self-cycles, breaks multi-pack dependency
 * cycles deterministically, deduplicates requires, optionally prunes unresolvable missing refs,
 * synchronizes all version pins (eliminating diamond conflicts), and sorts manifest.requires
 * canonically by pack id for clean PR diffs.
 */
export function healPackReleaseGraph(
  stagedFiles: ReadonlyArray<{
    id: string;
    repoPath: string;
    currentDoc: JsonValue;
  }>,
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">> = [],
  pruneMissing = true,
): PackReleaseHealResult {
  const before = planPackReleaseWaves(stagedFiles, catalogPacks);
  const backEdgeSet = new Set<string>(
    before.cycleBackEdges.map((e) => `${e.fromPackId}->${e.toPackId}`),
  );

  const versionMap = new Map<string, HeldPackVersion>();
  for (const cp of catalogPacks) {
    versionMap.set(cp.id, { version: cp.version, staged: false });
  }
  for (const f of stagedFiles) {
    const meta = extractManifestMeta(f);
    if (meta.version !== null) {
      versionMap.set(meta.packId, { version: meta.version, staged: true });
    }
  }

  let selfCyclesRemoved = 0;
  let cyclesBroken = 0;
  let duplicatesRemoved = 0;
  let missingPruned = 0;
  let pinsSynced = 0;
  let reorderedPacks = 0;

  const updates: Array<{ id: string; nextDoc: JsonValue }> = [];
  const nextDocById = new Map<string, JsonValue>();

  const orderedFiles = [...stagedFiles].sort((a, b) =>
    compareOrdinalDag(extractManifestMeta(a).packId, extractManifestMeta(b).packId),
  );

  for (const f of orderedFiles) {
    const next = cloneJson(f.currentDoc);
    const root = asObject(next);
    const manifest = asObject(root?.manifest);
    const packId = asString(manifest?.id, f.id);
    if (!manifest || !Array.isArray(manifest.requires)) continue;

    let touched = false;
    const keptObjs: Array<{ id: string; node: JsonObject }> = [];
    const passthrough: JsonValue[] = [];
    const seenIds = new Set<string>();

    for (const raw of manifest.requires) {
      const req = asObject(raw);
      const reqId = asString(req?.id);
      if (!req || !reqId) {
        passthrough.push(raw);
        continue;
      }
      if (reqId === packId) {
        touched = true;
        selfCyclesRemoved += 1;
        continue;
      }
      if (seenIds.has(reqId)) {
        touched = true;
        duplicatesRemoved += 1;
        continue;
      }
      if (backEdgeSet.has(`${packId}->${reqId}`)) {
        touched = true;
        cyclesBroken += 1;
        continue;
      }
      const held = versionMap.get(reqId);
      if (held === undefined) {
        if (pruneMissing) {
          touched = true;
          missingPruned += 1;
          continue;
        }
        seenIds.add(reqId);
        keptObjs.push({ id: reqId, node: req });
        continue;
      }
      seenIds.add(reqId);
      if (isStalePin(Math.round(asNumber(req.version, 0)), held)) {
        req.version = held.version;
        touched = true;
        pinsSynced += 1;
      }
      keptObjs.push({ id: reqId, node: req });
    }

    let outOfOrder = false;
    for (let i = 1; i < keptObjs.length; i++) {
      if (compareOrdinalDag(keptObjs[i - 1]!.id, keptObjs[i]!.id) > 0) {
        outOfOrder = true;
        break;
      }
    }
    if (outOfOrder) {
      keptObjs.sort((a, b) => compareOrdinalDag(a.id, b.id));
      touched = true;
      reorderedPacks += 1;
    }

    if (touched) {
      manifest.requires = [...keptObjs.map((k) => k.node), ...passthrough];
      updates.push({ id: f.id, nextDoc: next });
      nextDocById.set(f.id, next);
    }
  }

  const healed = updates.length > 0;
  const nextStaged = stagedFiles.map((f) => {
    const upd = nextDocById.get(f.id);
    return upd ? { ...f, currentDoc: upd } : f;
  });
  const after = healed ? planPackReleaseWaves(nextStaged, catalogPacks) : before;

  const summary = healed
    ? `Healed release graph across ${updates.length} pack(s) (cycles -${cyclesBroken + selfCyclesRemoved}, pins ${pinsSynced}, dups -${duplicatesRemoved}, missing -${missingPruned}, sorted ${reorderedPacks}; score ${before.releaseReadinessScore}% -> ${after.releaseReadinessScore}%).`
    : "Staged pack release graph is already clean and canonically ordered.";

  return {
    updates,
    healed,
    selfCyclesRemoved,
    cyclesBroken,
    duplicatesRemoved,
    missingPruned,
    pinsSynced,
    reorderedPacks,
    scoreBefore: before.releaseReadinessScore,
    scoreAfter: after.releaseReadinessScore,
    waveCountBefore: before.waveCount,
    waveCountAfter: after.waveCount,
    summary,
  };
}

/** Format a PR-ready Markdown release-wave checklist with critical path and conflict notes. */
export function formatReleaseWaveChecklist(plan: PackReleaseWavePlan): string {
  const lines: string[] = [
    `### Staged Release Wave Plan (Grade ${plan.releaseReadinessGrade} · ${plan.releaseReadinessScore}%)`,
    `- **Waves**: ${plan.waveCount} · **Max Parallelism**: ${plan.maxParallelism} · **Blocked**: ${plan.blockedPackIds.length} · **Diamond Conflicts**: ${plan.diamondConflicts.length}`,
  ];
  if (plan.criticalPath.length > 0) {
    lines.push(
      `- **Critical Path (${plan.criticalPath.length})**: ${plan.criticalPath.map((id) => `\`${id}\``).join(" -> ")}`,
    );
  }
  for (const w of plan.waves) {
    lines.push(
      `- [ ] **Wave ${w.waveIndex + 1}**: ${w.packIds.map((id) => `\`${id}\``).join(", ")}`,
    );
  }
  if (plan.diamondConflicts.length > 0) {
    lines.push("- **Diamond Version Conflicts**:");
    for (const c of plan.diamondConflicts) {
      lines.push(
        `  - \`${c.targetPackId}\`: requested v${c.requiredVersions.join("/v")} (actual ${c.actualVersion === null ? "missing" : `v${c.actualVersion}`}) by ${c.requesters.map((r) => `\`${r}\``).join(", ")}`,
      );
    }
  }
  if (plan.cycleBackEdges.length > 0) {
    lines.push("- **Cycle Back-Edges to Break**:");
    for (const e of plan.cycleBackEdges) {
      lines.push(`  - \`${e.fromPackId}\` -> \`${e.toPackId}\``);
    }
  }
  return `${lines.join("\n")}\n`;
}

export type BlastRadiusTier = "isolated" | "local" | "regional" | "systemic";

export interface PackBlastRadiusRow {
  packId: string;
  repoPath: string;
  version: number | null;
  latched: boolean;
  inCycle: boolean;
  directDependentCount: number;
  transitiveDependentCount: number;
  latchedDependentCount: number;
  cascadeDepth: number;
  driftedIncomingCount: number;
  riskScore: number;
  riskTier: BlastRadiusTier;
  downstreamPackIds: string[];
}

export interface WorkspaceBlastRadiusReport {
  stagedPackCount: number;
  systemicCount: number;
  regionalCount: number;
  localCount: number;
  isolatedCount: number;
  maxCascadeDepth: number;
  maxBlastRadiusCount: number;
  latchedImpactedCount: number;
  highestRiskPackId: string;
  overallRiskScore: number;
  overallRiskTier: BlastRadiusTier;
  rows: PackBlastRadiusRow[];
  summary: string;
  markdownMatrix: string;
}

function classifyBlastTier(
  score: number,
  inCycle: boolean,
  transitiveDependentCount: number,
): BlastRadiusTier {
  if (score >= 70 || inCycle) return "systemic";
  if (score >= 40) return "regional";
  if (score >= 15 || transitiveDependentCount > 0) return "local";
  return "isolated";
}

/**
 * Score transitive downstream blast radius, latched-pack cascade risk, longest
 * cascade propagation depth, and incoming version-drift exposure across all
 * staged Content Studio packs, producing a PR-ready Markdown Impact Matrix
 * (PR 247 / Engine #129).
 */
export function analyzeWorkspaceBlastRadius(
  stagedFiles: ReadonlyArray<{
    id: string;
    repoPath: string;
    currentDoc: JsonValue;
    latchedVersion?: number | null;
  }>,
  catalogPacks: ReadonlyArray<
    Pick<PackSummary, "id" | "repo_path" | "version"> & { latched_version?: number | null }
  > = [],
): WorkspaceBlastRadiusReport {
  const dag = buildPackDependencyDag(stagedFiles, catalogPacks);

  const latchedPackIds = new Set<string>();
  for (const cp of catalogPacks) {
    if (cp.latched_version !== null && cp.latched_version !== undefined) {
      latchedPackIds.add(cp.id);
    }
  }
  for (const f of stagedFiles) {
    const meta = extractManifestMeta(f);
    if (f.latchedVersion !== null && f.latchedVersion !== undefined) {
      latchedPackIds.add(meta.packId);
    }
  }

  // Build reverse adjacency (upstream -> downstream dependents) excluding self-edges
  const revAdj = new Map<string, string[]>();
  const driftedIncoming = new Map<string, number>();
  for (const e of dag.edges) {
    if (e.fromPackId !== e.toPackId) {
      const list = revAdj.get(e.toPackId) ?? [];
      if (!list.includes(e.fromPackId)) list.push(e.fromPackId);
      revAdj.set(e.toPackId, list);
    }
    if (e.status === "version_drift") {
      driftedIncoming.set(e.toPackId, (driftedIncoming.get(e.toPackId) ?? 0) + 1);
    }
  }
  for (const list of revAdj.values()) {
    list.sort(compareOrdinalDag);
  }

  const acyclic = dag.cyclePackIds.length === 0;
  const depthMemo = new Map<string, number>();
  const computeCascadeDepth = (id: string, visiting: Set<string>): number => {
    if (acyclic && depthMemo.has(id)) return depthMemo.get(id)!;
    const nexts = revAdj.get(id);
    if (!nexts || nexts.length === 0) {
      if (acyclic) depthMemo.set(id, 0);
      return 0;
    }
    visiting.add(id);
    let best = 0;
    for (const nxt of nexts) {
      if (visiting.has(nxt)) continue;
      const d = 1 + computeCascadeDepth(nxt, visiting);
      if (d > best) best = d;
    }
    visiting.delete(id);
    if (acyclic) depthMemo.set(id, best);
    return best;
  };

  const rows: PackBlastRadiusRow[] = [];
  const latchedImpacted = new Set<string>();

  for (const node of dag.nodes) {
    if (!node.staged) continue;
    const latched = latchedPackIds.has(node.id);
    if (latched) latchedImpacted.add(node.id);
    const downstream = [...node.transitiveBlastRadius].sort(compareOrdinalDag);
    let latchedDepCount = 0;
    for (const depId of downstream) {
      if (latchedPackIds.has(depId)) {
        latchedDepCount += 1;
        latchedImpacted.add(depId);
      }
    }
    const cascadeDepth = computeCascadeDepth(node.id, new Set<string>());
    const driftedIn = driftedIncoming.get(node.id) ?? 0;
    const rawRisk =
      downstream.length * 14 +
      latchedDepCount * 12 +
      cascadeDepth * 8 +
      driftedIn * 10 +
      (latched ? 12 : 0) +
      (node.inCycle ? 30 : 0);
    const riskScore = Math.max(0, Math.min(100, rawRisk));
    const riskTier = classifyBlastTier(riskScore, node.inCycle, downstream.length);

    rows.push({
      packId: node.id,
      repoPath: node.repoPath,
      version: node.version,
      latched,
      inCycle: node.inCycle,
      directDependentCount: node.directDependents.length,
      transitiveDependentCount: downstream.length,
      latchedDependentCount: latchedDepCount,
      cascadeDepth,
      driftedIncomingCount: driftedIn,
      riskScore,
      riskTier,
      downstreamPackIds: downstream,
    });
  }

  rows.sort(
    (a, b) =>
      b.riskScore - a.riskScore ||
      b.transitiveDependentCount - a.transitiveDependentCount ||
      b.cascadeDepth - a.cascadeDepth ||
      compareOrdinalDag(a.packId, b.packId),
  );

  let systemicCount = 0;
  let regionalCount = 0;
  let localCount = 0;
  let isolatedCount = 0;
  let maxCascadeDepth = 0;
  let maxBlastRadiusCount = 0;
  let maxRowRisk = 0;

  for (const r of rows) {
    if (r.riskTier === "systemic") systemicCount += 1;
    else if (r.riskTier === "regional") regionalCount += 1;
    else if (r.riskTier === "local") localCount += 1;
    else isolatedCount += 1;
    if (r.cascadeDepth > maxCascadeDepth) maxCascadeDepth = r.cascadeDepth;
    if (r.transitiveDependentCount > maxBlastRadiusCount) {
      maxBlastRadiusCount = r.transitiveDependentCount;
    }
    if (r.riskScore > maxRowRisk) maxRowRisk = r.riskScore;
  }

  const overallRiskScore =
    rows.length === 0
      ? 0
      : Math.max(
          0,
          Math.min(
            100,
            maxRowRisk +
              Math.max(0, systemicCount - 1) * 8 +
              Math.max(0, regionalCount - 1) * 4 +
              (dag.cyclePackIds.length > 0 ? 15 : 0),
          ),
        );
  const overallRiskTier: BlastRadiusTier =
    rows.length === 0
      ? "isolated"
      : overallRiskScore >= 70 || systemicCount > 0
        ? "systemic"
        : overallRiskScore >= 40 || regionalCount > 0
          ? "regional"
          : overallRiskScore >= 15 || localCount > 0
            ? "local"
            : "isolated";
  const highestRiskPackId = rows[0]?.packId ?? "";
  const summary =
    rows.length === 0
      ? "Blast Risk: isolated (0/100) · No staged packs."
      : `Blast Risk: ${overallRiskTier} (${overallRiskScore}/100) · ${rows.length} staged · Max Depth ${maxCascadeDepth} · Latched Impact ${latchedImpacted.size} · Top: ${highestRiskPackId}`;

  const mdLines: string[] = [
    `### Pack Blast-Radius Impact Matrix (${overallRiskTier.toUpperCase()} · ${overallRiskScore}/100)`,
    `- **Staged Packs**: ${rows.length} (${systemicCount} systemic · ${regionalCount} regional · ${localCount} local · ${isolatedCount} isolated)`,
    `- **Max Cascade Depth**: ${maxCascadeDepth} · **Max Downstream Radius**: ${maxBlastRadiusCount} · **Latched Packs Impacted**: ${latchedImpacted.size}`,
  ];
  if (rows.length > 0) {
    mdLines.push(
      "",
      "| Pack | Tier | Risk | Direct / Transitive | Depth | Latched Deps | Drift In |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const r of rows) {
      mdLines.push(
        `| \`${r.packId}\` | ${r.riskTier} | ${r.riskScore}/100 | ${r.directDependentCount} / ${r.transitiveDependentCount} | ${r.cascadeDepth} | ${r.latchedDependentCount} | ${r.driftedIncomingCount} |`,
      );
    }
  }

  return {
    stagedPackCount: rows.length,
    systemicCount,
    regionalCount,
    localCount,
    isolatedCount,
    maxCascadeDepth,
    maxBlastRadiusCount,
    latchedImpactedCount: latchedImpacted.size,
    highestRiskPackId,
    overallRiskScore,
    overallRiskTier,
    rows,
    summary,
    markdownMatrix: mdLines.join("\n"),
  };
}
