// Pure data model, validation bounds, DAG builder, and JSON patchers for
// Cut CS.2 — Quest Studio (doc 34 §4, D-34-8, D-34-9).
import type { JsonValue } from "../proto";
import {
  mergeEdit,
  namedQuests,
  nextUniqueEntryId,
  reconcileRequires,
  utf8ByteLength,
} from "./npc-editor";
import { foldDetailKeyword } from "./quest-integrity-audit";
import type { CatalogData, NpcCatalogEntry, PackSummary } from "./store";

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
  "works_order",
  "ship_refit",
  "surface_mine",
  "passenger",
  "contact",
  "paid_passage",
  "survey",
  "prospecting_license",
  "rig_aboard",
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
  recipe?: string;
  runs?: number;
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
  /** One of {@link PREREQUISITE_KINDS}, or a later kind of the server that this editor only shows and keeps as it is. */
  prerequisiteKind: string;
  /** The quest that it names, or all of them with a comma between. */
  prerequisiteQuest: string;
  /** The whole prerequisite of such another kind, as the document has it. */
  otherPrerequisite?: JsonValue;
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

/** The kinds of prerequisite that this editor sets, with what each means. */
export const PREREQUISITE_KINDS: Readonly<Record<string, string>> = {
  open: "open (always available)",
  completed: "completed quest prerequisite",
  any_of: "any one of several quests completed",
  not_completed: "a quest neither completed nor under way",
  paid_passage: "paid passage prerequisite",
};

/** The quests that the prerequisite of a quest names. An empty name is one that is missing. */
export const prerequisiteQuests = ({ prerequisiteKind, prerequisiteQuest }: QuestEditorModel): string[] =>
  prerequisiteKind === "open" || prerequisiteKind === "paid_passage" ? [] : prerequisiteQuest.split(",").map((name) => name.trim());

/** Those of them that open the quest once they are completed. */
export const opensAfter = (quest: QuestEditorModel): string[] =>
  quest.prerequisiteKind === "completed" || quest.prerequisiteKind === "any_of" ? prerequisiteQuests(quest).filter(Boolean) : [];

/** A name that is still missing is written as missing, which the audit and the server refuse: never as a quest open to all. */
function renderPrerequisite(model: QuestEditorModel): unknown {
  const quests = prerequisiteQuests(model);
  if (!(model.prerequisiteKind in PREREQUISITE_KINDS)) return model.otherPrerequisite ?? "open";
  if (quests.length === 0) return "open";
  return { [model.prerequisiteKind]: model.prerequisiteKind === "any_of" ? { quests } : { quest: quests.join(", ") } };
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
        ? Math.round(obj.quantity)
        : 1,
    npcPack:
      typeof obj.npc_pack === "string"
        ? obj.npc_pack
        : "neighborhood.ceres_freeport",
    npc: typeof obj.npc === "string" ? obj.npc : "npc.akintola",
    mode: obj.mode === "sound" ? "sound" : "scan",
    recipe: typeof obj.recipe === "string" ? obj.recipe : "metals",
    runs: typeof obj.runs === "number" && Number.isFinite(obj.runs) ? Math.round(obj.runs) : 1,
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
    case "prospecting_license":
    case "rig_aboard":
      return { kind: obj.kind };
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
    case "works_order":
      return {
        kind: "works_order",
        market: obj.market || "ceres",
        recipe: obj.recipe || "metals",
        runs: Math.max(1, Math.round(obj.runs ?? 1)),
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
  // The server looks for a giver without `npc_pack` in the quest's own pack.
  const manifestId = asRecord(root.manifest).id;
  const selfPackId = typeof manifestId === "string" ? manifestId : "";
  const out: QuestEditorModel[] = [];

  for (const [entryId, rawEntry] of Object.entries(entries)) {
    const entry = asRecord(rawEntry);
    if (entry.kind !== "quest") continue;
    const def = asRecord(entry.def);

    let prerequisiteKind = "open";
    let prerequisiteQuest = "";
    let otherPrerequisite: JsonValue | undefined;
    // The server's default is the paid passage, so a quest without the field has that gate.
    if (def.prerequisite === undefined || def.prerequisite === "paid_passage") {
      prerequisiteKind = "paid_passage";
    } else if (typeof def.prerequisite === "object" && def.prerequisite !== null) {
      const preObj = asRecord(def.prerequisite);
      prerequisiteKind = Object.keys(preObj)[0] ?? "open";
      const { quest, quests } = asRecord(preObj[prerequisiteKind]);
      prerequisiteQuest = typeof quest === "string" ? quest : (Array.isArray(quests) ? quests : namedQuests(preObj)).join(", ");
      if (!(prerequisiteKind in PREREQUISITE_KINDS)) otherPrerequisite = def.prerequisite as JsonValue;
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
          : selfPackId,
      turnInNpc: typeof def.turn_in_npc === "string" ? def.turn_in_npc : "",
      turnInNpcPack:
        typeof def.turn_in_npc_pack === "string" ? def.turn_in_npc_pack : "",
      turnInDestination:
        typeof def.turn_in_destination === "string"
          ? def.turn_in_destination
          : "",
      prerequisiteKind,
      prerequisiteQuest,
      ...(otherPrerequisite === undefined ? {} : { otherPrerequisite }),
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
    for (const ref of opensAfter(q)) {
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

/** The `quest` entry that a model stands for. */
function renderQuestEntry(model: QuestEditorModel, selfPackId: string): Record<string, unknown> {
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
    title: model.title,
  };
  if (model.prerequisiteKind !== "paid_passage") questDef.prerequisite = renderPrerequisite(model);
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

  return { def: questDef, kind: "quest" };
}

/** Write an updated `QuestEditorModel` back into the pack JSON document and reconcile `manifest.requires`. */
export function applyQuestModelToDoc(
  doc: JsonValue,
  model: QuestEditorModel,
  packs: readonly PackSummary[] = [],
): JsonValue {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  clone.entries = entries;
  const manifestId = asRecord(clone.manifest).id;
  const selfPackId = typeof manifestId === "string" ? manifestId : "";

  const before = extractQuestModels(doc).find((q) => q.entryId === model.entryId);
  entries[model.entryId] = mergeEdit(
    entries[model.entryId],
    before && renderQuestEntry(before, selfPackId),
    renderQuestEntry(model, selfPackId),
  );

  reconcileRequires(clone, doc, packs);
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
  const copied = { ...asRecord(doc), entries: { ...entries, [entryId]: entries[quest.entryId] } };
  return { doc: applyQuestModelToDoc(copied as JsonValue, clone), entryId };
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

export type QuestTemplateId =
  | "port_trade_run"
  | "station_inspection"
  | "passenger_charter"
  | "surface_survey";

export interface QuestTemplateSpec {
  id: QuestTemplateId;
  label: string;
  baseSlug: string;
  title: string;
  destination: string;
  category: string;
  rewardSummary: string;
  introduction: string;
  completion: string;
  checkpoints: QuestCheckpointModel[];
}

function makeObjective(partial: Partial<QuestObjectiveModel> & { kind: ObjectiveKind }): QuestObjectiveModel {
  return {
    kind: partial.kind,
    origin: partial.origin ?? "ceres",
    destination: partial.destination ?? "stickney",
    market: partial.market ?? "ceres",
    unit: partial.unit ?? "tacsim.unit.dray_p",
    commodity: partial.commodity ?? "industrial_parts",
    quantity: partial.quantity ?? 1,
    npcPack: partial.npcPack ?? "neighborhood.ceres_freeport",
    npc: partial.npc ?? "npc.akintola",
    mode: partial.mode ?? "scan",
  };
}

export const QUEST_TEMPLATES: readonly QuestTemplateSpec[] = [
  {
    id: "port_trade_run",
    label: "Port Trade Run (3 steps)",
    baseSlug: "trade_run",
    title: "Corridor Fittings Trade Run",
    destination: "ceres",
    category: "trade",
    rewardSummary: "Market spread profit and harbor trade standing.",
    introduction:
      "Pick up a manifest of industrial fittings at Ceres, haul them down the corridor, and settle the sale on arrival.",
    completion:
      "The captain delivered the fittings manifest and settled accounts on schedule.",
    checkpoints: [
      {
        id: "step_1",
        title: "Acquire Industrial Fittings",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Purchase 2 units of industrial_parts on the Ceres market board.",
        objective: makeObjective({
          kind: "market_purchase",
          market: "ceres",
          commodity: "industrial_parts",
          quantity: 2,
        }),
      },
      {
        id: "step_2",
        title: "Haul Corridor Cargo",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Carry the fittings manifest from Ceres to Stickney.",
        objective: makeObjective({
          kind: "trade",
          origin: "ceres",
          destination: "stickney",
          commodity: "industrial_parts",
          quantity: 2,
        }),
      },
      {
        id: "step_3",
        title: "Settle Sale at Destination",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Sell 2 units of industrial_parts at the Stickney market counter.",
        objective: makeObjective({
          kind: "market_sale",
          market: "stickney",
          commodity: "industrial_parts",
          quantity: 2,
        }),
      },
    ],
  },
  {
    id: "station_inspection",
    label: "Station Inspection Tour (3 steps)",
    baseSlug: "inspection_tour",
    title: "Freeport Berth Inspection Tour",
    destination: "ceres",
    category: "station",
    rewardSummary: "Registry clearance and local factor introduction.",
    introduction:
      "Walk the concourse to check the posted registry board, confirm your co-op standing, and introduce yourself to the dock factor.",
    completion:
      "The captain completed the station tour and logged in with the dock factor.",
    checkpoints: [
      {
        id: "step_1",
        title: "Inspect Registry Notice",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Examine the posted registry board and run +quest/check.",
        objective: makeObjective({ kind: "observation" }),
      },
      {
        id: "step_2",
        title: "Confirm Co-op Enrollment",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Enroll with the local port cooperative via +coop.",
        objective: makeObjective({ kind: "coop_enrolment" }),
      },
      {
        id: "step_3",
        title: "Report to Port Contact",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Check in with the assigned port factor to close the inspection.",
        objective: makeObjective({
          kind: "contact",
          npcPack: "neighborhood.ceres_freeport",
          npc: "npc.akintola",
        }),
      },
    ],
  },
  {
    id: "passenger_charter",
    label: "Passenger Charter Lift (2 steps)",
    baseSlug: "passenger_charter",
    title: "Corridor Passenger Charter",
    destination: "ceres",
    category: "passage",
    rewardSummary: "Negotiated cabin fare and corridor reputation.",
    introduction:
      "Meet the waiting traveler, agree on a fair cabin rate, and deliver them safely to their port.",
    completion:
      "The captain completed the paid passenger charter on time.",
    checkpoints: [
      {
        id: "step_1",
        title: "Meet Prospective Passenger",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Introduce yourself to the waiting passenger and check berth terms.",
        objective: makeObjective({ kind: "contact" }),
      },
      {
        id: "step_2",
        title: "Complete Paid Passage",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Use +passage to accept and settle the charter.",
        // The traveler of both steps and their route come from the catalog.
        objective: makeObjective({ kind: "paid_passage" }),
      },
    ],
  },
  {
    id: "surface_survey",
    label: "Surface Survey & Ore Sample (3 steps)",
    baseSlug: "surface_survey",
    title: "Belt Claim Survey & Core Sample",
    destination: "ceres",
    category: "survey",
    rewardSummary: "Claim assay data and raw metal ore haul.",
    introduction:
      "Take a survey commission from the harbor office, run an orbital scan on an active cluster, and bring back a raw ore core.",
    completion:
      "The captain logged the orbital scan and returned with an assayed ore sample.",
    checkpoints: [
      {
        id: "step_1",
        title: "Accept Survey Commission",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Claim an active survey commission at the registry desk.",
        objective: makeObjective({ kind: "survey_commission" }),
      },
      {
        id: "step_2",
        title: "Execute Orbital Scan",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Scan a belt claim block with your survey scanner.",
        objective: makeObjective({ kind: "survey", mode: "scan" }),
      },
      {
        id: "step_3",
        title: "Extract Surface Ore Sample",
        roomPack: "neighborhood.ceres_freeport",
        roomEntry: "room.c05_registry",
        detail: "",
        instructions: "Mine 4 units of metal_ore from the surveyed surface block.",
        objective: makeObjective({
          kind: "surface_mine",
          commodity: "metal_ore",
          quantity: 4,
        }),
      },
    ],
  },
];

/**
 * The travelers that a paid passage in `packId` can name. The server wants an authored traveler on
 * exactly that route, from a pack that the quest's pack depends on.
 */
function questTravelers(
  catalog: CatalogData | null,
  packId: string,
): Array<NpcCatalogEntry & { origin: string; destination: string }> {
  return (catalog?.npcs ?? []).flatMap((n) =>
    n.role === "passenger" && n.origin && n.destination && n.pack_id !== packId
      ? [{ ...n, origin: n.origin, destination: n.destination }]
      : [],
  );
}

/** Why a template cannot be used in `packId`, or null when it can. */
export function questTemplateProblem(
  templateId: QuestTemplateId | string,
  packId: string,
  catalog: CatalogData | null,
): string | null {
  return templateId === "passenger_charter" && questTravelers(catalog, packId).length === 0
    ? "The catalog lists no traveler with a route in another pack, and the server refuses a paid passage without one."
    : null;
}

/**
 * Bind missing/invalid checkpoint rooms, observation details, contact/passenger NPCs,
 * and commodities against live catalog stations, cast, and goods.
 */
export function autoWireQuestCheckpoints(
  quest: QuestEditorModel,
  catalog: CatalogData | null,
  packId = "",
): { quest: QuestEditorModel; changedCount: number } {
  const travelers = questTravelers(catalog, packId);
  const stations = (catalog?.stations ?? []).filter((s) => s.rooms.length > 0);
  const npcs = catalog?.npcs ?? [];
  const goods = catalog?.goods ?? [];
  let changedCount = 0;

  const nextCheckpoints = quest.checkpoints.map((cp, idx) => {
    let roomPack = cp.roomPack;
    let roomEntry = cp.roomEntry;
    let detail = cp.detail;
    let obj = { ...cp.objective };
    let touched = false;

    if (stations.length > 0) {
      let station = stations.find((s) => s.pack_id === roomPack);
      let room = station?.rooms.find((r) => r.id === roomEntry);
      const moved = !station || !room;
      if (!station || !room) {
        station = station ?? stations[0]!;
        room = station.rooms[idx % station.rooms.length]!;
        if (roomPack !== station.pack_id || roomEntry !== room.id) {
          roomPack = station.pack_id;
          roomEntry = room.id;
          touched = true;
        }
      }
      if (obj.kind === "observation") {
        // A filled-in detail is the author's own: only a step that moved to another room may need a new one.
        const lost =
          moved &&
          room.details.length > 0 &&
          !room.details.some((d) => foldDetailKeyword(d) === foldDetailKeyword(detail));
        if (!detail.trim() || lost) {
          detail = room.details[0] ?? "registry board";
          touched = true;
        }
      }
    } else if (obj.kind === "observation" && !detail.trim()) {
      detail = "registry board";
      touched = true;
    }

    if (npcs.length > 0) {
      if (obj.kind === "contact" && !npcs.some((n) => n.entry_id === obj.npc)) {
        const picked =
          npcs.find((n) => n.room_pack === roomPack) ?? npcs[0]!;
        const pickedPack = picked.pack_id.startsWith("tacsim.cast.")
          ? picked.room_pack
          : picked.pack_id;
        obj = { ...obj, npc: picked.entry_id, npcPack: pickedPack || roomPack };
        touched = true;
      } else if (obj.kind === "paid_passage") {
        const named = npcs.find((n) => n.entry_id === obj.npc);
        // A traveler whose route the catalog does not give may be right, so they stay.
        const traveler =
          named?.role === "passenger"
            ? travelers.find((n) => n.entry_id === obj.npc)
            : travelers[0];
        if (
          traveler &&
          (traveler.entry_id !== obj.npc || traveler.origin !== obj.origin || traveler.destination !== obj.destination)
        ) {
          obj = {
            ...obj,
            npc: traveler.entry_id,
            npcPack: traveler.pack_id,
            origin: traveler.origin,
            destination: traveler.destination,
          };
          touched = true;
        }
      } else if (obj.kind === "passenger" && !npcs.some((n) => n.entry_id === obj.npc)) {
        const picked =
          npcs.find((n) => n.role === "passenger") ?? npcs[0]!;
        const pickedPack = picked.pack_id.startsWith("tacsim.cast.")
          ? picked.room_pack
          : picked.pack_id;
        obj = { ...obj, npc: picked.entry_id, npcPack: pickedPack || roomPack };
        touched = true;
      }
    }

    if (
      goods.length > 0 &&
      (obj.kind === "trade" ||
        obj.kind === "market_purchase" ||
        obj.kind === "market_sale" ||
        obj.kind === "surface_mine") &&
      !goods.some((g) => g.id === obj.commodity)
    ) {
      obj = { ...obj, commodity: goods[0]!.id };
      touched = true;
    }

    if (touched) changedCount++;
    return {
      ...cp,
      roomPack,
      roomEntry,
      detail,
      objective: obj,
    };
  });

  if (changedCount === 0) {
    return { quest, changedCount: 0 };
  }
  return {
    quest: { ...quest, checkpoints: nextCheckpoints },
    changedCount,
  };
}

/**
 * Create a complete, integrity-checked, 100%-pacing quest from one of the
 * 4 canonical templates, optionally chained onto an existing prerequisite quest. Returns null when
 * `questTemplateProblem` has a reason against the template.
 */
export function createQuestFromTemplate(
  doc: JsonValue,
  templateId: QuestTemplateId | string,
  packId: string,
  catalog: CatalogData | null,
  chainFromQuest: QuestEditorModel | null = null,
): { doc: JsonValue; model: QuestEditorModel; entryId: string } | null {
  if (questTemplateProblem(templateId, packId.trim(), catalog)) return null;
  const tpl =
    QUEST_TEMPLATES.find((t) => t.id === templateId) ?? QUEST_TEMPLATES[0]!;
  const { entryId } = nextUniqueEntryId(doc, "quest", tpl.baseSlug);

  const npcs = catalog?.npcs ?? [];
  const giver =
    npcs.find(
      (n) => n.interfaces.includes("quest") && n.quest_count < QUEST_BOUNDS.maxQuestsPerNpc,
    ) ??
    npcs[0] ??
    null;
  const npcId = giver?.entry_id ?? "npc.oduya";
  const npcPack = giver
    ? giver.pack_id.startsWith("tacsim.cast.")
      ? giver.room_pack
      : giver.pack_id
    : "neighborhood.ceres_freeport";

  const trimmedPack = packId.trim();
  const traveler =
    tpl.id === "passenger_charter" ? questTravelers(catalog, trimmedPack)[0] : undefined;
  const baseModel: QuestEditorModel = {
    entryId,
    npc: npcId,
    npcPack: npcPack || "neighborhood.ceres_freeport",
    prerequisiteKind: chainFromQuest ? "completed" : "open",
    prerequisiteQuest: chainFromQuest
      ? trimmedPack
        ? `${trimmedPack}/${chainFromQuest.entryId}`
        : chainFromQuest.entryId
      : "",
    choiceGroup: "",
    choicePath: "",
    category: tpl.category,
    rewardSummary: tpl.rewardSummary,
    title: tpl.title,
    destination: tpl.destination,
    introduction: tpl.introduction,
    completion: tpl.completion,
    checkpoints: tpl.checkpoints.map((cp) => ({
      ...cp,
      ...(traveler && { roomPack: traveler.room_pack, roomEntry: traveler.room }),
      objective: {
        ...cp.objective,
        ...(traveler && {
          npc: traveler.entry_id,
          npcPack: traveler.pack_id,
          origin: traveler.origin,
          destination: traveler.destination,
        }),
      },
    })),
  };

  const { quest: wired } = autoWireQuestCheckpoints(baseModel, catalog, trimmedPack);
  return {
    doc: applyQuestModelToDoc(doc, wired, catalog?.packs),
    model: wired,
    entryId,
  };
}
