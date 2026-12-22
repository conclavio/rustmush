import { describe, expect, it } from "vitest";
import {
  resolveInworldEditContext,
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
          // Real server ambient.atlas shape (mush-atlas/src/module.rs): room is in pack/entry,
          // while neighborhood_entry holds the neighborhood id ("neighborhood").
          pack: "neighborhood.ceres_freeport",
          entry: "room.c05_registry",
          neighborhood_pack: "neighborhood.ceres_freeport",
          neighborhood_entry: "neighborhood",
        },
      },
    };

    const rm = resolveRoomShortcut(room, catalog);
    expect(rm).toMatchObject({
      tab: "stations",
      packId: "neighborhood.ceres_freeport",
      entryId: "room.c05_registry",
    });

    // Even when a second room exists and display name differs, atlas.entry wins over neighborhood_entry
    catalog.stations[0]!.rooms.unshift({
      id: "room.c01_airlock",
      name: "Arrivals Airlock",
      zone: "dock",
      tags: [],
      details: [],
    });
    const renamedRoom: RoomView = {
      ...room,
      name: "Unrelated Display Title",
    };
    expect(resolveRoomShortcut(renamedRoom, catalog)?.entryId).toBe("room.c05_registry");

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

  it("resolves unified Cross-Entity In-World Edit Context with port, quests, look, staged badges, and quick-create actions (PR 239)", () => {
    const catalog = buildCatalog();
    catalog.ports = [
      {
        id: "ceres_port",
        venue: "ceres_freeport",
        location: "ceres_freeport",
        area: "neighborhood.ceres_freeport",
        rooms: {},
        orgs: ["ceres_coop"],
        vendors: ["chandlery"],
      },
    ];
    catalog.looks = [
      {
        id: "dray",
        repo_path: "crates/mush-pixel/looks/dray.json",
        label: "Dray Look",
        short: "DRY",
        model: null,
        size_cm: [1800, 6000],
        units: ["tacsim.unit.dray"],
        has_doll: true,
        doll_view: "top",
        doll_size: [24, 36],
        has_sprites: true,
      },
    ];
    catalog.packs = [
      {
        // The server gives every atlas pack the family "corridor" (B-161).
        id: "neighborhood.ahuna_flank",
        repo_path: "atlas/neighborhood.ahuna_flank.json",
        family: "corridor",
        kind: "neighborhood",
        version: 1,
        entry_count: 10,
        latched_version: null,
        retired: false,
      },
      {
        id: "tacsim.lane.ceres_phobos",
        repo_path: "lane/ceres_phobos.json",
        family: "corridor",
        kind: "campaign_seed",
        version: 1,
        entry_count: 10,
        latched_version: null,
        retired: false,
      },
      {
        id: "tacsim.quests.first_steps",
        repo_path: "quests/first_steps.json",
        family: "quests",
        kind: "campaign_seed",
        version: 2,
        entry_count: 4,
        latched_version: null,
        retired: false,
      },
    ];

    const staffedRoom: RoomView = {
      id: "#42",
      name: "Registry & Co-op Desk",
      desc: [],
      contents: [
        { id: "#99", name: "Oduya" },
        { id: "#101", name: "Dray bulk hauler" },
      ],
      exits: [],
      ambient: {
        atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c05_registry" },
      },
    };
    const ctx = resolveInworldEditContext(staffedRoom, catalog, {
      stagedPackIds: ["neighborhood.ceres_freeport", "tacsim.lane.ceres_phobos"],
    });
    expect(ctx.totalJumpCount).toBe(6);
    expect(ctx.stagedTouchCount).toBe(2);
    expect(ctx.portTarget?.entryId).toBe("ceres_port");
    expect(ctx.portTarget?.packId).toBe("tacsim.lane.ceres_phobos");
    expect(ctx.portTarget?.stagedDirty).toBe(true);
    expect(ctx.questPackTargets.map((q) => q.packId)).toEqual(["tacsim.quests.first_steps"]);
    expect(ctx.lookTarget?.entryId).toBe("dray");
    expect(ctx.quickCreateActions).toHaveLength(0);

    // Vacant room without NPCs or unit look produces all 3 contextual quick-create suggestions
    catalog.stations[0]!.rooms.push({
      id: "room.c12_vacant",
      name: "Vacant Bay",
      zone: "dock",
      tags: [],
      details: [],
    });
    catalog.units.push({
      pack_id: "tacsim.pack.scout_drone",
      repo_path: "units/scout_drone.json",
      unit_id: "tacsim.unit.scout_drone",
      label: "Scout Drone",
      class: "drone",
      is_ship: false,
      total_armor: 40,
      total_internals: 60,
      section_count: 1,
      weapon_count: 1,
      interior_room_count: 0,
      dry_mass_t: 4,
    });
    const vacantCtx = resolveInworldEditContext(
      {
        id: "#55",
        name: "Vacant Bay",
        desc: [],
        contents: [],
        exits: [],
        ambient: { atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c12_vacant" } },
      },
      catalog,
      { activeUnitQuery: "Scout Drone" },
    );
    expect(vacantCtx.quickCreateActions.map((a) => a.domain)).toEqual(["storefront", "quest", "look"]);
  });
});
