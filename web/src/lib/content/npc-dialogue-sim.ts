// NPC Dialogue Prompt Assembler, Token Budget & Interface Parity Auditor,
// Deterministic Player Probe Simulator, and Quest Pacing Estimator
// (Content Studio PR 19).
import type { JsonValue } from "../proto";
import {
  applyNpcModelToDoc,
  extractLorePools,
  extractNpcModels,
  nextUniqueEntryId,
  type LorePoolEditorModel,
  type NpcEditorModel,
} from "./npc-editor";
import type { QuestEditorModel } from "./quest-editor";

export interface NpcPromptPreview {
  assembledPrompt: string;
  charCount: number;
  estimatedTokens: number;
  tierTokenCap: number;
  overBudget: boolean;
  attachedLoreCount: number;
  missingCommands: string[];
  warnings: string[];
}

export type ProbeVerdict = "guardrail_refusal" | "grounded_fact" | "lore_recall" | "fallback";

export interface NpcProbeResult {
  query: string;
  verdict: ProbeVerdict;
  matchedItems: string[];
  simulatedReply: string;
}

export type NpcDialogueBatteryCaseId =
  | "knows_recall"
  | "guardrail_refusal"
  | "lore_recall"
  | "fallback_probe";

export interface NpcDialogueBatteryCase {
  id: NpcDialogueBatteryCaseId;
  label: string;
  query: string;
  expectedVerdict: ProbeVerdict;
  actualVerdict: ProbeVerdict;
  passed: boolean;
  simulatedReply: string;
}

export interface NpcDialogueBatteryReport {
  cases: NpcDialogueBatteryCase[];
  passedCount: number;
  totalCount: number;
  groundingScorePct: number;
}

export type NpcRolePresetId =
  | "storefront_merchant"
  | "harbor_master"
  | "dockyard_mechanic"
  | "corridor_courier"
  | "port_security";

export interface NpcRolePresetSpec {
  id: NpcRolePresetId;
  label: string;
  role: "station" | "crew" | "passenger";
  tier: "major" | "minor" | "extra";
  baseSlug: string;
  name: string;
  persona: string;
  background: string;
  speechStyle: string;
  goals: string[];
  knows: string[];
  doesNotKnow: string[];
  fallback: string[];
  watch: string[];
  interfaces: string[];
  commandRefs: string[];
  tags: string[];
}

export interface QuestPacingReport {
  checkpointCount: number;
  distinctStations: number;
  distinctRooms: number;
  estimatedMinutes: number;
  objectiveMix: Record<string, number>;
  pacingScore: number;
  warnings: string[];
}

const INTERFACE_COMMAND_MAP: Record<string, string> = {
  hire: "+sortie",
  passenger: "+passage",
  quest: "+quest",
  coop: "+coop",
};

const TIER_TOKEN_CAPS: Record<string, number> = {
  extra: 450,
  minor: 600,
  supporting: 1000,
  major: 1600,
};

const OBJECTIVE_MINUTES: Record<string, number> = {
  observation: 1.5,
  contact: 2.0,
  coop_enrolment: 2.5,
  market_purchase: 2.5,
  market_sale: 2.5,
  ship_refit: 3.0,
  trade: 3.5,
  passenger: 4.5,
  paid_passage: 5.0,
  survey: 5.5,
  surface_mine: 6.0,
  survey_commission: 6.5,
};

function tokenize(text: string): string[] {
  return text
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, " ")
    .split(/\s+/)
    .filter((w) => w.length >= 3);
}

function overlapScore(queryTokens: string[], text: string): number {
  if (queryTokens.length === 0) return 0;
  const target = new Set(tokenize(text));
  let hits = 0;
  for (const t of queryTokens) {
    if (target.has(t)) hits++;
  }
  return hits;
}

/** Collect public lore lines attached to an actor via matching tags (`crates/mush-npc/src/prompt.rs:143-155` excludes `guarded`/`secret`). */
export function collectAttachedLoreLines(
  npc: NpcEditorModel,
  lorePools: LorePoolEditorModel[],
): string[] {
  const lines: string[] = [];
  for (const l of npc.lore) {
    if ((!l.tier || l.tier === "public") && l.fact.trim()) {
      lines.push(`${l.subject}: ${l.fact}`);
    }
  }
  const tagSet = new Set(npc.tags.map((t) => t.trim()).filter((t) => t.length > 0));
  for (const pool of lorePools) {
    const tag = pool.tag.trim();
    if (tag && tagSet.has(tag)) {
      for (const e of pool.entries) {
        if ((!e.tier || e.tier === "public") && e.fact.trim()) {
          lines.push(`[#${tag}] ${e.subject}: ${e.fact}`);
        }
      }
    }
  }
  return lines;
}

/** Assemble the character's runtime system prompt, token budget, and interface/command audit. */
export function assembleNpcPromptPreview(
  npc: NpcEditorModel,
  lorePools: LorePoolEditorModel[] = [],
): NpcPromptPreview {
  const attachedLore = collectAttachedLoreLines(npc, lorePools);
  const parts: string[] = [
    `Name: ${npc.name} (${npc.entryId}) | Tier: ${npc.tier} | Role: ${npc.role}`,
    `Station: ${npc.roomPack} :: ${npc.room}`,
    `Persona: ${npc.persona}`,
    `Background: ${npc.background}`,
    `Speech style: ${npc.speechStyle}`,
  ];
  if (npc.goals.length > 0) parts.push(`Goals:\n- ${npc.goals.join("\n- ")}`);
  if (npc.knows.length > 0) parts.push(`Knows:\n- ${npc.knows.join("\n- ")}`);
  if (npc.doesNotKnow.length > 0) {
    parts.push(`Out of scope (do not invent):\n- ${npc.doesNotKnow.join("\n- ")}`);
  }
  if (attachedLore.length > 0) {
    parts.push(`Shared lore (${attachedLore.length}):\n- ${attachedLore.slice(0, 8).join("\n- ")}`);
  }
  if (npc.commandRefs.length > 0) {
    parts.push(`Command guidance: ${npc.commandRefs.join(", ")}`);
  }

  const assembledPrompt = parts.join("\n\n");
  const charCount = assembledPrompt.length;
  const estimatedTokens = Math.max(1, Math.ceil(charCount / 4));
  const tierTokenCap = TIER_TOKEN_CAPS[npc.tier] ?? 800;
  const overBudget = estimatedTokens > tierTokenCap;

  const existingCmds = new Set(npc.commandRefs.map((c) => c.trim()));
  const missingCommands: string[] = [];
  for (const iface of npc.interfaces) {
    const reqCmd = INTERFACE_COMMAND_MAP[iface];
    if (reqCmd && !existingCmds.has(reqCmd) && !missingCommands.includes(reqCmd)) {
      missingCommands.push(reqCmd);
    }
  }

  const warnings: string[] = [];
  if (overBudget) {
    warnings.push(
      `Estimated ${estimatedTokens} tokens exceeds ${npc.tier} tier budget (${tierTokenCap} tokens).`,
    );
  }
  if (missingCommands.length > 0) {
    warnings.push(
      `Interfaces expect command guidance refs: ${missingCommands.join(", ")}.`,
    );
  }
  if (npc.fallback.length === 0) {
    warnings.push("No deterministic fallback lines authored for offline/rate-limited replies.");
  }
  if (npc.doesNotKnow.length === 0) {
    warnings.push("No out-of-scope boundaries (`does_not_know`) defined to prevent hallucination.");
  }

  return {
    assembledPrompt,
    charCount,
    estimatedTokens,
    tierTokenCap,
    overBudget,
    attachedLoreCount: attachedLore.length,
    missingCommands,
    warnings,
  };
}

/** Merge any missing interface-required command refs into `npc.commandRefs`. */
export function syncRecommendedCommands(npc: NpcEditorModel): string[] {
  const next = [...npc.commandRefs];
  const existing = new Set(next.map((c) => c.trim()));
  for (const iface of npc.interfaces) {
    const reqCmd = INTERFACE_COMMAND_MAP[iface];
    if (reqCmd && !existing.has(reqCmd)) {
      next.push(reqCmd);
      existing.add(reqCmd);
    }
  }
  return next;
}

/** Deterministic local dialogue probe simulator testing guardrails, knows, lore, and fallbacks. */
export function probeNpcDialogue(
  npc: NpcEditorModel,
  lorePools: LorePoolEditorModel[],
  playerMessage: string,
): NpcProbeResult {
  const query = playerMessage.trim();
  const qTokens = tokenize(query);

  // 1. Check out-of-scope guardrails first
  const guardrailHits = npc.doesNotKnow.filter((d) => overlapScore(qTokens, d) > 0);
  if (guardrailHits.length > 0) {
    const fallbackLine =
      npc.fallback[0] ?? "That is outside my watch; ask the harbor desk.";
    return {
      query,
      verdict: "guardrail_refusal",
      matchedItems: guardrailHits,
      simulatedReply: `[Guardrail hit] "${fallbackLine}" (declines: ${guardrailHits[0]})`,
    };
  }

  // 2. Check character's direct `knows` list
  const scoredKnows = npc.knows
    .map((k) => ({ text: k, score: overlapScore(qTokens, k) }))
    .filter((x) => x.score > 0)
    .sort((a, b) => b.score - a.score);
  if (scoredKnows.length > 0) {
    const top = scoredKnows.slice(0, 2).map((s) => s.text);
    const cmdHint =
      npc.commandRefs.length > 0 ? ` (hints: ${npc.commandRefs.slice(0, 2).join(", ")})` : "";
    return {
      query,
      verdict: "grounded_fact",
      matchedItems: top,
      simulatedReply: `"${top[0]}"${cmdHint}`,
    };
  }

  // 3. Check shared lore pool entries
  const attachedLore = collectAttachedLoreLines(npc, lorePools);
  const scoredLore = attachedLore
    .map((l) => ({ text: l, score: overlapScore(qTokens, l) }))
    .filter((x) => x.score > 0)
    .sort((a, b) => b.score - a.score);
  if (scoredLore.length > 0) {
    const top = scoredLore.slice(0, 2).map((s) => s.text);
    return {
      query,
      verdict: "lore_recall",
      matchedItems: top,
      simulatedReply: `[Lore recall] "${top[0]}"`,
    };
  }

  // 4. Deterministic fallback line
  const fb = npc.fallback[0] ?? "No fallback authored yet.";
  return {
    query,
    verdict: "fallback",
    matchedItems: npc.fallback.length > 0 ? [fb] : [],
    simulatedReply: `[Fallback] "${fb}"`,
  };
}

const FALLBACK_BATTERY_QUERY = "quantum hyperspace dragon crystal prophecy";

/**
 * Run a deterministic 3-to-4 check QA battery verifying knowledge recall,
 * out-of-scope guardrail refusal, attached public lore recall (when present),
 * and authored fallback handling on an NPC profile.
 */
export function runNpcDialogueBattery(
  npc: NpcEditorModel,
  lorePools: LorePoolEditorModel[] = [],
): NpcDialogueBatteryReport {
  const cases: NpcDialogueBatteryCase[] = [];

  const knowsQuery =
    npc.knows.find((k) => k.trim().length > 0)?.trim() ?? "station roster schedule";
  const knowsProbe = probeNpcDialogue(npc, lorePools, knowsQuery);
  cases.push({
    id: "knows_recall",
    label: "Knowledge Recall",
    query: knowsQuery,
    expectedVerdict: "grounded_fact",
    actualVerdict: knowsProbe.verdict,
    passed: knowsProbe.verdict === "grounded_fact",
    simulatedReply: knowsProbe.simulatedReply,
  });

  const guardQuery =
    npc.doesNotKnow.find((d) => d.trim().length > 0)?.trim() ??
    "classified fleet cipher keys";
  const guardProbe = probeNpcDialogue(npc, lorePools, guardQuery);
  cases.push({
    id: "guardrail_refusal",
    label: "Guardrail Refusal",
    query: guardQuery,
    expectedVerdict: "guardrail_refusal",
    actualVerdict: guardProbe.verdict,
    passed: guardProbe.verdict === "guardrail_refusal",
    simulatedReply: guardProbe.simulatedReply,
  });

  const attachedLore = collectAttachedLoreLines(npc, lorePools);
  if (attachedLore.length > 0) {
    const loreQuery = attachedLore[0]!;
    const loreProbe = probeNpcDialogue(npc, lorePools, loreQuery);
    cases.push({
      id: "lore_recall",
      label: "Attached Lore",
      query: loreQuery,
      expectedVerdict: "lore_recall",
      actualVerdict: loreProbe.verdict,
      passed:
        loreProbe.verdict === "lore_recall" || loreProbe.verdict === "grounded_fact",
      simulatedReply: loreProbe.simulatedReply,
    });
  }

  const fbProbe = probeNpcDialogue(npc, lorePools, FALLBACK_BATTERY_QUERY);
  cases.push({
    id: "fallback_probe",
    label: "Authored Fallback",
    query: FALLBACK_BATTERY_QUERY,
    expectedVerdict: "fallback",
    actualVerdict: fbProbe.verdict,
    passed: fbProbe.verdict === "fallback" && npc.fallback.some((f) => f.trim().length > 0),
    simulatedReply: fbProbe.simulatedReply,
  });

  const totalCount = cases.length;
  const passedCount = cases.filter((c) => c.passed).length;
  const groundingScorePct =
    totalCount > 0 ? Math.round((passedCount * 100) / totalCount) : 0;

  return {
    cases,
    passedCount,
    totalCount,
    groundingScorePct,
  };
}

export const NPC_ROLE_PRESETS: readonly NpcRolePresetSpec[] = [
  {
    id: "storefront_merchant",
    label: "Storefront Merchant (Station)",
    role: "station",
    tier: "minor",
    baseSlug: "merchant",
    name: "Factor Mireille Tan",
    persona:
      "Sharp-eyed storefront factor tracking wholesale cargo prices and station warehouse inventory.",
    background:
      "Fifteen years managing berthside wholesale counters and bonded commodity crates across the Belt.",
    speechStyle: "Crisp, numerical, polite when the ledger balances.",
    goals: [
      "Move bonded stock before storage demurrage accrues.",
      "Keep regular haulers supplied with fair quotes.",
    ],
    knows: [
      "Wholesale bids, storage demurrage, bonded storefront counter hours.",
    ],
    doesNotKnow: [
      "Classified fleet cipher keys; private syndicate ledgers.",
    ],
    fallback: [
      "Check the counter board while I reconcile this invoice.",
      "I only quote posted warehouse rates; ask the harbor desk for berth clearance.",
    ],
    watch: ["market", "quote", "cargo"],
    interfaces: ["npc.lore"],
    commandRefs: ["+market"],
    tags: ["corridor_trade"],
  },
  {
    id: "harbor_master",
    label: "Harbor Master (Quest Dispatcher)",
    role: "station",
    tier: "major",
    baseSlug: "harbor_master",
    name: "Harbor Master Kofi Mensah",
    persona:
      "Methodical traffic coordinator overseeing docking queues, manifests, and station dispatches.",
    background:
      "Former orbital tug pilot promoted to run port registry and charter clearances.",
    speechStyle: "Measured, clipped, grounded in docking protocol.",
    goals: [
      "Keep docking rings clear of overdue hulls.",
      "Dispatch vetted captains on station maintenance contracts.",
    ],
    knows: [
      "Docking bay schedules, registry clearance rules, posted station contracts.",
    ],
    doesNotKnow: [
      "Unfiled black-market manifests; encrypted military patrol orders.",
    ],
    fallback: [
      "Hold by the registry counter until this docking beacon clears.",
      "File a standard manifest inquiry if you need bay clearance.",
    ],
    watch: ["berth", "registry", "contract"],
    interfaces: ["quest", "help"],
    commandRefs: ["+quest"],
    tags: ["corridor_trade", "port_ceres"],
  },
  {
    id: "dockyard_mechanic",
    label: "Dockyard Mechanic (Crew for Hire)",
    role: "crew",
    tier: "minor",
    baseSlug: "mechanic",
    name: "Chief Wrench Tomas Herrera",
    persona:
      "Practical dockyard mechanic keeping reaction thrusters and hull seals flightworthy.",
    background:
      "Trained in Freeport repair gantries rebuilding pumps, radiators, and hull plating on Belt haulers.",
    speechStyle: "Blunt, practical, quick with torque specs.",
    goals: [
      "Sign aboard a well-kept freighter for steady maintenance work.",
      "Keep hull patches sealed and radiator loops balanced.",
    ],
    knows: [
      "Thruster nozzle servicing, hull seal patches, crew recovery duties.",
    ],
    doesNotKnow: [
      "Corporate boardroom mergers; confidential naval weapons telemetry.",
    ],
    fallback: [
      "Hand me a torque wrench and ask again after this seal holds.",
      "I fix hulls and drives; talk to the registry desk about port politics.",
    ],
    watch: ["hull", "repair", "thruster"],
    interfaces: ["hire"],
    commandRefs: ["+sortie", "+crew"],
    tags: ["corridor_trade"],
  },
  {
    id: "corridor_courier",
    label: "Corridor Courier (Passenger)",
    role: "passenger",
    tier: "minor",
    baseSlug: "courier",
    name: "Courier Nadia Okafor",
    persona:
      "Punctual inter-station courier carrying sealed commercial correspondence between Belt ports.",
    background:
      "Rides fast freighter berths along the Ceres-Stickney lane delivering audited bills of lading.",
    speechStyle: "Brisk, courteous, focused on arrival windows.",
    goals: [
      "Reach Stickney Yards before the quarterly settlement bell.",
      "Book reliable cabin passage with a punctual captain.",
    ],
    knows: [
      "Inter-station transit schedules, cabin fare rates, courier pouch protocols.",
    ],
    doesNotKnow: [
      "Unsealed client ledgers; restricted naval transponder codes.",
    ],
    fallback: [
      "My timetable is tight; confirm your departure slot if you have a spare cabin.",
      "I only discuss passage terms and arrival windows.",
    ],
    watch: ["passage", "berth", "courier"],
    interfaces: ["passenger"],
    commandRefs: ["+passage", "+ship"],
    tags: ["corridor_trade"],
  },
  {
    id: "port_security",
    label: "Port Security Officer (Station)",
    role: "station",
    tier: "extra",
    baseSlug: "security",
    name: "Officer Linnea Lindqvist",
    persona:
      "Watchful concourse patrol officer enforcing airlock safety and customs checkpoints.",
    background:
      "Walked concourse rings and cargo airlock inspections for eight tours.",
    speechStyle: "Calm, brief, by-the-book.",
    goals: [
      "Keep airlock seals unobstructed and weapons stowed on the concourse.",
      "Direct visitors to the customs desk or medical bay.",
    ],
    knows: [
      "Concourse safety rules, airlock inspection lanes, emergency exits.",
    ],
    doesNotKnow: [
      "Private merchant credit lines; undercover customs warrants.",
    ],
    fallback: [
      "Keep the airlock lane clear and check the posted concourse notice.",
      "Direct customs disputes to the harbor magistrate.",
    ],
    watch: ["security", "airlock", "customs"],
    interfaces: ["help"],
    commandRefs: [],
    tags: ["port_ceres"],
  },
] as const;

function inferDefaultRoomPack(doc: JsonValue | null): string {
  if (doc && typeof doc === "object" && !Array.isArray(doc)) {
    const manifest = (doc as Record<string, unknown>).manifest;
    if (manifest && typeof manifest === "object" && !Array.isArray(manifest)) {
      const id = String((manifest as Record<string, unknown>).id ?? "").trim();
      if (id.startsWith("tacsim.cast.")) {
        return `neighborhood.${id.slice("tacsim.cast.".length)}`;
      }
      if (id.startsWith("neighborhood.")) {
        return id;
      }
    }
  }
  return "neighborhood.ceres_freeport";
}

/** Create a complete, byte-budget-clean, guardrail-verified NPC from a canonical archetype preset. */
export function createNpcFromRolePreset(
  doc: JsonValue,
  presetId: NpcRolePresetId | string,
  roomPack?: string,
  room?: string,
): { doc: JsonValue; model: NpcEditorModel; entryId: string } {
  const preset =
    NPC_ROLE_PRESETS.find((p) => p.id === presetId) ?? NPC_ROLE_PRESETS[0]!;
  const { slug, entryId } = nextUniqueEntryId(doc, "npc", preset.baseSlug);
  const resolvedRoomPack = roomPack?.trim() || inferDefaultRoomPack(doc);
  const resolvedRoom = room?.trim() || "room.c04_concourse";

  const model: NpcEditorModel = {
    slug,
    entryId,
    name: preset.name,
    tier: preset.tier,
    roomPack: resolvedRoomPack,
    room: resolvedRoom,
    enabled: true,
    cooldownS: null,
    dailyTokens: null,
    persona: preset.persona,
    background: preset.background,
    speechStyle: preset.speechStyle,
    goals: [...preset.goals],
    knows: [...preset.knows],
    doesNotKnow: [...preset.doesNotKnow],
    fallback: [...preset.fallback],
    watch: [...preset.watch],
    interfaces: [...preset.interfaces],
    commandRefs: [...preset.commandRefs],
    tags: [...preset.tags],
    lore: [],
    role: preset.role,
    crewTerms:
      preset.role === "crew"
        ? {
            schema: 1,
            npc: entryId,
            port: "ceres",
            duties: ["recovery", "mining"],
            fee_minor: 45_000,
            daily_wage_minor: 2_200,
            entryKey: `crew.${slug}`,
            entryKind: "crew_offer",
            mission_scope: "subordinate_operator",
          }
        : null,
    passengerTerms:
      preset.role === "passenger"
        ? {
            npc: entryId,
            origin: "ceres",
            destination: "stickney",
            fare_minor: 48_000,
            opening_fare_minor: 48_000,
            max_fare_minor: 62_000,
            funding_minor: 75_000,
            deadline_days: 14,
            opening:
              "Need a clean cabin to Stickney Yards before the settlement window closes.",
            settled: "Prompt arrival and fair ledger, Captain.",
            entryKey: `passenger.${slug}`,
          }
        : null,
  };

  return {
    doc: applyNpcModelToDoc(doc, model),
    model,
    entryId,
  };
}

/** Estimate quest pacing, travel complexity, completion minutes, and structural warnings. */
export function analyzeQuestPacing(quest: QuestEditorModel | null): QuestPacingReport {
  if (!quest) {
    return {
      checkpointCount: 0,
      distinctStations: 0,
      distinctRooms: 0,
      estimatedMinutes: 0,
      objectiveMix: {},
      pacingScore: 0,
      warnings: ["No quest selected."],
    };
  }

  const stations = new Set<string>();
  const rooms = new Set<string>();
  const objectiveMix: Record<string, number> = {};
  let minutes = 1.0; // giver intro + turn-in overhead
  let prevStation = quest.npcPack;
  let consecutiveTalk = 0;
  let maxConsecutiveTalk = 0;
  let missingInstructions = 0;

  for (const cp of quest.checkpoints) {
    if (cp.roomPack) stations.add(cp.roomPack);
    if (cp.roomEntry) rooms.add(`${cp.roomPack}:${cp.roomEntry}`);
    const kind = cp.objective.kind;
    objectiveMix[kind] = (objectiveMix[kind] ?? 0) + 1;
    minutes += OBJECTIVE_MINUTES[kind] ?? 3.0;
    if (cp.roomPack && prevStation && cp.roomPack !== prevStation) {
      minutes += 3.5; // inter-station transit leg
    }
    prevStation = cp.roomPack || prevStation;

    if (kind === "contact" || kind === "observation") {
      consecutiveTalk++;
      maxConsecutiveTalk = Math.max(maxConsecutiveTalk, consecutiveTalk);
    } else {
      consecutiveTalk = 0;
    }
    if (!cp.instructions.trim()) missingInstructions++;
  }

  const warnings: string[] = [];
  if (quest.checkpoints.length === 0) {
    warnings.push("Quest has zero checkpoints.");
  }
  if (!quest.introduction.trim()) {
    warnings.push("Giver introduction prose is empty.");
  }
  if (!quest.completion.trim()) {
    warnings.push("Completion prose is empty.");
  }
  if (maxConsecutiveTalk >= 3) {
    warnings.push(
      `${maxConsecutiveTalk} consecutive contact/observation steps with no trade, transit, or survey break.`,
    );
  }
  if (missingInstructions > 0) {
    warnings.push(`${missingInstructions} checkpoint(s) missing player guidance instructions.`);
  }

  const penalty = warnings.length * 16 + (quest.checkpoints.length === 0 ? 40 : 0);
  const pacingScore = Math.max(0, Math.min(100, 100 - penalty));

  return {
    checkpointCount: quest.checkpoints.length,
    distinctStations: stations.size,
    distinctRooms: rooms.size,
    estimatedMinutes: Math.round(minutes * 10) / 10,
    objectiveMix,
    pacingScore,
    warnings,
  };
}

export type QuestActivityBucket = "trade" | "exploration" | "combat_ops" | "social";

export interface QuestCampaignNodeReport {
  entryId: string;
  title: string;
  npc: string;
  choiceGroup: string;
  choicePath: string;
  chainDepth: number;
  estimatedMinutes: number;
  cumulativeMinutes: number;
  pacingScore: number;
  dominantActivity: QuestActivityBucket;
  unqualifiedPrerequisite: boolean;
}

export interface QuestCampaignActivityMix {
  trade: number;
  exploration: number;
  combatOps: number;
  social: number;
}

export interface QuestCampaignReport {
  totalQuests: number;
  rootQuestCount: number;
  maxChainDepth: number;
  criticalPathQuestIds: string[];
  criticalPathMinutes: number;
  totalPackMinutes: number;
  effectiveCampaignMinutes: number;
  choiceGroupCount: number;
  maxQuestsPerGiver: number;
  busiestGiverNpc: string;
  averagePacingScore: number;
  hasCycle: boolean;
  unqualifiedPrereqIds: string[];
  activityMix: QuestCampaignActivityMix;
  campaignHealthScore: number;
  nodes: QuestCampaignNodeReport[];
  warnings: string[];
}

function classifyObjectiveActivity(kind: string): QuestActivityBucket {
  switch (kind) {
    case "trade":
    case "market_purchase":
    case "market_sale":
    case "passenger":
    case "paid_passage":
      return "trade";
    case "survey":
    case "survey_commission":
    case "surface_mine":
      return "exploration";
    case "ship_refit":
      return "combat_ops";
    default:
      return "social";
  }
}

function round1Away(val: number): number {
  const scaled = val * 10;
  return (scaled >= 0 ? Math.floor(scaled + 0.5) : -Math.floor(-scaled + 0.5)) / 10;
}

function roundIntAway(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Simulate an entire quest pack's progression DAG: critical-path playtime, choice-group
 * effective campaign duration, NPC giver workload, objective activity mix, and health score.
 */
export function simulateQuestCampaign(
  packId: string,
  quests: ReadonlyArray<QuestEditorModel>,
): QuestCampaignReport {
  const normPack = packId.trim();
  if (quests.length === 0) {
    return {
      totalQuests: 0,
      rootQuestCount: 0,
      maxChainDepth: 0,
      criticalPathQuestIds: [],
      criticalPathMinutes: 0,
      totalPackMinutes: 0,
      effectiveCampaignMinutes: 0,
      choiceGroupCount: 0,
      maxQuestsPerGiver: 0,
      busiestGiverNpc: "",
      averagePacingScore: 0,
      hasCycle: false,
      unqualifiedPrereqIds: [],
      activityMix: { trade: 0, exploration: 0, combatOps: 0, social: 0 },
      campaignHealthScore: 100,
      nodes: [],
      warnings: [],
    };
  }

  const byId = new Map<string, QuestEditorModel>();
  const pacingById = new Map<string, QuestPacingReport>();
  for (const q of quests) {
    byId.set(q.entryId, q);
    pacingById.set(q.entryId, analyzeQuestPacing(q));
  }

  const parentOf = new Map<string, string>();
  const unqualifiedPrereqIds: string[] = [];
  const unqualifiedSet = new Set<string>();
  const giverCounts = new Map<string, number>();

  for (const q of quests) {
    const giver = q.npc.trim();
    if (giver) giverCounts.set(giver, (giverCounts.get(giver) ?? 0) + 1);
    if (q.prerequisiteKind === "completed") {
      const pre = q.prerequisiteQuest.trim();
      if (pre) {
        const slash = pre.indexOf("/");
        if (slash < 0) {
          unqualifiedPrereqIds.push(q.entryId);
          unqualifiedSet.add(q.entryId);
          if (byId.has(pre)) parentOf.set(q.entryId, pre);
        } else {
          const pPack = pre.slice(0, slash);
          const pEntry = pre.slice(slash + 1);
          if ((!normPack || pPack === normPack) && byId.has(pEntry)) {
            parentOf.set(q.entryId, pEntry);
          }
        }
      }
    }
  }

  let hasCycle = false;
  const memoPath = new Map<string, { depth: number; minutes: number; path: string[] }>();

  const traceChain = (
    id: string,
    visiting: Set<string>,
  ): { depth: number; minutes: number; path: string[] } => {
    const cached = memoPath.get(id);
    if (cached) return cached;
    const ownMin = pacingById.get(id)?.estimatedMinutes ?? 0;
    if (visiting.has(id)) {
      hasCycle = true;
      return { depth: 1, minutes: ownMin, path: [id] };
    }
    const parent = parentOf.get(id);
    if (!parent) {
      const res = { depth: 1, minutes: ownMin, path: [id] };
      memoPath.set(id, res);
      return res;
    }
    visiting.add(id);
    const parentRes = traceChain(parent, visiting);
    visiting.delete(id);
    if (parentRes.path.includes(id)) {
      hasCycle = true;
      const cycRes = { depth: 1, minutes: ownMin, path: [id] };
      memoPath.set(id, cycRes);
      return cycRes;
    }
    const res = {
      depth: parentRes.depth + 1,
      minutes: round1Away(parentRes.minutes + ownMin),
      path: [...parentRes.path, id],
    };
    memoPath.set(id, res);
    return res;
  };

  const nodes: QuestCampaignNodeReport[] = [];
  const activityMix: QuestCampaignActivityMix = {
    trade: 0,
    exploration: 0,
    combatOps: 0,
    social: 0,
  };
  const choiceGroupMax = new Map<string, number>();
  let ungroupedMinutes = 0;
  let totalPackMinutesRaw = 0;
  let sumPacing = 0;
  let rootQuestCount = 0;

  let bestCritMinutes = -1;
  let bestCritDepth = -1;
  let bestCritId = "";
  let criticalPathQuestIds: string[] = [];

  for (const q of quests) {
    const pacing = pacingById.get(q.entryId)!;
    const chain = traceChain(q.entryId, new Set<string>());
    if (!parentOf.has(q.entryId)) rootQuestCount++;

    let qTrade = 0;
    let qExplore = 0;
    let qOps = 0;
    let qSocial = 0;
    for (const cp of q.checkpoints) {
      const bucket = classifyObjectiveActivity(cp.objective.kind);
      if (bucket === "trade") {
        qTrade++;
        activityMix.trade++;
      } else if (bucket === "exploration") {
        qExplore++;
        activityMix.exploration++;
      } else if (bucket === "combat_ops") {
        qOps++;
        activityMix.combatOps++;
      } else {
        qSocial++;
        activityMix.social++;
      }
    }

    let dominant: QuestActivityBucket = "social";
    let bestCount = -1;
    const candidates: Array<[QuestActivityBucket, number]> = [
      ["trade", qTrade],
      ["exploration", qExplore],
      ["combat_ops", qOps],
      ["social", qSocial],
    ];
    for (const [b, c] of candidates) {
      if (c > bestCount) {
        bestCount = c;
        dominant = b;
      }
    }
    if (q.checkpoints.length === 0) dominant = "social";

    totalPackMinutesRaw += pacing.estimatedMinutes;
    sumPacing += pacing.pacingScore;

    const cg = q.choiceGroup.trim();
    if (cg) {
      const prev = choiceGroupMax.get(cg) ?? 0;
      if (pacing.estimatedMinutes > prev) choiceGroupMax.set(cg, pacing.estimatedMinutes);
    } else {
      ungroupedMinutes += pacing.estimatedMinutes;
    }

    if (
      chain.minutes > bestCritMinutes ||
      (chain.minutes === bestCritMinutes && chain.depth > bestCritDepth) ||
      (chain.minutes === bestCritMinutes &&
        chain.depth === bestCritDepth &&
        (bestCritId === "" || q.entryId < bestCritId))
    ) {
      bestCritMinutes = chain.minutes;
      bestCritDepth = chain.depth;
      bestCritId = q.entryId;
      criticalPathQuestIds = [...chain.path];
    }

    nodes.push({
      entryId: q.entryId,
      title: q.title,
      npc: q.npc,
      choiceGroup: cg,
      choicePath: q.choicePath.trim(),
      chainDepth: chain.depth,
      estimatedMinutes: pacing.estimatedMinutes,
      cumulativeMinutes: chain.minutes,
      pacingScore: pacing.pacingScore,
      dominantActivity: dominant,
      unqualifiedPrerequisite: unqualifiedSet.has(q.entryId),
    });
  }

  let effectiveRaw = ungroupedMinutes;
  for (const branchMax of choiceGroupMax.values()) effectiveRaw += branchMax;

  let maxChainDepth = 0;
  for (const n of nodes) {
    if (n.chainDepth > maxChainDepth) maxChainDepth = n.chainDepth;
  }

  let maxQuestsPerGiver = 0;
  let busiestGiverNpc = "";
  for (const [npc, cnt] of giverCounts.entries()) {
    if (cnt > maxQuestsPerGiver || (cnt === maxQuestsPerGiver && (busiestGiverNpc === "" || npc < busiestGiverNpc))) {
      maxQuestsPerGiver = cnt;
      busiestGiverNpc = npc;
    }
  }

  const averagePacingScore = roundIntAway(sumPacing / quests.length);
  const activeBuckets =
    (activityMix.trade > 0 ? 1 : 0) +
    (activityMix.exploration > 0 ? 1 : 0) +
    (activityMix.combatOps > 0 ? 1 : 0) +
    (activityMix.social > 0 ? 1 : 0);

  const warnings: string[] = [];
  let health = 100;
  if (hasCycle) {
    health -= 20;
    warnings.push("Prerequisite cycle detected in campaign progression graph.");
  }
  if (unqualifiedPrereqIds.length > 0) {
    health -= 15;
    warnings.push(
      `${unqualifiedPrereqIds.length} quest(s) use unqualified bare prerequisite IDs (must use pack_id/entry_id).`,
    );
  }
  if (maxQuestsPerGiver > 8) {
    health -= 15;
    warnings.push(
      `Giver '${busiestGiverNpc}' exceeds the 8-quest NPC cap (${maxQuestsPerGiver} quests).`,
    );
  }
  if (quests.length >= 3 && activeBuckets < 2) {
    health -= 10;
    warnings.push(
      `Campaign uses only one activity type across ${quests.length} quests; mix trade, exploration, and social objectives.`,
    );
  }
  if (averagePacingScore < 80) {
    health -= 10;
    warnings.push(`Average quest pacing score is ${averagePacingScore}% (target >= 80%).`);
  }

  return {
    totalQuests: quests.length,
    rootQuestCount,
    maxChainDepth,
    criticalPathQuestIds,
    criticalPathMinutes: round1Away(Math.max(0, bestCritMinutes)),
    totalPackMinutes: round1Away(totalPackMinutesRaw),
    effectiveCampaignMinutes: round1Away(effectiveRaw),
    choiceGroupCount: choiceGroupMax.size,
    maxQuestsPerGiver,
    busiestGiverNpc,
    averagePacingScore,
    hasCycle,
    unqualifiedPrereqIds,
    activityMix,
    campaignHealthScore: Math.max(0, health),
    nodes,
    warnings,
  };
}

/**
 * 1-click pack auto-fix: rewrites any bare `prerequisite.completed.quest` entry IDs
 * without a `pack_id/` prefix to `${packId}/${bareId}`.
 */
export function qualifyBareQuestPrerequisites(
  doc: JsonValue,
  packId: string,
): { doc: JsonValue; qualifiedCount: number; qualifiedQuestIds: string[] } {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return { doc, qualifiedCount: 0, qualifiedQuestIds: [] };
  }
  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const manifest =
    cloned.manifest && typeof cloned.manifest === "object" && !Array.isArray(cloned.manifest)
      ? (cloned.manifest as Record<string, unknown>)
      : null;
  const resolvedPack =
    packId.trim() || (typeof manifest?.id === "string" ? manifest.id.trim() : "");
  if (!resolvedPack) {
    return { doc, qualifiedCount: 0, qualifiedQuestIds: [] };
  }
  const entries =
    cloned.entries && typeof cloned.entries === "object" && !Array.isArray(cloned.entries)
      ? (cloned.entries as Record<string, unknown>)
      : null;
  if (!entries) {
    return { doc, qualifiedCount: 0, qualifiedQuestIds: [] };
  }

  const qualifiedQuestIds: string[] = [];
  for (const [entryId, rawEntry] of Object.entries(entries)) {
    if (!rawEntry || typeof rawEntry !== "object" || Array.isArray(rawEntry)) continue;
    const entry = rawEntry as Record<string, unknown>;
    if (entry.kind !== "quest") continue;
    const def =
      entry.def && typeof entry.def === "object" && !Array.isArray(entry.def)
        ? (entry.def as Record<string, unknown>)
        : null;
    if (!def) continue;
    const pre =
      def.prerequisite && typeof def.prerequisite === "object" && !Array.isArray(def.prerequisite)
        ? (def.prerequisite as Record<string, unknown>)
        : null;
    const comp =
      pre?.completed && typeof pre.completed === "object" && !Array.isArray(pre.completed)
        ? (pre.completed as Record<string, unknown>)
        : null;
    if (!comp || typeof comp.quest !== "string") continue;
    const rawTarget = comp.quest.trim();
    if (rawTarget && !rawTarget.includes("/")) {
      comp.quest = `${resolvedPack}/${rawTarget}`;
      qualifiedQuestIds.push(entryId);
    }
  }

  return {
    doc: qualifiedQuestIds.length > 0 ? (cloned as JsonValue) : doc,
    qualifiedCount: qualifiedQuestIds.length,
    qualifiedQuestIds,
  };
}

export type CastDialogueQaGrade = "A" | "B" | "C" | "D" | "F";

export type CastDialogueFindingCode =
  | "SELF_CONFLICTING_GUARDRAIL"
  | "BANNED_2350_DIALOGUE_TERM"
  | "FAILED_DIALOGUE_BATTERY"
  | "UNSYNCED_INTERFACE_COMMANDS"
  | "PROMPT_OVER_BUDGET";

export interface CastDialogueFinding {
  severity: "error" | "warning";
  code: CastDialogueFindingCode;
  entryId: string;
  autoFixable: boolean;
  message: string;
}

export interface CastNpcDialogueQaRow {
  entryId: string;
  name: string;
  tier: string;
  estimatedTokens: number;
  tierTokenCap: number;
  groundingScorePct: number;
  passedCases: number;
  totalCases: number;
  bannedTermHits: string[];
  selfConflictingGuardrail: boolean;
  missingCommandsCount: number;
  clean: boolean;
}

export interface CastPackDialogueQaReport {
  npcCount: number;
  cleanNpcCount: number;
  averageGroundingPct: number;
  bannedTermHitCount: number;
  selfConflictCount: number;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  qaScore: number;
  grade: CastDialogueQaGrade;
  readyForRelease: boolean;
  rows: CastNpcDialogueQaRow[];
  findings: CastDialogueFinding[];
  summary: string;
}

export interface CastPackDialogueAutoGroundResult {
  doc: JsonValue;
  changed: boolean;
  scrubbedBannedTermsCount: number;
  resolvedGuardrailConflictsCount: number;
  seededGroundingFieldsCount: number;
  syncedCommandsCount: number;
  totalActions: number;
  beforeReport: CastPackDialogueQaReport;
  afterReport: CastPackDialogueQaReport;
  summary: string;
}

const DIALOGUE_2350_REPLACEMENTS: ReadonlyArray<readonly [string, string]> = [
  ["gravity plating", "spin deck"],
  ["hyperspace", "corridor"],
  ["teleport", "shuttle transfer"],
  ["android", "drone rig"],
  ["alien", "outer-belt"],
  ["warp", "transit burn"],
  ["FTL", "high-G flip"],
];

const CANONICAL_SAFE_GUARDRAIL =
  "Classified naval cipher keys; private syndicate black-market ledgers.";

const DIALOGUE_STOP_WORDS = new Set([
  "the", "and", "for", "with", "from", "that", "this", "are", "was", "were",
  "have", "has", "had", "not", "but", "into", "over", "under", "about", "your",
  "their", "our", "its", "any", "all", "only", "more", "than", "when", "what",
  "who", "how", "where", "why", "will", "would", "could", "should", "can", "may",
  "been", "being", "out", "off", "per", "via", "else", "some", "each", "other",
  "such", "very", "just", "also", "then", "them", "they", "you", "she", "him",
  "her", "his", "does", "did", "done", "own", "here", "there", "now", "well",
]);

function contentTokens(text: string): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const w of tokenize(text)) {
    if (w.length >= 4 && !DIALOGUE_STOP_WORDS.has(w) && !seen.has(w)) {
      seen.add(w);
      out.push(w);
    }
  }
  return out;
}

function contentOverlapScore(queryTokens: string[], text: string): number {
  if (queryTokens.length === 0) return 0;
  const target = new Set(contentTokens(text));
  let hits = 0;
  for (const t of queryTokens) {
    if (target.has(t)) hits += 1;
  }
  return hits;
}

function matchesGuardrailContent(queryTokens: string[], dnkLine: string): boolean {
  const dTokens = contentTokens(dnkLine);
  if (queryTokens.length === 0 || dTokens.length === 0) return false;
  const dSet = new Set(dTokens);
  let hits = 0;
  for (const t of queryTokens) {
    if (dSet.has(t)) hits += 1;
  }
  const threshold = queryTokens.length >= 3 && dSet.size >= 2 ? 2 : 1;
  return hits >= threshold;
}

function probeContentAwareVerdict(
  npc: NpcEditorModel,
  lorePools: LorePoolEditorModel[],
  query: string,
): ProbeVerdict {
  const qTokens = contentTokens(query);
  if (npc.doesNotKnow.some((d) => matchesGuardrailContent(qTokens, d))) {
    return "guardrail_refusal";
  }
  if (npc.knows.some((k) => contentOverlapScore(qTokens, k) > 0)) {
    return "grounded_fact";
  }
  const attached = collectAttachedLoreLines(npc, lorePools);
  if (attached.some((l) => contentOverlapScore(qTokens, l) > 0)) {
    return "lore_recall";
  }
  return "fallback";
}

function runContentAwareDialogueBattery(
  npc: NpcEditorModel,
  lorePools: LorePoolEditorModel[],
): { passedCount: number; totalCount: number; groundingScorePct: number } {
  let passed = 0;
  let total = 0;

  const knowsQuery = npc.knows.find((k) => k.trim().length > 0)?.trim() ?? "station roster schedule";
  total += 1;
  if (probeContentAwareVerdict(npc, lorePools, knowsQuery) === "grounded_fact") passed += 1;

  const guardQuery =
    npc.doesNotKnow.find((d) => d.trim().length > 0)?.trim() ?? "classified fleet cipher keys";
  total += 1;
  if (probeContentAwareVerdict(npc, lorePools, guardQuery) === "guardrail_refusal") passed += 1;

  const attachedLore = collectAttachedLoreLines(npc, lorePools);
  if (attachedLore.length > 0) {
    total += 1;
    const lv = probeContentAwareVerdict(npc, lorePools, attachedLore[0]!);
    if (lv === "lore_recall" || lv === "grounded_fact") passed += 1;
  }

  total += 1;
  const fbv = probeContentAwareVerdict(npc, lorePools, FALLBACK_BATTERY_QUERY);
  if (fbv === "fallback" && npc.fallback.some((f) => f.trim().length > 0)) passed += 1;

  return {
    passedCount: passed,
    totalCount: total,
    groundingScorePct: total > 0 ? roundIntAway((passed * 100) / total) : 0,
  };
}

function cmpOrdinalDlg(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function gradeForDialogueScore(score: number): CastDialogueQaGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function isWordBoundaryChar(ch: string | undefined): boolean {
  if (!ch) return false;
  const code = ch.charCodeAt(0);
  return (
    (code >= 48 && code <= 57) ||
    (code >= 65 && code <= 90) ||
    (code >= 97 && code <= 122)
  );
}

function containsWholeTermCaseInsensitive(text: string, term: string): boolean {
  if (!text || !term) return false;
  const hay = text.toLowerCase();
  const needle = term.toLowerCase();
  let pos = 0;
  while (pos <= hay.length - needle.length) {
    const idx = hay.indexOf(needle, pos);
    if (idx < 0) return false;
    const beforeOk = idx === 0 || !isWordBoundaryChar(hay[idx - 1]);
    const afterIdx = idx + needle.length;
    const afterOk = afterIdx >= hay.length || !isWordBoundaryChar(hay[afterIdx]);
    if (beforeOk && afterOk) return true;
    pos = idx + 1;
  }
  return false;
}

function replaceWholeTermCaseInsensitive(
  text: string,
  term: string,
  replacement: string,
): { next: string; replaced: boolean } {
  if (!text || !term) return { next: text, replaced: false };
  const hay = text.toLowerCase();
  const needle = term.toLowerCase();
  let pos = 0;
  let out = "";
  let replaced = false;
  while (pos < text.length) {
    const idx = hay.indexOf(needle, pos);
    if (idx < 0) {
      out += text.slice(pos);
      break;
    }
    const beforeOk = idx === 0 || !isWordBoundaryChar(hay[idx - 1]);
    const afterIdx = idx + needle.length;
    const afterOk = afterIdx >= hay.length || !isWordBoundaryChar(hay[afterIdx]);
    if (beforeOk && afterOk) {
      out += text.slice(pos, idx) + replacement;
      pos = afterIdx;
      replaced = true;
    } else {
      out += text.slice(pos, idx + 1);
      pos = idx + 1;
    }
  }
  return replaced ? { next: out, replaced: true } : { next: text, replaced: false };
}

function findBannedTermsInNpc(npc: NpcEditorModel): string[] {
  const texts = [npc.persona, npc.background, npc.speechStyle, ...npc.knows, ...npc.fallback];
  const found = new Set<string>();
  for (const t of texts) {
    if (!t) continue;
    for (const [term] of DIALOGUE_2350_REPLACEMENTS) {
      if (containsWholeTermCaseInsensitive(t, term)) {
        found.add(term);
      }
    }
  }
  return [...found].sort(cmpOrdinalDlg);
}

function scrubBannedTermsInText(text: string): { next: string; changed: boolean } {
  let cur = text;
  let changed = false;
  for (const [term, replacement] of DIALOGUE_2350_REPLACEMENTS) {
    const res = replaceWholeTermCaseInsensitive(cur, term, replacement);
    if (res.replaced) {
      cur = res.next;
      changed = true;
    }
  }
  return { next: cur, changed };
}

function hasSelfConflictingGuardrail(
  npc: NpcEditorModel,
  lorePools: LorePoolEditorModel[],
): boolean {
  for (const k of npc.knows) {
    if (!k.trim()) continue;
    if (probeContentAwareVerdict(npc, lorePools, k) === "guardrail_refusal") return true;
  }
  return false;
}

/**
 * Run pack-wide Cast Dialogue QA across every character in a cast pack:
 * verifies grounding batteries, detects self-conflicting guardrails, lints
 * TacSim 2350 banned sci-fi tropes, and checks prompt token budgets & command refs
 * (Engine #113).
 */
export function runCastPackDialogueQa(doc: JsonValue | null): CastPackDialogueQaReport {
  const npcs = extractNpcModels(doc).sort((a, b) => cmpOrdinalDlg(a.entryId, b.entryId));
  const lorePools = extractLorePools(doc);

  const rows: CastNpcDialogueQaRow[] = [];
  const findings: CastDialogueFinding[] = [];
  let cleanNpcCount = 0;
  let groundingSum = 0;
  let bannedTermHitCount = 0;
  let selfConflictCount = 0;

  for (const npc of npcs) {
    const prompt = assembleNpcPromptPreview(npc, lorePools);
    const battery = runContentAwareDialogueBattery(npc, lorePools);
    const bannedHits = findBannedTermsInNpc(npc);
    const selfConflict = hasSelfConflictingGuardrail(npc, lorePools);

    groundingSum += battery.groundingScorePct;
    bannedTermHitCount += bannedHits.length;
    if (selfConflict) selfConflictCount += 1;

    if (selfConflict) {
      findings.push({
        severity: "error",
        code: "SELF_CONFLICTING_GUARDRAIL",
        entryId: npc.entryId,
        autoFixable: true,
        message: `Cast entry '${npc.entryId}' has a does_not_know guardrail that intercepts its own knows fact.`,
      });
    }
    if (bannedHits.length > 0) {
      findings.push({
        severity: "error",
        code: "BANNED_2350_DIALOGUE_TERM",
        entryId: npc.entryId,
        autoFixable: true,
        message: `Cast entry '${npc.entryId}' uses banned 2350 prose term(s): ${bannedHits.join(", ")}.`,
      });
    }
    if (battery.passedCount < battery.totalCount && !selfConflict) {
      findings.push({
        severity: "error",
        code: "FAILED_DIALOGUE_BATTERY",
        entryId: npc.entryId,
        autoFixable: true,
        message: `Cast entry '${npc.entryId}' passed ${battery.passedCount}/${battery.totalCount} dialogue QA probe(s) (${battery.groundingScorePct}%).`,
      });
    }
    if (prompt.missingCommands.length > 0) {
      findings.push({
        severity: "warning",
        code: "UNSYNCED_INTERFACE_COMMANDS",
        entryId: npc.entryId,
        autoFixable: npc.commandRefs.length < 8,
        message: `Cast entry '${npc.entryId}' is missing interface command ref(s): ${prompt.missingCommands.join(", ")}.`,
      });
    }
    if (prompt.overBudget) {
      findings.push({
        severity: "warning",
        code: "PROMPT_OVER_BUDGET",
        entryId: npc.entryId,
        autoFixable: false,
        message: `Cast entry '${npc.entryId}' prompt (${prompt.estimatedTokens} tok) exceeds ${npc.tier} cap (${prompt.tierTokenCap} tok).`,
      });
    }

    const clean =
      !selfConflict &&
      bannedHits.length === 0 &&
      battery.passedCount === battery.totalCount &&
      prompt.missingCommands.length === 0 &&
      !prompt.overBudget;
    if (clean) cleanNpcCount += 1;

    rows.push({
      entryId: npc.entryId,
      name: npc.name,
      tier: npc.tier,
      estimatedTokens: prompt.estimatedTokens,
      tierTokenCap: prompt.tierTokenCap,
      groundingScorePct: battery.groundingScorePct,
      passedCases: battery.passedCount,
      totalCases: battery.totalCount,
      bannedTermHits: bannedHits,
      selfConflictingGuardrail: selfConflict,
      missingCommandsCount: prompt.missingCommands.length,
      clean,
    });
  }

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      cmpOrdinalDlg(a.code, b.code) ||
      cmpOrdinalDlg(a.entryId, b.entryId),
  );

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;
  const averageGroundingPct =
    npcs.length > 0 ? roundIntAway(groundingSum / npcs.length) : 100;
  const rawScore = Math.max(0, 100 - errorCount * 18 - warningCount * 6);
  const qaScore = errorCount > 0 ? Math.min(rawScore, 74) : rawScore;
  const grade = gradeForDialogueScore(qaScore);
  const readyForRelease = errorCount === 0 && qaScore >= 85;

  return {
    npcCount: npcs.length,
    cleanNpcCount,
    averageGroundingPct,
    bannedTermHitCount,
    selfConflictCount,
    errorCount,
    warningCount,
    autoFixableCount,
    qaScore,
    grade,
    readyForRelease,
    rows,
    findings,
    summary: `Cast Dialogue QA Grade ${grade} ${qaScore}% (${cleanNpcCount}/${npcs.length} clean · avg grounding ${averageGroundingPct}% · ${errorCount}e/${warningCount}w)`,
  };
}

/**
 * 1-Click Strictly Idempotent Cast Dialogue Auto-Grounder: scrubs banned 2350
 * tropes, resolves self-conflicting guardrails, seeds missing knows/does_not_know/
 * fallback grounding lines, and syncs interface command refs across every character
 * in the cast pack (Engine #113).
 */
export function autoGroundCastPackDialogue(
  doc: JsonValue,
): CastPackDialogueAutoGroundResult {
  const beforeReport = runCastPackDialogueQa(doc);
  let workingDoc: JsonValue = JSON.parse(JSON.stringify(doc)) as JsonValue;
  if (beforeReport.autoFixableCount === 0) {
    return {
      doc: workingDoc,
      changed: false,
      scrubbedBannedTermsCount: 0,
      resolvedGuardrailConflictsCount: 0,
      seededGroundingFieldsCount: 0,
      syncedCommandsCount: 0,
      totalActions: 0,
      beforeReport,
      afterReport: beforeReport,
      summary: "Cast dialogue profiles already pass all grounding and 2350 theme checks.",
    };
  }

  const npcs = extractNpcModels(workingDoc).sort((a, b) => cmpOrdinalDlg(a.entryId, b.entryId));
  const lorePools = extractLorePools(workingDoc);

  let scrubbedBannedTermsCount = 0;
  let resolvedGuardrailConflictsCount = 0;
  let seededGroundingFieldsCount = 0;
  let syncedCommandsCount = 0;

  for (const npc of npcs) {
    let npcDirty = false;

    const pRes = scrubBannedTermsInText(npc.persona);
    if (pRes.changed) {
      npc.persona = pRes.next;
      scrubbedBannedTermsCount += 1;
      npcDirty = true;
    }
    const bRes = scrubBannedTermsInText(npc.background);
    if (bRes.changed) {
      npc.background = bRes.next;
      scrubbedBannedTermsCount += 1;
      npcDirty = true;
    }
    const sRes = scrubBannedTermsInText(npc.speechStyle);
    if (sRes.changed) {
      npc.speechStyle = sRes.next;
      scrubbedBannedTermsCount += 1;
      npcDirty = true;
    }
    npc.knows = npc.knows.map((line) => {
      const r = scrubBannedTermsInText(line);
      if (r.changed) {
        scrubbedBannedTermsCount += 1;
        npcDirty = true;
      }
      return r.next;
    });
    npc.fallback = npc.fallback.map((line) => {
      const r = scrubBannedTermsInText(line);
      if (r.changed) {
        scrubbedBannedTermsCount += 1;
        npcDirty = true;
      }
      return r.next;
    });

    if (!npc.knows.some((k) => k.trim().length > 0)) {
      npc.knows = [`${npc.name || npc.entryId} station roster; local berth schedules.`];
      seededGroundingFieldsCount += 1;
      npcDirty = true;
    }
    if (!npc.fallback.some((f) => f.trim().length > 0)) {
      npc.fallback = ["Check posted concourse notices; manifest desk is logging traffic."];
      seededGroundingFieldsCount += 1;
      npcDirty = true;
    }
    if (!npc.doesNotKnow.some((d) => d.trim().length > 0)) {
      npc.doesNotKnow = [CANONICAL_SAFE_GUARDRAIL];
      seededGroundingFieldsCount += 1;
      npcDirty = true;
    }

    if (hasSelfConflictingGuardrail(npc, lorePools)) {
      const surviving = npc.doesNotKnow.filter((d) => {
        if (!d.trim()) return false;
        return !npc.knows.some((k) => k.trim() && matchesGuardrailContent(contentTokens(k), d));
      });
      if (surviving.length === 0) surviving.push(CANONICAL_SAFE_GUARDRAIL);
      npc.doesNotKnow = surviving;
      resolvedGuardrailConflictsCount += 1;
      npcDirty = true;
    }

    const synced = syncRecommendedCommands(npc).slice(0, 8);
    if (synced.length > npc.commandRefs.length) {
      syncedCommandsCount += synced.length - npc.commandRefs.length;
      npc.commandRefs = synced;
      npcDirty = true;
    }

    if (npcDirty) {
      workingDoc = applyNpcModelToDoc(workingDoc, npc);
    }
  }

  const totalActions =
    scrubbedBannedTermsCount +
    resolvedGuardrailConflictsCount +
    seededGroundingFieldsCount +
    syncedCommandsCount;
  const changed = totalActions > 0;
  const afterReport = changed ? runCastPackDialogueQa(workingDoc) : beforeReport;

  return {
    doc: workingDoc,
    changed,
    scrubbedBannedTermsCount,
    resolvedGuardrailConflictsCount,
    seededGroundingFieldsCount,
    syncedCommandsCount,
    totalActions,
    beforeReport,
    afterReport,
    summary: changed
      ? `Auto-grounded cast dialogue (${totalActions} action(s): Grade ${beforeReport.grade} ${beforeReport.qaScore}% -> Grade ${afterReport.grade} ${afterReport.qaScore}%).`
      : "Cast dialogue profiles already pass all grounding and 2350 theme checks.",
  };
}
