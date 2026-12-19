import { describe, expect, it } from "vitest";
import {
  resolveNearbyNpcShortcuts,
  resolveRoomShortcut,
  resolveUnitShortcut,
} from "./inworld-shortcuts";
import { emptyCatalog } from "./store";
import type { RoomView } from "../proto";

function buildCatalog() {
  const c = emptyCatalog();
  c.stations = [
    {
      pack_id: "neighborhood.ceres_freeport",
      version: 4,
      latched_version: 4,
      rooms: [
        {
          id: "room.c05_registry",
          name: "Registry & Co-op Desk",
          zone: "hub",
          tags: [],
          details: [],
        },
      ],
    },
  ];
  c.npcs = [
    {
      pack_id: "tacsim.cast.ceres_freeport",
      entry_id: "npc.oduya",
      name: "Oduya",
      room_pack: "neighborhood.ceres_freeport",
      room: "room.c05_registry",
      tier: "major",
      role: "station",
      interfaces: ["quest"],
      command_refs: ["+quest"],
      tags: [],
      quest_count: 2,
      code_bound: true,
      code_bindings: [],
      latched: true,
    },
  ];
  c.units = [
    {
      pack_id: "tacsim.pack.dray",
      repo_path: "units/dray.json",
      unit_id: "tacsim.unit.dray",
      label: "Dray bulk hauler",
      class: "hauler",
      is_ship: true,
      total_armor: 120,
      total_internals: 450,
      section_count: 3,
      weapon_count: 2,
      interior_room_count: 4,
      dry_mass_t: 140,
    },
  ];
  return c;
}

describe("inworld-shortcuts", () => {
  it("resolves live room by ambient.atlas or display name and finds nearby NPCs", () => {
    const catalog = buildCatalog();
    const room: RoomView = {
      id: "#42",
      name: "Registry & Co-op Desk",
      desc: [],
      contents: [{ id: "#99", name: "Oduya" }],
      exits: [],
      ambient: {
        atlas: {
          neighborhood_pack: "neighborhood.ceres_freeport",
          neighborhood_entry: "room.c05_registry",
        },
      },
    };

    const rm = resolveRoomShortcut(room, catalog);
    expect(rm).toMatchObject({
      tab: "stations",
      packId: "neighborhood.ceres_freeport",
      entryId: "room.c05_registry",
    });

    const npcs = resolveNearbyNpcShortcuts(room, catalog);
    expect(npcs).toHaveLength(1);
    expect(npcs[0]?.entryId).toBe("npc.oduya");
    expect(npcs[0]?.packId).toBe("tacsim.cast.ceres_freeport");

    const unit = resolveUnitShortcut("Dray", catalog);
    expect(unit?.packId).toBe("tacsim.pack.dray");

    // Non-positive maxCount returns empty list without mutating results
    expect(resolveNearbyNpcShortcuts(room, catalog, 0)).toEqual([]);
    expect(resolveNearbyNpcShortcuts(room, catalog, -3)).toEqual([]);
  });
});
