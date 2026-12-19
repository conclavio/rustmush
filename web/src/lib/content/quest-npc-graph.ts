// Pure DOM-free topological layout, validation, and SVG network graph builders
// for Quest Prerequisite & Choice DAGs and NPC Station Roster & Lore-Pool Networks.
import type { CatalogData } from "./store";
import {
  type LorePoolEditorModel,
  NPC_BOUNDS,
  type NpcEditorModel,
  utf8ByteLength as npcUtf8Bytes,
} from "./npc-editor";
import {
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
