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
      } else if (actualVersion !== req.version) {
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
  const versionMap = new Map<string, number>();
  for (const cp of catalogPacks) {
    versionMap.set(cp.id, cp.version);
  }
  for (const f of stagedFiles) {
    const meta = extractManifestMeta(f);
    if (meta.version !== null) {
      versionMap.set(meta.packId, meta.version);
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
      const actual = versionMap.get(reqId);
      if (actual !== undefined && asNumber(req.version, 0) !== actual) {
        req.version = actual;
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
