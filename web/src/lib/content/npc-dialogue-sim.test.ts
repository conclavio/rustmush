import { describe, expect, it } from "vitest";
import {
  analyzeQuestPacing,
  assembleNpcPromptPreview,
  probeNpcDialogue,
  syncRecommendedCommands,
} from "./npc-dialogue-sim";
import type { LorePoolEditorModel, NpcEditorModel } from "./npc-editor";
import type { QuestEditorModel } from "./quest-editor";

const SAMPLE_NPC: NpcEditorModel = {
  slug: "oduya",
  entryId: "npc.oduya",
  name: "Harbormaster Oduya",
  tier: "major",
  roomPack: "neighborhood.ceres_freeport",
  room: "room.c01_berth_gallery",
  enabled: true,
  cooldownS: null,
  dailyTokens: null,
  persona: "Steady harbormaster keeping berth clearances on time.",
  background: "Twenty years on the Ceres gantry watch.",
  speechStyle: "Clipped, calm, procedural.",
  goals: ["Keep the berth queue moving cleanly."],
  knows: ["Freeport berth schedules and drydock repair queues."],
  doesNotKnow: ["Classified naval patrol encryption keys."],
  fallback: ["Check the harbor board if your manifest is still clearing."],
  watch: [],
  lore: [],
  tags: ["port_ceres"],
  interfaces: ["hire", "quest"],
  commandRefs: ["+ship"],
  role: "station",
  crewTerms: null,
  passengerTerms: null,
};

const SAMPLE_LORE: LorePoolEditorModel[] = [
  {
    entryId: "lore.ceres",
    tag: "port_ceres",
    entries: [{ tier: "public", subject: "ice_convoy", fact: "Ice haulers dock on odd watches from Occator Rim.", source: "gantry" }],
  },
];

describe("npc-dialogue-sim & quest pacing", () => {
  it("assembles prompt budgets, flags missing interface commands, and probes guardrails/facts/lore", () => {
    const preview = assembleNpcPromptPreview(SAMPLE_NPC, SAMPLE_LORE);
    expect(preview.estimatedTokens).toBeGreaterThan(20);
    expect(preview.overBudget).toBe(false);
    expect(preview.attachedLoreCount).toBe(1);
    expect(preview.missingCommands).toEqual(["+sortie", "+quest"]);

    const synced = syncRecommendedCommands(SAMPLE_NPC);
    expect(synced).toContain("+sortie");
    expect(synced).toContain("+quest");

    const refusal = probeNpcDialogue(SAMPLE_NPC, SAMPLE_LORE, "Give me the classified encryption keys");
    expect(refusal.verdict).toBe("guardrail_refusal");

    const fact = probeNpcDialogue(SAMPLE_NPC, SAMPLE_LORE, "What are the drydock repair queues?");
    expect(fact.verdict).toBe("grounded_fact");

    const lore = probeNpcDialogue(SAMPLE_NPC, SAMPLE_LORE, "When do haulers arrive from Occator?");
    expect(lore.verdict).toBe("lore_recall");

    const fallback = probeNpcDialogue(SAMPLE_NPC, SAMPLE_LORE, "Tell me about Jupiter moons");
    expect(fallback.verdict).toBe("fallback");

    const extraPreview = assembleNpcPromptPreview({ ...SAMPLE_NPC, tier: "extra" }, SAMPLE_LORE);
    expect(extraPreview.tierTokenCap).toBe(450);
  });

  it("estimates quest pacing, travel duration, and consecutive talk warnings", () => {
    const quest: QuestEditorModel = {
      entryId: "quest.tour",
      npc: "npc.oduya",
      npcPack: "neighborhood.ceres_freeport",
      prerequisiteKind: "open",
      prerequisiteQuest: "",
      choiceGroup: "",
      choicePath: "",
      title: "Corridor Tour",
      destination: "ceres",
      introduction: "Check in along the concourse.",
      completion: "Well done.",
      checkpoints: [
        { id: "s1", title: "Contact 1", roomPack: "neighborhood.ceres_freeport", roomEntry: "room.a", detail: "", instructions: "Speak here.", objective: { kind: "contact", origin: "", destination: "", commodity: "", quantity: 1, npcPack: "", npc: "", mode: "scan" } },
        { id: "s2", title: "Contact 2", roomPack: "neighborhood.ceres_freeport", roomEntry: "room.b", detail: "", instructions: "Speak again.", objective: { kind: "contact", origin: "", destination: "", commodity: "", quantity: 1, npcPack: "", npc: "", mode: "scan" } },
        { id: "s3", title: "Contact 3", roomPack: "neighborhood.stickney_yards", roomEntry: "room.c", detail: "", instructions: "", objective: { kind: "observation", origin: "", destination: "", commodity: "", quantity: 1, npcPack: "", npc: "", mode: "scan" } },
      ],
    };
    const report = analyzeQuestPacing(quest);
    expect(report.checkpointCount).toBe(3);
    expect(report.distinctStations).toBe(2);
    expect(report.estimatedMinutes).toBeGreaterThan(8);
    expect(report.warnings.some((w) => w.includes("consecutive contact"))).toBe(true);
    expect(report.warnings.some((w) => w.includes("missing player guidance"))).toBe(true);
  });

  it("trims whitespace on command_refs and lore tags when previewing prompts and syncing commands", () => {
    const paddedNpc: NpcEditorModel = {
      ...SAMPLE_NPC,
      tags: [" port_ceres "],
      interfaces: ["hire", "quest"],
      commandRefs: [" +sortie ", "+ship"],
    };
    const paddedLore: LorePoolEditorModel[] = [
      {
        ...SAMPLE_LORE[0]!,
        tag: " port_ceres ",
        entries: [
          ...SAMPLE_LORE[0]!.entries,
          { tier: "guarded", subject: "customs", fact: "Guarded manifest threshold.", source: "desk" },
          { tier: "secret", subject: "cipher", fact: "Secret covert docking bay.", source: "vault" },
        ],
      },
    ];
    const preview = assembleNpcPromptPreview(paddedNpc, paddedLore);
    expect(preview.attachedLoreCount).toBe(1);
    expect(preview.assembledPrompt).not.toContain("Secret covert");
    expect(preview.assembledPrompt).not.toContain("Guarded manifest");
    expect(preview.missingCommands).toEqual(["+quest"]);

    const synced = syncRecommendedCommands(paddedNpc);
    expect(synced).toEqual([" +sortie ", "+ship", "+quest"]);
  });
});
