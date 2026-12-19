// Pure data model, validation bounds, DAG builder, and JSON patchers for
// Cut CS.2 — Quest Studio (doc 34 §4, D-34-8, D-34-9).
import type { JsonValue } from "../proto";
import { requiredNeighborhoodVersion, utf8ByteLength } from "./npc-editor";

export { utf8ByteLength };

export const QUEST_BOUNDS = {
  maxQuestsPerNpc: 8,
  maxCheckpoints: 8,
  maxTitleBytes: 128,
  maxDestinationBytes: 64,
  maxIntroductionBytes: 2048,
  maxCompletionBytes: 512,
  maxCheckpointIdBytes: 64,
  maxCheckpointTitleBytes: 128,
  maxDetailBytes: 128,
  maxInstructionsBytes: 1024,
  maxRewardSummaryBytes: 512,
} as const;

export const OBJECTIVE_KINDS = [
  "observation",
  "coop_enrolment",
  "survey_commission",
  "trade",
  "market_purchase",
  "market_sale",
  "ship_refit",
  "surface_mine",
  "passenger",
  "contact",
  "paid_passage",
  "survey",
] as const;

export type ObjectiveKind = (typeof OBJECTIVE_KINDS)[number];

export interface QuestObjectiveModel {
  kind: ObjectiveKind;
  origin: string;
  destination: string;
  market?: string;
  unit?: string;
  commodity: string;
  quantity: number;
  npcPack: string;
  npc: string;
  mode: "scan" | "sound";
}

export interface QuestCheckpointModel {
  id: string;
  title: string;
  roomPack: string;
  roomEntry: string;
  detail: string;
  instructions: string;
  objective: QuestObjectiveModel;
}

export interface QuestEditorModel {
  entryId: string;
  npc: string;
  npcPack: string;
  turnInNpc?: string;
  turnInNpcPack?: string;
  turnInDestination?: string;
  prerequisiteKind: "open" | "completed" | "paid_passage";
  prerequisiteQuest: string;
  choiceGroup: string;
  choicePath: string;
  category?: string;
  rewardSummary?: string;
  allowRestart?: boolean;
  title: string;
  destination: string;
  introduction: string;
  completion: string;
  checkpoints: QuestCheckpointModel[];
}

export interface QuestDagEdge {
  from: string;
  to: string;
  crossPack: boolean;
  choiceGroup: string | null;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function parseObjective(raw: unknown): QuestObjectiveModel {
  const obj = asRecord(raw);
  const kindRaw = typeof obj.kind === "string" ? obj.kind : "observation";
  const kind: ObjectiveKind = (OBJECTIVE_KINDS as readonly string[]).includes(
    kindRaw,
  )
    ? (kindRaw as ObjectiveKind)
    : "observation";
  return {
    kind,
    origin: typeof obj.origin === "string" ? obj.origin : "stickney",
    destination: typeof obj.destination === "string" ? obj.destination : "ceres",
    market: typeof obj.market === "string" ? obj.market : "ceres",
    unit: typeof obj.unit === "string" ? obj.unit : "tacsim.unit.dray_p",
    commodity:
      typeof obj.commodity === "string" ? obj.commodity : "industrial_parts",
    quantity:
      typeof obj.quantity === "number" && Number.isFinite(obj.quantity)
        ? Math.max(1, Math.round(obj.quantity))
        : 1,
    npcPack:
      typeof obj.npc_pack === "string"
        ? obj.npc_pack
        : "neighborhood.ceres_freeport",
    npc: typeof obj.npc === "string" ? obj.npc : "npc.akintola",
    mode: obj.mode === "sound" ? "sound" : "scan",
  };
}

function serializeObjective(
  obj: QuestObjectiveModel,
): Record<string, unknown> | undefined {
  const safeQty = Math.max(1, Math.round(Number.isFinite(obj.quantity) ? obj.quantity : 1));
  switch (obj.kind) {
    case "observation":
      return undefined; // default when `detail` is set
    case "coop_enrolment":
      return { kind: "coop_enrolment" };
    case "survey_commission":
      return { kind: "survey_commission" };
    case "trade":
      return {
        commodity: obj.commodity,
        destination: obj.destination,
        kind: "trade",
        origin: obj.origin,
        quantity: safeQty,
      };
    case "market_purchase":
      return {
        commodity: obj.commodity,
        kind: "market_purchase",
        market: obj.market || "ceres",
        quantity: safeQty,
      };
    case "market_sale":
      return {
        commodity: obj.commodity,
        kind: "market_sale",
        market: obj.market || "ceres",
        quantity: safeQty,
      };
    case "ship_refit":
      return {
        kind: "ship_refit",
        unit: obj.unit || "tacsim.unit.dray_p",
      };
    case "surface_mine":
      return {
        commodity: obj.commodity,
        kind: "surface_mine",
        quantity: safeQty,
      };
    case "passenger":
      return {
        kind: "passenger",
        npc: obj.npc,
        npc_pack: obj.npcPack,
      };
    case "contact":
      return {
        kind: "contact",
        npc: obj.npc,
        npc_pack: obj.npcPack,
      };
    case "paid_passage":
      return {
        destination: obj.destination,
        kind: "paid_passage",
        npc: obj.npc,
        npc_pack: obj.npcPack,
        origin: obj.origin,
      };
    case "survey":
      return {
        kind: "survey",
        mode: obj.mode,
      };
  }
}

/** Extract all `quest.*` entries from a pack JSON document. */
export function extractQuestModels(doc: JsonValue | null): QuestEditorModel[] {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const out: QuestEditorModel[] = [];

  for (const [entryId, rawEntry] of Object.entries(entries)) {
    const entry = asRecord(rawEntry);
    if (entry.kind !== "quest") continue;
    const def = asRecord(entry.def);

    let prerequisiteKind: "open" | "completed" | "paid_passage" = "open";
    let prerequisiteQuest = "";
    if (def.prerequisite === "paid_passage") {
      prerequisiteKind = "paid_passage";
    } else if (typeof def.prerequisite === "object" && def.prerequisite !== null) {
      const preObj = asRecord(def.prerequisite);
      const completed = asRecord(preObj.completed);
      if (typeof completed.quest === "string") {
        prerequisiteKind = "completed";
        prerequisiteQuest = completed.quest;
      }
    }

    const choiceObj = asRecord(def.choice);
    const rawCheckpoints = Array.isArray(def.checkpoints) ? def.checkpoints : [];
    const checkpoints: QuestCheckpointModel[] = rawCheckpoints.map((cp, idx) => {
      const c = asRecord(cp);
      return {
        id: typeof c.id === "string" ? c.id : `step_${idx + 1}`,
        title: typeof c.title === "string" ? c.title : "",
        roomPack:
          typeof c.room_pack === "string"
            ? c.room_pack
            : "neighborhood.ceres_freeport",
        roomEntry:
          typeof c.room_entry === "string" ? c.room_entry : "room.c05_registry",
        detail: typeof c.detail === "string" ? c.detail : "",
        instructions:
          typeof c.instructions === "string" ? c.instructions : "",
        objective: parseObjective(c.objective),
      };
    });

    out.push({
      entryId,
      npc: typeof def.npc === "string" ? def.npc : "npc.oduya",
      npcPack:
        typeof def.npc_pack === "string"
          ? def.npc_pack
          : "neighborhood.ceres_freeport",
      turnInNpc: typeof def.turn_in_npc === "string" ? def.turn_in_npc : "",
      turnInNpcPack:
        typeof def.turn_in_npc_pack === "string" ? def.turn_in_npc_pack : "",
      turnInDestination:
        typeof def.turn_in_destination === "string"
          ? def.turn_in_destination
          : "",
      prerequisiteKind,
      prerequisiteQuest,
      choiceGroup: typeof choiceObj.group === "string" ? choiceObj.group : "",
      choicePath: typeof choiceObj.path === "string" ? choiceObj.path : "",
      category: typeof def.category === "string" ? def.category : "",
      rewardSummary:
        typeof def.reward_summary === "string" ? def.reward_summary : "",
      allowRestart: Boolean(def.allow_restart),
      title: typeof def.title === "string" ? def.title : entryId,
      destination:
        typeof def.destination === "string" ? def.destination : "ceres",
      introduction:
        typeof def.introduction === "string" ? def.introduction : "",
      completion: typeof def.completion === "string" ? def.completion : "",
      checkpoints,
    });
  }
  return out;
}

/** Build the intra-pack and cross-pack prerequisite/choice DAG edges for visualization. */
export function buildQuestDagEdges(
  packId: string,
  quests: QuestEditorModel[],
): QuestDagEdge[] {
  const edges: QuestDagEdge[] = [];
  for (const q of quests) {
    if (q.prerequisiteKind === "completed" && q.prerequisiteQuest.trim()) {
      const ref = q.prerequisiteQuest.trim();
      const crossPack = ref.includes("/") && !ref.startsWith(`${packId}/`);
      edges.push({
        from: ref,
        to: `${packId}/${q.entryId}`,
        crossPack,
        choiceGroup: q.choiceGroup.trim() || null,
      });
    }
  }
  return edges;
}

function inferPackVersion(packId: string): number {
  if (packId.startsWith("neighborhood.")) {
    return requiredNeighborhoodVersion(packId);
  }
  if (packId === "tacsim.passengers.stickney") {
    return 2;
  }
  return 1;
}

/** Write an updated `QuestEditorModel` back into the pack JSON document and reconcile `manifest.requires`. */
export function applyQuestModelToDoc(
  doc: JsonValue,
  model: QuestEditorModel,
): JsonValue {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  clone.entries = entries;
  const manifest = asRecord(clone.manifest);
  clone.manifest = manifest;
  const selfPackId = typeof manifest.id === "string" ? manifest.id : "";

  const questDef: Record<string, unknown> = {
    checkpoints: model.checkpoints.map((cp) => {
      const outCp: Record<string, unknown> = {
        id: cp.id,
        instructions: cp.instructions,
        room_entry: cp.roomEntry,
        room_pack: cp.roomPack,
        title: cp.title,
      };
      if (cp.objective.kind === "observation") {
        outCp.detail = cp.detail;
      } else {
        const obj = serializeObjective(cp.objective);
        if (obj) outCp.objective = obj;
      }
      return outCp;
    }),
    completion: model.completion,
    destination: model.destination,
    introduction: model.introduction,
    npc: model.npc,
    prerequisite:
      model.prerequisiteKind === "completed" && model.prerequisiteQuest.trim()
        ? { completed: { quest: model.prerequisiteQuest.trim() } }
        : model.prerequisiteKind === "paid_passage"
          ? "paid_passage"
          : "open",
    title: model.title,
  };
  if (model.npcPack.trim() && model.npcPack.trim() !== selfPackId) {
    questDef.npc_pack = model.npcPack.trim();
  }
  if (model.turnInNpc?.trim()) {
    questDef.turn_in_npc = model.turnInNpc.trim();
  }
  if (model.turnInNpcPack?.trim() && model.turnInNpcPack.trim() !== selfPackId) {
    questDef.turn_in_npc_pack = model.turnInNpcPack.trim();
  }
  if (model.turnInDestination?.trim()) {
    questDef.turn_in_destination = model.turnInDestination.trim();
  }
  if (model.category?.trim()) {
    questDef.category = model.category.trim();
  }
  if (model.rewardSummary?.trim()) {
    questDef.reward_summary = model.rewardSummary.trim();
  }
  if (model.allowRestart) {
    questDef.allow_restart = true;
  }
  if (model.choiceGroup.trim() && model.choicePath.trim()) {
    questDef.choice = {
      group: model.choiceGroup.trim(),
      path: model.choicePath.trim(),
    };
  }

  entries[model.entryId] = {
    def: questDef,
    kind: "quest",
  };

  // Reconcile `manifest.requires` across all quest entries in the pack
  const reqMap = new Map<string, number>();
  for (const raw of Object.values(entries)) {
    const e = asRecord(raw);
    const d = asRecord(e.def);
    if (e.kind === "npc" && typeof d.room_pack === "string" && d.room_pack !== selfPackId) {
      reqMap.set(d.room_pack, inferPackVersion(d.room_pack));
    }
    if (e.kind !== "quest") continue;
    if (typeof d.npc_pack === "string" && d.npc_pack && d.npc_pack !== selfPackId) {
      reqMap.set(d.npc_pack, inferPackVersion(d.npc_pack));
    }
    if (
      typeof d.turn_in_npc_pack === "string" &&
      d.turn_in_npc_pack &&
      d.turn_in_npc_pack !== selfPackId
    ) {
      reqMap.set(d.turn_in_npc_pack, inferPackVersion(d.turn_in_npc_pack));
    }
    const pre = asRecord(d.prerequisite);
    const completed = asRecord(pre.completed);
    if (typeof completed.quest === "string" && completed.quest.includes("/")) {
      const [depPack] = completed.quest.split("/");
      if (depPack && depPack !== selfPackId) {
        reqMap.set(depPack, inferPackVersion(depPack));
      }
    }
    const cps = Array.isArray(d.checkpoints) ? d.checkpoints : [];
    for (const cp of cps) {
      const c = asRecord(cp);
      if (typeof c.room_pack === "string" && c.room_pack && c.room_pack !== selfPackId) {
        reqMap.set(c.room_pack, inferPackVersion(c.room_pack));
      }
      const obj = asRecord(c.objective);
      if (
        typeof obj.npc_pack === "string" &&
        obj.npc_pack &&
        obj.npc_pack !== selfPackId
      ) {
        reqMap.set(obj.npc_pack, inferPackVersion(obj.npc_pack));
      }
    }
  }
  manifest.requires = Array.from(reqMap.entries())
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([id, version]) => ({ id, version }));

  return clone as JsonValue;
}

/** Merge a Quest LLM Assist patch into a `QuestEditorModel`. */
export function applyAssistPatchToQuest(
  model: QuestEditorModel,
  scope: string,
  patch: JsonValue,
): QuestEditorModel {
  const p = asRecord(patch);
  const next: QuestEditorModel = { ...model };
  if (scope === "introduction" && typeof p.introduction === "string") {
    next.introduction = p.introduction;
    return next;
  }
  if (scope === "completion" && typeof p.completion === "string") {
    next.completion = p.completion;
    return next;
  }
  if (
    scope === "checkpoint_instructions" &&
    typeof p.instructions === "string" &&
    next.checkpoints[0]
  ) {
    next.checkpoints = [
      { ...next.checkpoints[0], instructions: p.instructions },
      ...next.checkpoints.slice(1),
    ];
    return next;
  }
  if (typeof p.title === "string") next.title = p.title;
  if (typeof p.destination === "string") next.destination = p.destination;
  if (typeof p.introduction === "string") next.introduction = p.introduction;
  if (typeof p.completion === "string") next.completion = p.completion;
  return next;
}

/** Allocate a collision-free checkpoint ID (`step_N`) inside a quest's checkpoint list. */
export function nextUniqueCheckpointId(
  checkpoints: ReadonlyArray<Pick<QuestCheckpointModel, "id">>,
  base = "step",
): string {
  const existing = new Set(checkpoints.map((c) => c.id));
  let idx = checkpoints.length + 1;
  while (existing.has(`${base}_${idx}`)) {
    idx++;
  }
  return `${base}_${idx}`;
}

/** Reorder a checkpoint up (`delta = -1`) or down (`delta = +1`) safely without mutating the source model. */
export function moveQuestCheckpoint(
  quest: QuestEditorModel,
  index: number,
  delta: number,
): QuestEditorModel {
  const target = index + delta;
  if (
    index < 0 ||
    index >= quest.checkpoints.length ||
    target < 0 ||
    target >= quest.checkpoints.length ||
    index === target
  ) {
    return quest;
  }
  const next = [...quest.checkpoints];
  const [moved] = next.splice(index, 1);
  next.splice(target, 0, moved!);
  return { ...quest, checkpoints: next };
}

/** Clone an existing quest under a collision-free `quest.<slug>_copy` entry ID. */
export function duplicateQuestInDoc(
  doc: JsonValue,
  quest: QuestEditorModel,
): { doc: JsonValue; entryId: string } {
  const entries = asRecord(asRecord(doc).entries);
  const rawSlug = quest.entryId.replace(/^quest\./, "");
  const baseSlug = `${rawSlug}_copy`;
  let slug = baseSlug;
  let n = 2;
  while (`quest.${slug}` in entries) {
    slug = `${baseSlug}_${n++}`;
  }
  const entryId = `quest.${slug}`;
  const clone: QuestEditorModel = {
    ...quest,
    entryId,
    title: `${quest.title} (Copy)`,
    checkpoints: quest.checkpoints.map((cp) => ({
      ...cp,
      objective: { ...cp.objective },
    })),
  };
  return { doc: applyQuestModelToDoc(doc, clone), entryId };
}

/** Remove a quest entry from the pack document (no-op if not found). */
export function removeQuestFromDoc(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; removed: boolean } {
  const srcEntries = asRecord(asRecord(doc).entries);
  if (!entryId || !(entryId in srcEntries)) {
    return { doc, removed: false };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  delete entries[entryId];
  return { doc: clone as JsonValue, removed: true };
}
