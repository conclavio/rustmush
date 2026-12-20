// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import NpcStudio from "./NpcStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import {
  autoGroundCastPackDialogue,
  runCastPackDialogueQa,
} from "$lib/content/npc-dialogue-sim";

describe("Cast Pack Dialogue QA & 1-Click Auto-Grounder (PR 231)", () => {
  it("renders pack-wide Cast Dialogue QA bar in NpcStudio and auto-grounds banned terms + guardrail conflicts in 1 click", async () => {
    const brokenDoc = {
      manifest: { id: "tacsim.cast.ui_test", version: 1, kind: "campaign_seed", requires: [] },
      entries: {
        "npc.trope_broker": {
          kind: "npc",
          def: {
            name: "Broker Soren",
            tier: "minor",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c04_concourse",
            tags: ["corridor_trade"],
            profile: {
              persona: "Sells FTL warp coils off the gravity plating.",
              background: "Talks about hyperspace shortcuts.",
              speech_style: "Fast.",
              goals: ["Sell stock."],
              knows: ["Docking schedules and fleet patrol rotations."],
              does_not_know: ["Fleet patrol rotations and secret cipher keys."],
              fallback: [],
              interfaces: ["coop"],
              command_refs: [],
            },
          },
        },
      },
    };

    const onChange = vi.fn();
    render(NpcStudio, {
      documentJson: brokenDoc,
      catalog: emptyCatalog(),
      rpc: null,
      onChange,
      onStatus: vi.fn(),
      onError: vi.fn(),
    });

    const qaBar = screen.getByTestId("cast-pack-dialogue-qa");
    expect(qaBar.textContent).toContain("Cast Dialogue QA Grade D");
    expect(qaBar.textContent).toContain("0/1 clean");

    await fireEvent.click(screen.getByTestId("cast-auto-ground-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const healedDoc = onChange.mock.calls[0]![0];
    const after = runCastPackDialogueQa(healedDoc);
    expect(after.grade).toBe("A");
    expect(after.qaScore).toBe(100);
    expect(after.cleanNpcCount).toBe(1);
    expect(autoGroundCastPackDialogue(healedDoc).changed).toBe(false);
  });

  it("heals shipped isidis_concession.json cast pack to Grade A 100% strictly idempotently", () => {
    const isidisPath = path.resolve(
      process.cwd(),
      "../crates/tacsim/content/cast/isidis_concession.json",
    );
    const doc = JSON.parse(readFileSync(isidisPath, "utf8"));
    const res = autoGroundCastPackDialogue(doc);
    expect(res.afterReport.grade).toBe("A");
    expect(res.afterReport.qaScore).toBe(100);
    expect(res.afterReport.cleanNpcCount).toBe(res.afterReport.npcCount);
    expect(autoGroundCastPackDialogue(res.doc).changed).toBe(false);
  });
});
