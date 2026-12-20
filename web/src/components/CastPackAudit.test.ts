// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import NpcStudio from "./NpcStudio.svelte";

const PACK_WITH_DRIFT: JsonValue = {
  manifest: { id: "tacsim.cast.ceres_freeport", version: 1, kind: "campaign_seed" },
  entries: {
    "lore.unused_pool": {
      kind: "lore",
      def: {
        tag: "unused_pool",
        entries: [{ tier: "public", subject: "Rumor", fact: "Unlinked fact.", source: "" }],
      },
    },
    "npc.oduya": {
      kind: "npc",
      def: {
        name: "Oduya",
        room_pack: "neighborhood.ceres_freeport",
        room: "room.c05_registry",
        tier: "major",
        tags: [],
        profile: {
          persona: "Registry clerk at Ceres Freeport.",
          background: "Long service.",
          speech_style: "Formal.",
          interfaces: ["quest"],
          command_refs: [],
          fallback: ["Check the board."],
        },
      },
    },
  },
};

describe("NpcStudio Cast Pack Audit & Command Sync", () => {
  it("flags orphan lore pool and missing command refs, then syncs all pack commands in one click", async () => {
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [{ id: "room.c05_registry", name: "Registry", zone: "public", tags: [], details: [] }],
    });

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByText } = render(NpcStudio, {
      props: {
        documentJson: PACK_WITH_DRIFT,
        catalog: cat,
        rpc: null,
        onChange,
        onStatus,
        onError: vi.fn(),
      },
    });

    expect(getByText(/Cast Pack Health:/i)).toBeTruthy();
    expect(getByText(/ORPHAN_LORE_POOL/i)).toBeTruthy();
    expect(getByText(/MISSING_COMMAND_REF/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Sync All Pack Commands/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      "Synced 1 command ref(s) across 1 cast member(s).",
    );
  });

  it("renders cast ops token budget bar and heals hygiene and lore gaps in one click", async () => {
    const cat = emptyCatalog();
    cat.stations.push({
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [{ id: "room.c05_registry", name: "Registry", zone: "public", tags: [], details: [] }],
    });

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByTestId } = render(NpcStudio, {
      props: {
        documentJson: PACK_WITH_DRIFT,
        catalog: cat,
        rpc: null,
        onChange,
        onStatus,
        onError: vi.fn(),
      },
    });

    expect(getByTestId("cast-ops-budget-bar")).toBeTruthy();
    await fireEvent.click(getByTestId("cast-heal-hygiene-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      expect.stringContaining("Healed cast hygiene & budget"),
    );
  });
});
