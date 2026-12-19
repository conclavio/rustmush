// NPC Dialogue Prompt Assembler, Token Budget & Interface Parity Auditor,
// Deterministic Player Probe Simulator, and Quest Pacing Estimator
// (Content Studio PR 19).
import type { LorePoolEditorModel, NpcEditorModel } from "./npc-editor";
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
