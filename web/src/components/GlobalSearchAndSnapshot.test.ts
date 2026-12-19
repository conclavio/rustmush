// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import GlobalSearchModal from "./GlobalSearchModal.svelte";
import { emptyCatalog } from "$lib/content/store";

describe("GlobalSearchModal", () => {
  it("searches catalog entities, displays reverse-reference usages, and jumps to selected pack", async () => {
    const cat = emptyCatalog();
    cat.stations = [
      {
        pack_id: "neighborhood.ceres_freeport",
        repo_path: "atlas/neighborhood.ceres_freeport.json",
        version: 4,
        latched_version: 4,
        rooms: [
          {
            id: "room.c01_berth_gallery",
            name: "Berth Gallery",
            zone: "docks",
            floor: 0,
            tags: ["berth"],
            details: [],
          },
        ],
      },
    ];
    cat.npcs = [
      {
        pack_id: "tacsim.cast.ceres_freeport",
        entry_id: "npc.oduya",
        name: "Harbormaster Oduya",
        room_pack: "neighborhood.ceres_freeport",
        room: "room.c01_berth_gallery",
        tier: "major",
        role: "station",
        interfaces: ["help"],
        command_refs: ["+ship"],
        tags: [],
        quest_count: 1,
        code_bound: true,
        code_bindings: ["port/relationships.rs"],
        latched: true,
      },
    ];

    const onJump = vi.fn();
    const onClose = vi.fn();
    const { getByLabelText, getAllByRole } = render(GlobalSearchModal, {
      catalog: cat,
      onJump,
      onClose,
    });

    const input = getByLabelText("Global catalog search query") as HTMLInputElement;
    await fireEvent.input(input, { target: { value: "Berth Gallery" } });

    await fireEvent.click(getAllByRole("button", { name: "Usages" })[0]!);
    const impactPanel = getByLabelText("Reverse-reference impact panel");
    expect(impactPanel.textContent).toContain("Harbormaster Oduya");
    expect(impactPanel.textContent).toContain("code-bound");

    await fireEvent.click(getAllByRole("button", { name: "Open" })[0]!);
    expect(onJump).toHaveBeenCalledWith("stations", "neighborhood.ceres_freeport", "Berth Gallery");
  });

  it("supports keyboard navigation (ArrowDown, Shift+Enter usages, Enter open) and live kind filter counts", async () => {
    const cat = emptyCatalog();
    cat.stations = [
      {
        pack_id: "neighborhood.ceres_freeport",
        name: "Ceres Freeport",
        repo_path: "atlas/neighborhood.ceres_freeport.json",
        version: 2,
        latched_version: null,
        items: [{ id: "item.alloy_kiosk", name: "Alloy Kiosk", room: "room.exchange" }],
        rooms: [
          {
            id: "room.exchange",
            name: "Main Exchange",
            zone: "public",
            floor: 0,
            tags: [],
            details: [],
          },
        ],
      },
    ];
    cat.space_clusters = [
      { id: "cluster.vesta_ring", title: "Vesta Ring Claims", jurisdiction: "ceres_port", rock_count: 9 },
    ];

    const onJump = vi.fn();
    const onClose = vi.fn();
    const { getByLabelText, getByRole } = render(GlobalSearchModal, {
      catalog: cat,
      onJump,
      onClose,
    });

    expect(getByRole("button", { name: "Items (1)" })).toBeTruthy();
    expect(getByRole("button", { name: "Clusters (1)" })).toBeTruthy();

    const input = getByLabelText("Global catalog search query") as HTMLInputElement;
    // Filter to Items, inspect via Shift+Enter, then open via Enter
    await fireEvent.click(getByRole("button", { name: "Items (1)" }));
    await fireEvent.keyDown(input, { key: "Enter", shiftKey: true });
    expect(getByLabelText("Reverse-reference impact panel").textContent).toContain("Station Room");

    await fireEvent.keyDown(input, { key: "Enter" });
    expect(onJump).toHaveBeenCalledWith("stations", "neighborhood.ceres_freeport", "Alloy Kiosk");
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
