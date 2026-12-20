// Pure DOM-free topological layout, validation, and SVG network graph builders
// for Quest Prerequisite & Choice DAGs and NPC Station Roster & Lore-Pool Networks.
import type { JsonValue } from "../proto";
import type { CatalogData } from "./store";
import {
  type LorePoolEditorModel,
  NPC_BOUNDS,
  type NpcEditorModel,
  utf8ByteLength as npcUtf8Bytes,
} from "./npc-editor";
import {
  extractQuestModels,
  QUEST_BOUNDS,
  type QuestEditorModel,
} from "./quest-editor";

export interface QuestDagNode {
  id: string;
  entryId: string;
  title: string;
  npc: string;
  checkpointCount: number;
  external: boolean;
  choiceGroup: string;
  choicePath: string;
  rank: number;
  row: number;
  x: number;
  y: number;
  width: number;
  height: number;
  warnings: string[];
}

export interface QuestDagEdgeLayout {
  id: string;
  fromId: string;
  toId: string;
  crossPack: boolean;
  isCycle: boolean;
  path: string;
}

export interface QuestDagLayout {
  nodes: QuestDagNode[];
  edges: QuestDagEdgeLayout[];
  cycles: string[];
  danglingPrereqs: string[];
  warnings: string[];
  width: number;
  height: number;
}

export interface CheckpointFlowNode {
  index: number;
  id: string;
  title: string;
  roomPack: string;
  roomEntry: string;
  objectiveKind: string;
  roomValid: boolean;
}

export interface NpcByteBudgetItem {
  label: string;
  bytes: number;
  maxBytes: number;
  pct: number;
  over: boolean;
}

export interface NpcNetworkNode {
  id: string;
  kind: "room" | "npc" | "lore";
  label: string;
  sublabel: string;
  role?: "station" | "crew" | "passenger";
  codeBound?: boolean;
  questCount?: number;
  roomMissing?: boolean;
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface NpcNetworkEdge {
  id: string;
  fromId: string;
  toId: string;
  kind: "room" | "lore";
  x1: number;
  y1: number;
  x2: number;
  y2: number;
}

export interface NpcNetworkGraph {
  nodes: NpcNetworkNode[];
  edges: NpcNetworkEdge[];
  warnings: string[];
  width: number;
  height: number;
}

function normalizePrereqTarget(
  packId: string,
  prereqRaw: string,
  localIds: Set<string>,
): { targetId: string; crossPack: boolean; dangling: boolean; unqualified: boolean } {
  const trimmed = prereqRaw.trim();
  if (!trimmed) return { targetId: "", crossPack: false, dangling: false, unqualified: false };
  if (trimmed.includes("/")) {
    const [p, entry] = trimmed.split("/", 2);
    if (p === packId && entry) {
      return {
        targetId: entry,
        crossPack: false,
        dangling: !localIds.has(entry),
        unqualified: false,
      };
    }
    return { targetId: trimmed, crossPack: true, dangling: false, unqualified: false };
  }
  // Runtime compares `row.key.source == *quest`, where `source` is always `<pack_id>/<entry_id>`
  // (crates/tacsim/src/quest/commands.rs:257-265). A bare entry id can never match.
  return {
    targetId: trimmed,
    crossPack: false,
    dangling: !localIds.has(trimmed),
    unqualified: true,
  };
}

/**
 * Compute layered topological DAG layout, cycle detection, dangling prerequisite
 * warnings, and SVG Bezier edge paths for a quest pack.
 */
export function buildQuestDagLayout(
  packId: string,
  quests: readonly QuestEditorModel[],
  catalog?: CatalogData | null,
): QuestDagLayout {
  const localIds = new Set(quests.map((q) => q.entryId));
  const byId = new Map<string, QuestEditorModel>();
  for (const q of quests) byId.set(q.entryId, q);

  const npcLookup = new Map<string, { interfaces: string[]; questCount: number }>();
  if (catalog) {
    for (const n of catalog.npcs) {
      npcLookup.set(n.entry_id, {
        interfaces: n.interfaces,
        questCount: n.quest_count,
      });
    }
  }

  const roomLookup = new Set<string>();
  if (catalog) {
    for (const st of catalog.stations) {
      for (const r of st.rooms) {
        roomLookup.add(`${st.pack_id}::${r.id}`);
      }
    }
  }

  const externalIds: string[] = [];
  const parentOf = new Map<string, string>();
  const danglingPrereqs: string[] = [];
  const unqualifiedPrereqs: string[] = [];
  const rawEdges: Array<{ fromId: string; toId: string; crossPack: boolean }> = [];

  for (const q of quests) {
    if (q.prerequisiteKind === "completed" && q.prerequisiteQuest.trim()) {
      const norm = normalizePrereqTarget(packId, q.prerequisiteQuest, localIds);
      if (norm.unqualified) {
        unqualifiedPrereqs.push(`${q.entryId} -> ${norm.targetId}`);
      }
      if (norm.crossPack) {
        if (!externalIds.includes(norm.targetId)) externalIds.push(norm.targetId);
        parentOf.set(q.entryId, norm.targetId);
        rawEdges.push({ fromId: norm.targetId, toId: q.entryId, crossPack: true });
      } else if (norm.dangling) {
        danglingPrereqs.push(`${q.entryId} -> ${norm.targetId}`);
      } else if (norm.targetId) {
        parentOf.set(q.entryId, norm.targetId);
        rawEdges.push({ fromId: norm.targetId, toId: q.entryId, crossPack: false });
      }
    }
  }

  // Detect cycles and assign topological rank (depth from root)
  const cycles: string[] = [];
  const cycleSet = new Set<string>();
  const rankMap = new Map<string, number>();

  for (const ext of externalIds) rankMap.set(ext, 0);

  const computeRank = (id: string, stack: string[]): number => {
    const cached = rankMap.get(id);
    if (cached !== undefined) return cached;
    const hitIdx = stack.indexOf(id);
    if (hitIdx >= 0) {
      for (let k = hitIdx; k < stack.length; k++) {
        const member = stack[k]!;
        cycleSet.add(member);
        if (!cycles.includes(member)) cycles.push(member);
      }
      return 1;
    }
    const parent = parentOf.get(id);
    if (!parent) {
      const r = externalIds.length > 0 ? 1 : 0;
      rankMap.set(id, r);
      return r;
    }
    stack.push(id);
    const parentRank = computeRank(parent, stack);
    stack.pop();
    const r = parentRank + 1;
    rankMap.set(id, r);
    return r;
  };

  for (const q of quests) {
    computeRank(q.entryId, []);
  }

  // Group nodes by rank column
  const columns = new Map<number, string[]>();
  const allNodeIds = [...externalIds, ...quests.map((q) => q.entryId)];
  for (const id of allNodeIds) {
    const r = rankMap.get(id) ?? 0;
    const list = columns.get(r) ?? [];
    list.push(id);
    columns.set(r, list);
  }

  const nodeW = 166;
  const nodeH = 54;
  const gapX = 54;
  const gapY = 18;
  const padX = 16;
  const padY = 16;

  const nodes: QuestDagNode[] = [];
  const nodeMap = new Map<string, QuestDagNode>();
  const warnings: string[] = [];

  for (const d of danglingPrereqs) {
    warnings.push(`Missing intra-pack prerequisite: ${d}`);
  }
  for (const u of unqualifiedPrereqs) {
    warnings.push(`Unqualified bare prerequisite (must use pack_id/entry_id): ${u}`);
  }
  for (const c of cycles) {
    warnings.push(`Prerequisite cycle detected at ${c}`);
  }

  const sortedRanks = Array.from(columns.keys()).sort((a, b) => a - b);
  let maxRows = 1;
  for (let colIdx = 0; colIdx < sortedRanks.length; colIdx++) {
    const rank = sortedRanks[colIdx]!;
    const ids = columns.get(rank) ?? [];
    if (ids.length > maxRows) maxRows = ids.length;
    for (let row = 0; row < ids.length; row++) {
      const id = ids[row]!;
      const q = byId.get(id);
      const x = padX + colIdx * (nodeW + gapX);
      const y = padY + row * (nodeH + gapY);

      if (!q) {
        const extNode: QuestDagNode = {
          id,
          entryId: id,
          title: id.split("/")[1] ?? id,
          npc: id.split("/")[0] ?? "external",
          checkpointCount: 0,
          external: true,
          choiceGroup: "",
          choicePath: "",
          rank,
          row,
          x,
          y,
          width: nodeW,
          height: nodeH,
          warnings: [],
        };
        nodes.push(extNode);
        nodeMap.set(id, extNode);
        continue;
      }

      const nodeWarnings: string[] = [];
      if (cycleSet.has(q.entryId)) {
        nodeWarnings.push("Cycle in prerequisite chain");
      }
      if (q.checkpoints.length === 0) {
        nodeWarnings.push("No checkpoints defined");
      }
      if (q.checkpoints.length > QUEST_BOUNDS.maxCheckpoints) {
        nodeWarnings.push(`Exceeds ${QUEST_BOUNDS.maxCheckpoints} checkpoints`);
      }
      if (catalog && catalog.npcs.length > 0) {
        const npcInfo = npcLookup.get(q.npc);
        if (!npcInfo) {
          nodeWarnings.push(`Giver ${q.npc} missing from catalog`);
        } else {
          if (!npcInfo.interfaces.includes("quest")) {
            nodeWarnings.push(`Giver ${q.npc} lacks quest interface`);
          }
          if (npcInfo.questCount > QUEST_BOUNDS.maxQuestsPerNpc) {
            nodeWarnings.push(`Giver ${q.npc} exceeds max ${QUEST_BOUNDS.maxQuestsPerNpc} quests`);
          }
        }
      }
      if (roomLookup.size > 0) {
        for (const cp of q.checkpoints) {
          if (cp.roomPack && cp.roomEntry && !roomLookup.has(`${cp.roomPack}::${cp.roomEntry}`)) {
            nodeWarnings.push(`Checkpoint ${cp.id} room ${cp.roomEntry} not found`);
          }
        }
      }
      for (const w of nodeWarnings) {
        warnings.push(`${q.entryId}: ${w}`);
      }

      const node: QuestDagNode = {
        id: q.entryId,
        entryId: q.entryId,
        title: q.title || q.entryId,
        npc: q.npc,
        checkpointCount: q.checkpoints.length,
        external: false,
        choiceGroup: q.choiceGroup,
        choicePath: q.choicePath,
        rank,
        row,
        x,
        y,
        width: nodeW,
        height: nodeH,
        warnings: nodeWarnings,
      };
      nodes.push(node);
      nodeMap.set(node.id, node);
    }
  }

  const edges: QuestDagEdgeLayout[] = [];
  for (let i = 0; i < rawEdges.length; i++) {
    const e = rawEdges[i]!;
    const from = nodeMap.get(e.fromId);
    const to = nodeMap.get(e.toId);
    if (!from || !to) continue;
    const x1 = from.x + from.width;
    const y1 = from.y + from.height / 2;
    const x2 = to.x;
    const y2 = to.y + to.height / 2;
    const cx = (x1 + x2) / 2;
    const path = `M ${x1} ${y1} C ${cx} ${y1}, ${cx} ${y2}, ${x2} ${y2}`;
    edges.push({
      id: `edge_${i}`,
      fromId: e.fromId,
      toId: e.toId,
      crossPack: e.crossPack,
      isCycle: cycleSet.has(e.fromId) && cycleSet.has(e.toId),
      path,
    });
  }

  const width = Math.max(420, padX * 2 + Math.max(1, sortedRanks.length) * nodeW + Math.max(0, sortedRanks.length - 1) * gapX);
  const height = Math.max(110, padY * 2 + maxRows * nodeH + Math.max(0, maxRows - 1) * gapY);

  return { nodes, edges, cycles, danglingPrereqs, warnings, width, height };
}

/** Build ordered checkpoint flow nodes with room validity checks for a single quest. */
export function buildCheckpointFlow(
  quest: QuestEditorModel | null,
  catalog?: CatalogData | null,
): CheckpointFlowNode[] {
  if (!quest) return [];
  const knownRooms = new Set<string>();
  if (catalog) {
    for (const st of catalog.stations) {
      for (const r of st.rooms) knownRooms.add(`${st.pack_id}::${r.id}`);
    }
  }
  return quest.checkpoints.map((cp, idx) => ({
    index: idx + 1,
    id: cp.id,
    title: cp.title || cp.id,
    roomPack: cp.roomPack,
    roomEntry: cp.roomEntry,
    objectiveKind: cp.objective.kind,
    roomValid:
      knownRooms.size === 0 ||
      !cp.roomEntry ||
      knownRooms.has(`${cp.roomPack}::${cp.roomEntry}`),
  }));
}

/** Compute live UTF-8 byte budget gauges for an NPC profile. */
export function computeNpcByteBudgets(npc: NpcEditorModel | null): NpcByteBudgetItem[] {
  if (!npc) return [];
  const mk = (label: string, text: string, maxBytes: number): NpcByteBudgetItem => {
    const bytes = npcUtf8Bytes(text);
    const pct = Math.min(100, Math.round((bytes / Math.max(1, maxBytes)) * 100));
    return { label, bytes, maxBytes, pct, over: bytes > maxBytes };
  };
  return [
    mk("Persona", npc.persona, NPC_BOUNDS.maxPersonaBytes),
    mk("Background", npc.background, NPC_BOUNDS.maxBackgroundBytes),
    mk("Speech Style", npc.speechStyle, NPC_BOUNDS.maxSpeechBytes),
  ];
}

/**
 * Build a 3-column Station Room -> NPC Roster -> Shared Lore Pool SVG network graph.
 */
export function buildNpcNetworkGraph(
  npcs: readonly NpcEditorModel[],
  lorePools: readonly LorePoolEditorModel[],
  catalog?: CatalogData | null,
): NpcNetworkGraph {
  const knownRooms = new Map<string, string>();
  if (catalog) {
    for (const st of catalog.stations) {
      for (const r of st.rooms) {
        knownRooms.set(`${st.pack_id}::${r.id}`, r.name);
      }
    }
  }
  const metaByNpc = new Map<string, { codeBound: boolean; questCount: number }>();
  if (catalog) {
    for (const n of catalog.npcs) {
      metaByNpc.set(n.entry_id, {
        codeBound: n.code_bound,
        questCount: n.quest_count,
      });
    }
  }

  const roomKeys: string[] = [];
  const loreTags: string[] = [];
  for (const pool of lorePools) {
    if (pool.tag && !loreTags.includes(pool.tag)) loreTags.push(pool.tag);
  }
  if (catalog) {
    for (const lp of catalog.lore_pools) {
      if (lp.tag && !loreTags.includes(lp.tag)) {
        // Include catalog lore pool if at least one NPC in this document shares the tag
        if (npcs.some((n) => n.tags.includes(lp.tag))) {
          loreTags.push(lp.tag);
        }
      }
    }
  }

  for (const n of npcs) {
    const rk = `${n.roomPack}::${n.room}`;
    if (!roomKeys.includes(rk)) roomKeys.push(rk);
  }

  const colW = 162;
  const nodeH = 38;
  const gapY = 10;
  const padX = 14;
  const padY = 14;
  const colXRoom = padX;
  const colXNpc = padX + colW + 58;
  const colXLore = padX + (colW + 58) * 2;

  const nodes: NpcNetworkNode[] = [];
  const nodeById = new Map<string, NpcNetworkNode>();
  const warnings: string[] = [];

  roomKeys.forEach((rk, idx) => {
    const [, roomId] = rk.split("::", 2);
    const roomName = knownRooms.get(rk);
    const missing = knownRooms.size > 0 && !roomName;
    if (missing) warnings.push(`Unresolved station room: ${rk}`);
    const node: NpcNetworkNode = {
      id: `room:${rk}`,
      kind: "room",
      label: roomName ?? (roomId || rk),
      sublabel: roomId ?? rk,
      roomMissing: missing,
      x: colXRoom,
      y: padY + idx * (nodeH + gapY),
      width: colW,
      height: nodeH,
    };
    nodes.push(node);
    nodeById.set(node.id, node);
  });

  npcs.forEach((n, idx) => {
    const meta = metaByNpc.get(n.entryId);
    const rk = `${n.roomPack}::${n.room}`;
    const missing = knownRooms.size > 0 && !knownRooms.has(rk);
    const node: NpcNetworkNode = {
      id: n.entryId,
      kind: "npc",
      label: n.name || n.entryId,
      sublabel: `${n.role} · ${n.tier}`,
      role: n.role,
      codeBound: meta?.codeBound ?? false,
      questCount: meta?.questCount ?? 0,
      roomMissing: missing,
      x: colXNpc,
      y: padY + idx * (nodeH + gapY),
      width: colW,
      height: nodeH,
    };
    nodes.push(node);
    nodeById.set(node.id, node);
  });

  loreTags.forEach((tag, idx) => {
    const count =
      lorePools.find((p) => p.tag === tag)?.entries.length ??
      catalog?.lore_pools.find((p) => p.tag === tag)?.entry_count ??
      0;
    const node: NpcNetworkNode = {
      id: `lore:${tag}`,
      kind: "lore",
      label: `#${tag}`,
      sublabel: `${count} facts`,
      x: colXLore,
      y: padY + idx * (nodeH + gapY),
      width: colW,
      height: nodeH,
    };
    nodes.push(node);
    nodeById.set(node.id, node);
  });

  const edges: NpcNetworkEdge[] = [];
  let edgeIdx = 0;
  for (const n of npcs) {
    const npcNode = nodeById.get(n.entryId);
    if (!npcNode) continue;
    const rNode = nodeById.get(`room:${n.roomPack}::${n.room}`);
    if (rNode) {
      edges.push({
        id: `e_${edgeIdx++}`,
        fromId: rNode.id,
        toId: npcNode.id,
        kind: "room",
        x1: rNode.x + rNode.width,
        y1: rNode.y + rNode.height / 2,
        x2: npcNode.x,
        y2: npcNode.y + npcNode.height / 2,
      });
    }
    for (const tag of n.tags) {
      const lNode = nodeById.get(`lore:${tag}`);
      if (!lNode) continue;
      edges.push({
        id: `e_${edgeIdx++}`,
        fromId: npcNode.id,
        toId: lNode.id,
        kind: "lore",
        x1: npcNode.x + npcNode.width,
        y1: npcNode.y + npcNode.height / 2,
        x2: lNode.x,
        y2: lNode.y + lNode.height / 2,
      });
    }
  }

  const maxColCount = Math.max(1, roomKeys.length, npcs.length, loreTags.length);
  const width = colXLore + colW + padX;
  const height = Math.max(110, padY * 2 + maxColCount * nodeH + Math.max(0, maxColCount - 1) * gapY);

  return { nodes, edges, warnings, width, height };
}

export type QuestWorkloadFindingCode =
  | "GIVER_ENGINE_CAP_EXCEEDED"
  | "MISSING_GIVER_ID"
  | "GIVER_WORKLOAD_OVERLOADED"
  | "SINGLE_GIVER_MONOPOLY"
  | "DUPLICATE_QUEST_TITLE"
  | "HEAVY_CHECKPOINT_QUEST";

export interface QuestGiverWorkloadRow {
  npcId: string;
  questCount: number;
  checkpointCount: number;
  questIds: string[];
  inCatalog: boolean;
  hasQuestInterface: boolean;
  overloaded: boolean;
}

export interface QuestWorkloadFinding {
  code: QuestWorkloadFindingCode;
  severity: "error" | "warn";
  targetId: string;
  message: string;
}

export interface QuestGiverWorkloadReport {
  questCount: number;
  distinctGiverCount: number;
  maxGiverLoad: number;
  avgQuestsPerGiver: number;
  overloadedGiverCount: number;
  heavyQuestCount: number;
  duplicateTitleCount: number;
  errorCount: number;
  warnCount: number;
  workloadBalanceScore: number;
  grade: "A" | "B" | "C" | "D" | "F";
  balanced: boolean;
  rebalanceableCount: number;
  giverRows: QuestGiverWorkloadRow[];
  findings: QuestWorkloadFinding[];
  summary: string;
}

export interface QuestGiverRebalanceMove {
  questEntryId: string;
  fromNpcId: string;
  toNpcId: string;
  toNpcPack: string;
}

export interface QuestGiverRebalanceResult {
  doc: JsonValue;
  changed: boolean;
  reassignedCount: number;
  moves: QuestGiverRebalanceMove[];
  beforeReport: QuestGiverWorkloadReport;
  afterReport: QuestGiverWorkloadReport;
}

function cmpOrdinalQng(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function round1AwayQng(v: number): number {
  return v >= 0 ? Math.floor(v * 10 + 0.5) / 10 : -Math.floor(-v * 10 + 0.5) / 10;
}

function gradeFromQngScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function selectEligibleCatalogGivers(
  catalog?: CatalogData | null,
): Array<{ entryId: string; npcPack: string }> {
  if (!catalog || catalog.npcs.length === 0) return [];
  const questCapable = catalog.npcs.filter((n) => n.interfaces.includes("quest"));
  const pool = questCapable.length > 0 ? questCapable : catalog.npcs;
  return [...pool]
    .sort((a, b) => cmpOrdinalQng(a.entry_id, b.entry_id))
    .map((n) => ({
      entryId: n.entry_id,
      npcPack: n.room_pack || n.pack_id,
    }));
}

/**
 * Audit a quest pack's giver workload distribution, duplicate titles, heavy
 * checkpoint pacing (> 4 steps), and single-giver monopolies.
 */
export function auditQuestGiverWorkload(
  quests: readonly QuestEditorModel[],
  catalog?: CatalogData | null,
  maxQuestsPerGiver = 3,
): QuestGiverWorkloadReport {
  const cap = Number.isFinite(maxQuestsPerGiver)
    ? Math.max(1, Math.min(QUEST_BOUNDS.maxQuestsPerNpc, Math.trunc(maxQuestsPerGiver)))
    : 3;
  const sortedQuests = [...quests].sort((a, b) => cmpOrdinalQng(a.entryId, b.entryId));
  const npcById = new Map((catalog?.npcs ?? []).map((n) => [n.entry_id, n]));
  const eligibleCatalog = selectEligibleCatalogGivers(catalog);

  const byGiver = new Map<string, { questIds: string[]; checkpoints: number }>();
  const findings: QuestWorkloadFinding[] = [];
  const titleMap = new Map<string, string[]>();
  let heavyQuestCount = 0;
  let missingGiverQuests = 0;

  for (const q of sortedQuests) {
    const npc = q.npc.trim();
    if (!npc) {
      missingGiverQuests += 1;
      findings.push({
        code: "MISSING_GIVER_ID",
        severity: "error",
        targetId: q.entryId,
        message: `Quest '${q.entryId}' has no assigned giver NPC.`,
      });
    } else {
      const rec = byGiver.get(npc) ?? { questIds: [], checkpoints: 0 };
      rec.questIds.push(q.entryId);
      rec.checkpoints += q.checkpoints.length;
      byGiver.set(npc, rec);
    }

    const normTitle = q.title.trim().toLowerCase();
    if (normTitle) {
      const list = titleMap.get(normTitle) ?? [];
      list.push(q.entryId);
      titleMap.set(normTitle, list);
    }

    if (q.checkpoints.length > 4) {
      heavyQuestCount += 1;
      findings.push({
        code: "HEAVY_CHECKPOINT_QUEST",
        severity: "warn",
        targetId: q.entryId,
        message: `Quest '${q.entryId}' carries ${q.checkpoints.length} checkpoints (recommended <= 4 for crisp session pacing).`,
      });
    }
  }

  const giverRows: QuestGiverWorkloadRow[] = [];
  let maxGiverLoad = 0;
  let overloadedGiverCount = 0;
  let excessQuestCount = 0;

  for (const npcId of [...byGiver.keys()].sort(cmpOrdinalQng)) {
    const rec = byGiver.get(npcId)!;
    const count = rec.questIds.length;
    if (count > maxGiverLoad) maxGiverLoad = count;
    const cat = npcById.get(npcId);
    const overloaded = count > cap;
    if (overloaded) {
      overloadedGiverCount += 1;
      excessQuestCount += count - cap;
    }
    giverRows.push({
      npcId,
      questCount: count,
      checkpointCount: rec.checkpoints,
      questIds: [...rec.questIds].sort(cmpOrdinalQng),
      inCatalog: Boolean(cat),
      hasQuestInterface: cat ? cat.interfaces.includes("quest") : false,
      overloaded,
    });
    if (count > QUEST_BOUNDS.maxQuestsPerNpc) {
      findings.push({
        code: "GIVER_ENGINE_CAP_EXCEEDED",
        severity: "error",
        targetId: npcId,
        message: `Giver '${npcId}' carries ${count} quests (exceeds engine cap ${QUEST_BOUNDS.maxQuestsPerNpc}).`,
      });
    } else if (overloaded) {
      findings.push({
        code: "GIVER_WORKLOAD_OVERLOADED",
        severity: "warn",
        targetId: npcId,
        message: `Giver '${npcId}' carries ${count} quests (target <= ${cap} per giver).`,
      });
    }
  }

  let duplicateTitleCount = 0;
  for (const [, qIds] of [...titleMap.entries()].sort(([a], [b]) => cmpOrdinalQng(a, b))) {
    if (qIds.length > 1) {
      duplicateTitleCount += 1;
      findings.push({
        code: "DUPLICATE_QUEST_TITLE",
        severity: "warn",
        targetId: qIds[0]!,
        message: `Quests ${qIds.join(", ")} share an identical display title.`,
      });
    }
  }

  if (sortedQuests.length >= 4 && giverRows.length === 1 && eligibleCatalog.length >= 2) {
    findings.push({
      code: "SINGLE_GIVER_MONOPOLY",
      severity: "warn",
      targetId: giverRows[0]!.npcId,
      message: `All ${sortedQuests.length} quests concentrate on '${giverRows[0]!.npcId}' despite ${eligibleCatalog.length} quest-capable cast members.`,
    });
  }

  // Sort findings deterministically: error before warn, then code, then targetId
  findings.sort(
    (a, b) =>
      (a.severity === b.severity ? 0 : a.severity === "error" ? -1 : 1) ||
      cmpOrdinalQng(a.code, b.code) ||
      cmpOrdinalQng(a.targetId, b.targetId),
  );

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;
  const workloadBalanceScore = Math.max(0, Math.min(100, 100 - errorCount * 20 - warnCount * 8));
  const grade = gradeFromQngScore(workloadBalanceScore);
  const balanced = errorCount === 0 && overloadedGiverCount === 0;
  const avgQuestsPerGiver =
    giverRows.length > 0 ? round1AwayQng(sortedQuests.length / giverRows.length) : 0;

  // Compute how many quests can actually be reassigned given available catalog capacity
  let spareSlots = 0;
  if (eligibleCatalog.length > 0) {
    for (const cand of eligibleCatalog) {
      const curLoad = byGiver.get(cand.entryId)?.questIds.length ?? 0;
      if (curLoad < cap) spareSlots += cap - curLoad;
    }
  }
  const rebalanceableCount = Math.min(missingGiverQuests + excessQuestCount, spareSlots);
  const summary = `Giver Workload ${grade} (${workloadBalanceScore}%) · ${sortedQuests.length} quests / ${giverRows.length} givers · max ${maxGiverLoad} (cap ${cap}) · ${errorCount}e/${warnCount}w`;

  return {
    questCount: sortedQuests.length,
    distinctGiverCount: giverRows.length,
    maxGiverLoad,
    avgQuestsPerGiver,
    overloadedGiverCount,
    heavyQuestCount,
    duplicateTitleCount,
    errorCount,
    warnCount,
    workloadBalanceScore,
    grade,
    balanced,
    rebalanceableCount,
    giverRows,
    findings,
    summary,
  };
}

/**
 * Strictly idempotent 1-click Quest Giver Workload Rebalancer: redistributes quests
 * with missing givers or excess load (> `maxQuestsPerGiver`) onto the least-loaded
 * quest-capable catalog NPCs with available capacity.
 */
export function rebalanceQuestGiverWorkload(
  doc: JsonValue,
  catalog?: CatalogData | null,
  maxQuestsPerGiver = 3,
): QuestGiverRebalanceResult {
  const cap = Number.isFinite(maxQuestsPerGiver)
    ? Math.max(1, Math.min(QUEST_BOUNDS.maxQuestsPerNpc, Math.trunc(maxQuestsPerGiver)))
    : 3;
  const beforeQuests = extractQuestModels(doc);
  const beforeReport = auditQuestGiverWorkload(beforeQuests, catalog, cap);

  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      reassignedCount: 0,
      moves: [],
      beforeReport,
      afterReport: beforeReport,
    };
  }
  const eligible = selectEligibleCatalogGivers(catalog);
  if (eligible.length === 0 || beforeReport.rebalanceableCount === 0) {
    return {
      doc,
      changed: false,
      reassignedCount: 0,
      moves: [],
      beforeReport,
      afterReport: beforeReport,
    };
  }

  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries =
    clone.entries && typeof clone.entries === "object" && !Array.isArray(clone.entries)
      ? (clone.entries as Record<string, unknown>)
      : null;
  if (!entries) {
    return {
      doc,
      changed: false,
      reassignedCount: 0,
      moves: [],
      beforeReport,
      afterReport: beforeReport,
    };
  }

  const loadByNpc = new Map<string, number>();
  for (const row of beforeReport.giverRows) {
    loadByNpc.set(row.npcId, row.questCount);
  }
  for (const c of eligible) {
    if (!loadByNpc.has(c.entryId)) loadByNpc.set(c.entryId, 0);
  }

  const toMove: Array<{ questId: string; fromNpc: string }> = [];
  const sortedQuests = [...beforeQuests].sort((a, b) => cmpOrdinalQng(a.entryId, b.entryId));
  for (const q of sortedQuests) {
    if (!q.npc.trim()) {
      toMove.push({ questId: q.entryId, fromNpc: "" });
    }
  }
  for (const row of beforeReport.giverRows) {
    if (row.questCount > cap) {
      for (let i = cap; i < row.questIds.length; i++) {
        toMove.push({ questId: row.questIds[i]!, fromNpc: row.npcId });
      }
    }
  }

  const moves: QuestGiverRebalanceMove[] = [];
  for (const item of toMove) {
    let best: { entryId: string; npcPack: string } | null = null;
    let bestLoad = Number.MAX_SAFE_INTEGER;
    for (const cand of eligible) {
      const ld = loadByNpc.get(cand.entryId) ?? 0;
      if (ld >= cap) continue;
      if (ld < bestLoad || (ld === bestLoad && best && cmpOrdinalQng(cand.entryId, best.entryId) < 0)) {
        best = cand;
        bestLoad = ld;
      }
    }
    if (!best) break;
    const rawEntry = entries[item.questId];
    if (!rawEntry || typeof rawEntry !== "object" || Array.isArray(rawEntry)) continue;
    const def = (rawEntry as Record<string, unknown>).def;
    if (!def || typeof def !== "object" || Array.isArray(def)) continue;
    const defRec = def as Record<string, unknown>;
    defRec.npc = best.entryId;
    if (best.npcPack) defRec.npc_pack = best.npcPack;

    if (item.fromNpc) {
      loadByNpc.set(item.fromNpc, Math.max(0, (loadByNpc.get(item.fromNpc) ?? 1) - 1));
    }
    loadByNpc.set(best.entryId, bestLoad + 1);
    moves.push({
      questEntryId: item.questId,
      fromNpcId: item.fromNpc,
      toNpcId: best.entryId,
      toNpcPack: best.npcPack,
    });
  }

  const nextDoc = moves.length > 0 ? (clone as JsonValue) : doc;
  const afterReport = auditQuestGiverWorkload(extractQuestModels(nextDoc), catalog, cap);
  return {
    doc: nextDoc,
    changed: moves.length > 0,
    reassignedCount: moves.length,
    moves,
    beforeReport,
    afterReport,
  };
}
