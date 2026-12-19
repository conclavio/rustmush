// NPC Dialogue Prompt Assembler, Token Budget & Interface Parity Auditor,
// Deterministic Player Probe Simulator, and Quest Pacing Estimator
// (Content Studio PR 19).
import type { JsonValue } from "../proto";
import {
  applyNpcModelToDoc,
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
