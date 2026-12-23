// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/svelte";
import NpcStudio from "./NpcStudio.svelte";
import { emptyCatalog } from "$lib/content/store";

describe("cast dialogue advice", () => {
  it("shows the score as advice, with no letter and no button that writes prose", async () => {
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
    expect(qaBar.textContent).toContain("Cast dialogue advice score");
    expect(qaBar.textContent).toContain("0/1 clean");

    expect(document.body.textContent).not.toMatch(/Grade|Ready|Blocked/);
    for (const label of [/Auto-Ground/i, /Heal/i, /Repair Charter/i, /Seed Missing/i]) {
      expect(screen.queryByRole("button", { name: label })).toBeNull();
    }
  });
});
