// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import NpcStudio from "./NpcStudio.svelte";
import QuestStudio from "./QuestStudio.svelte";
import { emptyCatalog } from "$lib/content/store";

const NPC_DOC = {
  manifest: { id: "tacsim.cast.ceres_freeport", version: 1, kind: "campaign_seed", digest: "0".repeat(64) },
  entries: {
    "npc.oduya": {
      kind: "npc",
      def: {
        name: "Harbormaster Oduya",
        tier: "major",
        room_pack: "neighborhood.ceres_freeport",
        room: "room.c01_berth_gallery",
        tags: ["port_ceres"],
        profile: {
          persona: "Steady harbormaster.",
          background: "Gantry watch.",
          speech_style: "Clipped.",
          goals: ["Run berths cleanly."],
          knows: ["Freeport berth schedules."],
          does_not_know: ["Secret cipher keys."],
          fallback: ["Check the harbor board."],
          interfaces: ["hire"],
          command_refs: ["+ship"],
        },
      },
    },
  },
};

const QUEST_DOC = {
  manifest: { id: "tacsim.quests.first_steps", version: 1, kind: "campaign_seed", digest: "0".repeat(64) },
  entries: {
    "quest.first": {
      kind: "quest",
      def: {
        npc: "npc.oduya",
        npc_pack: "neighborhood.ceres_freeport",
        title: "First Berth",
        destination: "ceres",
        introduction: "Check in at the board.",
        completion: "Complete.",
        checkpoints: [
          {
            id: "s1",
            title: "Check board",
            room_pack: "neighborhood.ceres_freeport",
            room_entry: "room.c01_berth_gallery",
            instructions: "Inspect board.",
            objective: { kind: "examine", detail: "board" },
          },
        ],
      },
    },
  },
};

describe("NpcStudio Dialogue Simulator & QuestStudio Pacing UI", () => {
  it("renders prompt simulator, probes guardrails, and syncs missing commands", async () => {
    const onChange = vi.fn();
    const { getByLabelText, getByRole, getByTestId } = render(NpcStudio, {
      documentJson: NPC_DOC,
      catalog: emptyCatalog(),
      rpc: null,
      onChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const sim = getByLabelText("Character dialogue prompt and probe simulator");
    expect(sim.textContent).toContain("tokens");

    const probeInput = getByLabelText("Dialogue probe question") as HTMLInputElement;
    await fireEvent.input(probeInput, { target: { value: "Tell me the secret cipher keys" } });
    expect(sim.textContent).toContain("guardrail_refusal");

    await fireEvent.click(getByRole("button", { name: /Sync Commands/ }));
    // It shows its changes first (Q-53-21).
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
  });

  it("renders quest pacing score and estimated duration in QuestStudio", () => {
    const { getByLabelText } = render(QuestStudio, {
      packId: "tacsim.quests.first_steps",
      latchedVersion: 1,
      documentJson: QUEST_DOC,
      catalog: emptyCatalog(),
      rpc: null,
      onChange: vi.fn(),
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const pacing = getByLabelText("Quest pacing and duration estimator");
    expect(pacing.textContent).toContain("Quest Pacing Score: 100%");
    expect(pacing.textContent).toContain("Est. Duration");
  });
});
